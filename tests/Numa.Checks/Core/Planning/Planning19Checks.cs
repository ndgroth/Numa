using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class Planning19Checks
{
    internal static async Task RunAsync()
    {
        if (Program.IncludeGateChecks()) await GateAsync();
        await TinAsync();
        await FamiliarRouteAsync();
        Decisions();
        Console.WriteLine("Passed decision-changing investigations, remembered routes and private physical checks.");
    }

    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Play(PublishedBook book,SavedRun? prior,params string[] steps)
    {
        var current = prior ?? PreviewNavigation.Open(book,StoryEngine.Start(book.Book));
        foreach (var step in steps)
            current = await PreviewNavigation.AdvanceAsync(book,current,null,step,() => null);
        return current;
    }

    private static async Task Advice(PublishedBook book,SavedRun run,string question,string expected)
    {
        var original = JsonSerializer.SerializeToUtf8Bytes(run);
        try
        {
            await Play(book,run,question);
            throw new InvalidDataException("A route question cannot act on the reader's behalf.");
        }
        catch (ClarificationNeeded q)
        {
            Check.That(q.Options.SequenceEqual([expected]) && original.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(run)),
                $"The next step for '{question}' is visible and advisory.");
        }
    }

    // Reuse the authored sites and passages on a clean checkout, without
    // requiring a staged candidate or changing the source package.
    private static PublishedBook Edition(string id,string version,Action<JsonObject,Dictionary<string,JsonObject>,JsonNode> edit)
    {
        var root = Path.Combine(Program.FindBooks(),id);
        var path = Path.Combine(root,version);
        static JsonObject Load(string file) => JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
        var data = Load(Path.Combine(path,"book.json"));
        var modules = Directory.GetFiles(Path.Combine(path,"world"),"*.json").Select(file =>
            (Name:Path.GetFileName(file),Data:Load(file))).ToList();
        var scenes = modules.Select(m => m.Data).Prepend(data).SelectMany(m => m["scenes"]?.AsArray() ?? [])
            .ToDictionary(s => s!["id"]!.ToString(),s => s!.AsObject());
        data["formatVersion"] = 19;
        edit(data,scenes,Load(Path.Combine(root,"adaptations",version+"-format19.json")));
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),File.ReadAllBytes(Path.Combine(path,"world.json")),
            modules.Select(m => (m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Data))).ToArray());
        return new(package.Book,package.Guide,"check",new Dictionary<string,string>());
    }

    private static async Task GateAsync()
    {
        var gold = new BookCatalog(Program.HistoricalGoldRushPath(Program.FindBooks())).Current("gold-rush");
        var atGate = await Play(gold,null,"open-gate","take-room","learn-the-gate");
        var observed = Reload(await Play(gold,atGate,"wait 2 minutes"));
        var after = await Play(gold,observed,"wait 1 minute");
        Check.That(observed.State.CharacterMemories.Single(m => m.Topic == "latch wear") is
                { CharacterId:"graham-pike", Item:"pale curve" } &&
            !observed.State.CharacterMemories.Exists(m => m.Item == "no mark") &&
            after.State.Events.Exists(e => e.RuleId == "price-catch" && e.Outcome == EventOutcome.Applied),
            "Only the actual mark enters the investigator's evidence and changes the later decision.");
        var back = await Play(gold,after,"try-latch-yourself","change-grip","back-to-back-steps");
        await Advice(gold,back,"How can I try with both hands?",
            "Walk down to the sticking gate with Graham");
    }

    private static async Task TinAsync()
    {
        var beacon = Edition("the-last-beacon","1.2.1",(_,scenes,proposal) =>
        {
            foreach (var placement in proposal["placements"]!.AsArray())
            {
                var scene = scenes[placement!["scene"]!.ToString()];
                scene["placeId"] = placement["placeId"]!.DeepClone();
                scene["surfaces"] = new JsonArray(placement["item"]!["surface"]!.DeepClone());
                scene["initialPlacements"] = new JsonArray(placement["item"]!.DeepClone());
            }
            foreach (var extra in proposal["choices"]!.AsArray())
                scenes[extra!["scene"]!.ToString()]["actions"]!.AsArray().Add(extra["action"]!.DeepClone());
        });
        var bea = await Play(beacon,null,"give-time","start-ferry-note","leave-ferry-note","follow-bea",
            "wait 1 minute","open-ferry-note","read-ferry-note");
        var answered = await Play(beacon,bea,"return-ferry-note");
        const string travel = "Walk back to the ticket counter";
        var direct = await Play(beacon,null,"step-outside");
        await Advice(beacon,direct,"How can I inspect the lunch tin?",travel);
        foreach (var parent in new[] { bea,answered })
        foreach (var envelope in new[] { "leave-letter","keep-letter" })
        {
            var away = Reload(await Play(beacon,parent,envelope,"wait 1 minute"));
            await Advice(beacon,away,"How can I inspect the lunch tin?",travel);
            await Advice(beacon,away,"Inspect the lunch tin",travel);
            var plan = await Play(beacon,away,"goal: Inspect the lunch tin");
            Check.That(ReaderPlans.For(beacon,plan)!.Routes.Values.Single() is { NextStep:travel,Steps:2 } &&
                GoalPlanning.Next(beacon.Book,away.State,"Read Bea's answer") == null &&
                GoalPlanning.Next(beacon.Book,away.State,"Slip an answer into the lunch tin") == null &&
                Correspondence.Status(away.State,"ferry-reply","protagonist") == null,
                "The route depends on the known tin, never on a hidden reply or the other viewpoint's actions.");
            var back = await Play(beacon,plan,travel);
            Check.That(ReaderPlans.For(beacon,back)!.Intentions.Single().ReadyAction=="inspect-tin" &&
                Correspondence.Status(back.State,"ferry-reply","protagonist") == null,
                "A return enables a check without examining the contents.");
            var checkedTin = await Play(beacon,back,"inspect-tin");
            Check.That(checkedTin.Moments[^1].Text.Contains("folded ticket") == (parent==answered),
                "Only a completed inspection can reveal a hidden answer.");
        }
    }

    private static BookEdition Fixture(int format = 19)
    {
        static StoryAction Way(string id,string to) => new() { Id=id,Label="Walk to the "+to,To=to,Passage="I walk." };
        static Scene Room(string id,params StoryAction[] ways) => new()
        {
            Id=id,Title=id,Location=id,ViewpointName="Traveller",Passage="The flag is blue.",
            People=[new() { Id="clerk",Name="Ren",CanConverse=true,ObservesActions=true,HearsSpeech=true }],Actions=[..ways]
        };
        return new()
        {
            Id="path",Edition="1.0",FormatVersion=format,Title="Route",Author="Writer",Cover="cover.png",
            Description="One crossing",StartScene="quay",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Scenes=[Room("quay",Way("leave","station"),new() { Id="inspect",Label="Inspect the board",Passage="I look." }),
                Room("station",Way("back","quay"),Way("out","road")),Room("road",Way("return","station"))]
        };
    }

    private static async Task FamiliarRouteAsync()
    {
        var fixture = Fixture();
        var book = new PublishedBook(fixture,new(),"check",new Dictionary<string,string>());
        var away = Reload(await Play(book,null,"Walk to the station","Walk to the road"));
        var advice = GoalPlanning.Next(fixture,away.State,"Inspect the board");
        Check.That(advice is { NextStep:"Walk to the station",Steps:3 } &&
            GoalPlanning.ReturnToKnownPlace(fixture,away.State,"Inspect the board",[]) == null,
            "A remembered two-leg journey needs an eligible first move.");
        var station = await Play(book,away,advice!.NextStep);
        await Advice(book,station,"How can I inspect the board?","Walk to the quay");
    }

    private static void Decisions()
    {
        const string topic = "flag";
        const string blue = "The flag is blue.";
        const string red = "The flag is red.";
        BookEdition Scenario(bool dominant=false,int cost=1,int format=19)
        {
            var book = Fixture(format);
            book.Facts.Add(new() { Id="red-flag",Label=red,Kind="event",ReaderVisible=true });
            book.Scenes[0].Arrivals.Add(new() { Requires=["red-flag"],Passage=red });
            book.Scenes[0].Actions.Add(new() { Id="change-flag",Label="Set the red flag",Passage=red,Add=["red-flag"] });
            var decision = new InquiryDecision("departure",[new(blue,50),new(red,50)]);
            var inquiry = new Inquiry(topic,"What colour is the flag?") { Sense="sight",Decision=decision,MaxAge=2 };
            book.EventRules.Add(new("look",null,"clerk","quay","Decide whether to investigate.")
                { PlanId="investigate",Initiative=new(20) { Cost=cost,Inquiry=inquiry },OnEntry=["quay"],Delay=1,Evidence=blue });
            // Same physical opportunity, greater declared value, no bearing on the decision.
            book.EventRules.Add(new("count",null,"clerk","quay","Look for a second flag.")
            {
                PlanId="investigate",Initiative=new(50) { Inquiry=new("count","How many flags?")
                    { Sense="sight",Observation=blue,Decision=decision } },
                OnEntry=["quay"],Delay=1,Evidence=blue
            });
            foreach (var (index,finding) in decision.Findings.Index())
            {
                var benefit = new ProjectedOutcome("departure",1,12) { Belief=new("clerk",topic,finding.Text) };
                book.EventRules.Add(new("depart-"+index,null,"clerk","quay","Decide whether to depart.")
                {
                    OnEntry=["quay"],Delay=2,PlanId="departure",Evidence=blue,
                    ActorBelieves=dominant ? null : benefit.Belief,
                    Forecast=new(index==0 && dominant ? [new("departure",1,30)] : [benefit])
                });
            }
            return book;
        }
        Reading Wait(BookEdition book) => PhysicalItems.Wait(book,StoryEngine.Start(book),"wait 24 hours")!.Value.State;
        Check.Throws<BookValidationException>(Scenario(format:18).Validate,"Decision-valued inquiries require format 19.");
        var useful = Wait(Scenario());
        var waste = Wait(Scenario(dominant:true));
        var expensive = Wait(Scenario(cost:7));
        var other = Scenario();
        var opening = StoryEngine.Start(other);
        var switched = StoryEngine.Apply(other,opening,"change-flag");
        var after = PhysicalItems.Wait(other,switched,"wait 24 hours")!.Value.State;
        var split = PhysicalItems.Wait(other,switched,"wait 1 minute")!.Value.State;
        var later = PhysicalItems.Wait(other,split,"wait 1 minute")!.Value.State;
        Check.That(after.Events.Any(e => e.RuleId=="depart-1" && e.Outcome==EventOutcome.Applied) &&
            later.Events.Any(e => e.RuleId=="depart-1" && e.Outcome==EventOutcome.Applied) &&
            useful.Events.Any(e => e.RuleId=="depart-0" && e.Outcome==EventOutcome.Applied) &&
            after.CharacterMemories.Single(m => m.Topic==topic).Item==red &&
            !after.CharacterMemories.Any(m => m.Topic=="count") && opening.CharacterMemories.Count==0,
            "The same test observes the changed flag and supports the right decision at its deadline across a day-long wait.");
        Check.That(useful.Events.Single(e => e.RuleId=="look").Outcome==EventOutcome.Applied &&
            useful.CharacterMemories.Count(m => m.Topic==topic)==1 &&
            waste.Events.Single(e => e.RuleId is "look" or "count").Outcome==EventOutcome.Cancelled &&
            expensive.Events.Single(e => e.RuleId is "look" or "count").Outcome==EventOutcome.Cancelled &&
            !waste.CharacterMemories.Any(m => m.Topic==topic) && !expensive.CharacterMemories.Any(m => m.Topic==topic),
            "A distinguishing observation is skipped when both answers favour one action or cost exceeds the gain.");
    }
}
