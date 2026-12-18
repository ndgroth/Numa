using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class InitiativeChecks
{
    internal static async Task RunAsync()
    {
        await Published("gold-rush",Program.GoldRushEdition,"2.2.0","graham-pike","service-path","gate-from-outside",
            "gate-question","send-gate-text","gate-reply","send-gate-reply","gate-lesson",
            "the catch had rubbed a pale curve in the paint",
            ["open-gate","take-room","learn-the-gate","try-latch-yourself","back-to-back-steps","prepare-gate-text"]);
        await Published("the-last-beacon","1.2.1","2.2.1","bea-vale","counter","under-counter",
            "ferry-note","leave-ferry-note","ferry-reply","return-ferry-note","ticket-window",
            "She has rung up a single outward fare.",["give-time","start-ferry-note"]);
        InspectOrAsk();
        Calls();
        Studio();
        Console.WriteLine("Passed off-screen replies, missed calls, schedules, competing inquiries, private knowledge and initiative replay.");
    }

    private static SavedRun Reload(SavedRun run) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;

    // Exercise the real authored choices while keeping the on-disk editions
    // and their versioned proposal files intact.
    private static async Task Published(string id, string edition, string additions, string actor, string sentAt, string receivedAt,
        string question, string send, string answer, string response, string investigateAt, string detail, string[] route)
    {
        var root = Path.Combine(Program.FindBooks(), id);
        var path = Path.Combine(root, edition);
        var source = StoryPackage.Load(path).Book;
        var data = JsonNode.Parse(await File.ReadAllBytesAsync(Path.Combine(path,"book.json")))!.AsObject();
        data["formatVersion"] = Math.Max(18, data["formatVersion"]?.GetValue<int>() ?? 0);
        var modules = Directory.GetFiles(Path.Combine(path,"world"),"*.json").Select(file =>
            (Name:Path.GetFileName(file), Data:JsonNode.Parse(File.ReadAllBytes(file))!.AsObject())).ToArray();
        var scenes = modules.Select(m => m.Data).Prepend(data).SelectMany(m => m["scenes"]?.AsArray() ?? [])
            .ToDictionary(s => s!["id"]!.ToString(), s => s!.AsObject());
        var proposals = JsonNode.Parse(await File.ReadAllBytesAsync(
            Path.Combine(root,"adaptations",additions+"-interactions.json")))!;
        foreach (var choice in proposals["choices"]!.AsArray())
        {
            var action = choice!["action"]!;
            if (action["message"] is null) continue;
            var actions = scenes[choice["scene"]!.ToString()]["actions"]!.AsArray();
            var existing = actions.SingleOrDefault(item => item!["id"]!.ToString() == action["id"]!.ToString());
            if (existing is null) actions.Add(action.DeepClone());
            else actions[actions.IndexOf(existing)] = action.DeepClone();
        }
        var events = (data["eventRules"] ??= new JsonArray()).AsArray();
        foreach (var existing in events.Where(e => e?["initiative"]?["messageId"]?.ToString() == question).ToArray())
            events.Remove(existing);
        void Add(StoryEventRule rule) => events.Add(JsonSerializer.SerializeToNode(rule,JsonSerializerOptions.Web));
        var gold = id == "gold-rush";
        string Cite(string scene) => source.FindScene(scene)!.Passage.Split('.')[0];
        StoryEventRule Reply(string key, string step, int value) =>
            new(key,new(sentAt,send),actor,receivedAt,"Private response")
            {
                Evidence=Cite(receivedAt), Delay=5, PlanId=gold ? "decision" : null,
                Initiative=new(value) { Cost=1, DisclosureCost=step==response ? 2 : 0,
                    MessageId=question, ResponseId=step, GraceMinutes=30 }
            };
        Add(Reply("reply",response,10));
        if (gold) Add(Reply("silence","put-gate-text-aside",4));
        Add(new("investigate",null,actor,investigateAt,"Check the earlier impression.")
        {
            OnEntry=[investigateAt], Evidence=Cite(investigateAt), Delay=1,
            Initiative=new(4) { Cost=1, Inquiry=new("private question","Which detail can I check?")
                { Observation=detail, Sense="sight" } }
        });
        var world=await File.ReadAllBytesAsync(Path.Combine(path,"world.json"));
        StoryPackage Package() => StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),world,
            modules.Select(m => (m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Data))).ToArray());
        var package=Package();
        var published=new PublishedBook(package.Book,package.Guide,"check",new Dictionary<string,string>());
        async Task<SavedRun> Follow(SavedRun start, params string[] actions)
        {
            foreach(var input in actions)
                start=await PreviewNavigation.AdvanceAsync(published,start,null,input,()=>null);
            return start;
        }
        var opening=PreviewNavigation.Open(published,package.StartReading());
        var inquiry=await Follow(opening,gold ?
            ["open-gate","take-room","learn-the-gate","wait 1 minute"] : ["wait 1 minute"]);
        Check.That(inquiry.State.CharacterMemories.Any(m=>m.CharacterId==actor && m.Item==detail) &&
            inquiry.State.CharacterMemories.All(m=>m.CharacterId==actor || m.Item!=detail),
            $"{id} curiosity produces only the observer's private discovery");
        var draft=await Follow(opening,route);
        var posted=await Follow(draft,send);
        var longWait=Reload(await Follow(posted,"wait 24 hours"));
        var partial=Reload(await Follow(posted,"wait 3 minutes"));
        var received=await Follow(partial,"wait 3 minutes");
        Check.That(Correspondence.Status(partial.State,question,actor)=="delivered" &&
            Correspondence.Status(partial.State,answer,"protagonist")==null &&
            Correspondence.Status(received.State,answer,"protagonist")=="delivered" &&
            Correspondence.Status(longWait.State,answer,"protagonist")=="delivered" &&
            received.State.SocialHistory.Last(e=>e.Message?.Id==answer).Minute==posted.State.Minute+6 &&
            longWait.State.SocialHistory.Last(e=>e.Message?.Id==answer).Minute==posted.State.Minute+6 &&
            !received.Moments[^1].Text.Contains("Private response") &&
            received.State.CharacterMemories.Count(m=>m.CharacterId==actor && m.ReportedBy=="protagonist" &&
                m.Item.EndsWith('?'))==1 && received.State.SceneId==posted.State.SceneId,
            $"{id} autonomous reply is delivered exactly once from either time path without human role changes");
        Check.That(longWait.State.CharacterMemories.Any(m=>m.CharacterId==actor && m.ReportedBy=="protagonist" &&
                m.ObservedAt==posted.State.Minute && m.EvidenceSource=="message/"+question) &&
            longWait.State.SocialHistory.Any(s=>s.Message is { RecipientStatus:"understood" } understood &&
                understood.Id==question && s.Minute==posted.State.Minute+5) &&
            !EpisodeMemory.Find(package.Book,longWait.State,"reply").Any(e=>e.Outcome.Contains("Private response")),
            $"{id} preserves the original statement time, receipt time and episode boundaries on reload");
        var playing=await Follow(posted,gold ? ["learn-the-gate","follow-graham-on-drive"] : ["follow-bea"]);
        var manual=await Follow(playing,"wait 8 minutes");
        Check.That(Correspondence.Status(manual.State,question,actor)=="delivered" &&
            Correspondence.Status(manual.State,answer,"protagonist")==null &&
            Correspondence.Status(draft.State,question,actor)==null,
            $"{id} leaves the active role in charge and preserves unsent branches");
        if (!gold)
        {
            foreach (var scene in new[] { scenes[sentAt], scenes[receivedAt] })
            {
                scene["placeId"]="ferry-office";
                scene["surfaces"]=new JsonArray("rail");
                scene["initialPlacements"]=JsonSerializer.SerializeToNode(new[] { new { id="tin", name="lunch tin", surface="rail" } });
            }
            scenes[sentAt]["actions"]!.AsArray().First(a=>a!["id"]!.ToString()==send)!["message"]!["carrierId"]="tin";
            var sealedPackage=Package();
            published=new(sealedPackage.Book,sealedPackage.Guide,"letter",new Dictionary<string,string>());
            var concealed=await Follow(PreviewNavigation.Open(published,sealedPackage.StartReading()),[..route,send,"wait 6 minutes"]);
            Check.That(Correspondence.Status(concealed.State,question,actor)==null &&
                Correspondence.Status(concealed.State,answer,"protagonist")==null &&
                concealed.State.Events.Last(e=>e.RuleId=="reply").Outcome==EventOutcome.Cancelled,
                "delivery into an uninspected carrier never supplies an autonomous reader with the enclosed letter");
            return;
        }
        var costs=posted.State with { SocialHistory=[..posted.State.SocialHistory,
            new(posted.State.Revision,sentAt,"unwelcome",actor,"protagonist","reaction") { Attitude=new(Suspicion:9) }] };
        var silent=await Follow(posted with { State=costs }, "wait 24 hours");
        Check.That(Correspondence.Status(silent.State,answer,"protagonist")==null &&
            Correspondence.Status(silent.State,question,actor)=="ignored" &&
            StoryEvents.AtRevision(silent.State,posted.State.Revision).Any(e=>e.RuleId=="reply" &&
                e.Decisions==null && e.Outcome==EventOutcome.Pending) &&
            Correspondence.Status(silent.State,question,"protagonist")=="unanswered",
            "an expensive exchange can be left unanswered and its private reason stays private");
        var returned=await Follow(longWait,"open-gate-reply","consider-gate-reply");
        Check.That(returned.Moments[^1].Text.Contains("room for the wheel") &&
            Correspondence.Status(returned.State,question,"protagonist")=="answered",
            "the original reader can receive and understand the independent answer");
    }

    private const string Evidence = "The notice says the gate is open. The clerk is on duty.";
    private const string Topic = "opening";
    private const string Claim = "The gate is closed.";
    private static BookEdition Fixture(int format=18)
    {
        return new()
        {
            Id="wharf", Edition="1.0", FormatVersion=format, Title="Dock", Description="A crossing",
            Author="Writer", Cover="cover.png", StartScene="desk", IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
            Scenes=[new()
            {
                Id="desk", ViewpointName="Tay", Location="Wharf", Title="Desk", Passage=Evidence,
                People=[
                    new() { Id="clerk", Name="Ren", CanConverse=true, HearsSpeech=true, ObservesActions=true },
                    new() { Id="other", Name="Pat", CanConverse=true, HearsSpeech=true, ObservesActions=true }],
                Actions=[new() { Id="stay", Label="Remain here", Passage="I wait.", Minutes=5 }]
            }]
        };
    }

    private static Reading Wait(BookEdition book,Reading state,int minutes) =>
        PhysicalItems.Wait(book,state,$"wait {minutes} minutes")!.Value.State;

    private static void InspectOrAsk()
    {
        StoryEventRule Option(string key, Inquiry inquiry, int disclosure) =>
            new(key,null,"clerk","desk","Decide how to check the opening time.")
            {
                PlanId="check", OnEntry=["desk"], Delay=3, Evidence=Evidence,
                Initiative=new(6) { Inquiry=inquiry, Cost=1, DisclosureCost=disclosure }
            };
        var direct=Option("inspect",new(Topic,"What does the notice say?")
            { Observation="the gate is open", Sense="sight" },0);
        var ask=Option("ask",new(Topic,"Is the gate open?") { SourceId="other" },2);
        var old=Fixture(17);
        old.EventRules.Add(direct);
        Check.Throws<BookValidationException>(old.Validate,"initiatives require format 18");
        var book=Fixture();
        book.Scenes[0].Actions.Add(new() { Id="notify",Label="Read the new notice",Passage=Claim,Minutes=6,
            Account=new("other",Topic,Claim,"observed") });
        book.EventRules.AddRange([direct,ask]);
        var opening=StoryEngine.Start(book);
        var response=new CharacterMemory("other","other","account-observed",Claim,"desk",0) { Topic=Topic };
        var withSource=opening with { CharacterMemories=[response] };
        var privateCheck=Wait(book,withSource,3);
        Check.That(privateCheck.Events.Single().RuleId=="inspect" &&
            privateCheck.CharacterMemories.Exists(m=>m.CharacterId=="clerk" && m.Item=="the gate is open") &&
            !privateCheck.CharacterMemories.Exists(m=>m.CharacterId=="protagonist" && m.Item==Claim),
            "a costly disclosure favours private inspection");
        var trusted=withSource with { SocialHistory=[new(0,"desk","familiar","clerk","other","reaction")
            { Attitude=new(Trust:4) }] };
        var interview=Wait(book,trusted,3);
        Check.That(interview.Events.Single().RuleId=="ask" &&
            CharacterAccounts.Matches(interview,new("clerk",Topic,Claim)),
            "the trusted source can change the investigator's evidence");
        var unknown=Wait(book,trusted with { CharacterMemories=[] },3);
        Check.That(unknown.Events.Single().RuleId=="ask" &&
            !unknown.CharacterMemories.Exists(m=>m.CharacterId=="clerk" && m.Item==Claim),
            "a decision to ask cannot know the source's answer in advance");
        var later=StoryEngine.Apply(book,trusted with { CharacterMemories=[] },"notify");
        Check.That(later.Events.Single().RuleId=="ask" &&
            later.CharacterMemories.Exists(m=>m.CharacterId=="other" && m.Item==Claim) &&
            !later.CharacterMemories.Exists(m=>m.CharacterId=="clerk" && m.Item==Claim),
            "a choice ending after the inquiry cannot provide the source with its answer before the inquiry");
        var stale=Wait(book,trusted with { CharacterMemories=[response,
            response with { Item="The gate was opened again.",ValidUntil=1 }] },3);
        Check.That(stale.Events.Single().RuleId=="ask" &&
            !stale.CharacterMemories.Exists(m=>m.CharacterId=="clerk" && m.Item==Claim),
            "expiry of newer information cannot cause an earlier permanent answer to return");
        var informed=opening with { CharacterMemories=[response with { CharacterId="clerk", ValidUntil=5 }] };
        Check.That(Wait(book,informed,3).Events.Single().Outcome==EventOutcome.Cancelled &&
            Wait(book,informed with { CharacterMemories=[response with { CharacterId="clerk", ValidUntil=2 }] },3)
                .Events.Single().Outcome==EventOutcome.Applied,
            "a current account closes curiosity and stale evidence reopens it");
        var question=opening with { CharacterMemories=[response with { CharacterId="clerk",
            Kind="account-heard",Item="Is the gate open?" }] };
        Check.That(Wait(book,question,3).Events.Single().Outcome==EventOutcome.Applied,
            "another person's unanswered question cannot stand in for the answer");
    }

    private static void Calls()
    {
        const string body="Please call the desk.";
        var book=Fixture();
        book.Scenes[0].Actions.Add(new() { Id="call",Label="Phone Ren",Passage=body,
            Message=new("first","send",body) { RecipientId="clerk",Channel="phone",Topic=Topic,Text=body } });
        book.Scenes.Add(new()
        {
            Id="room", ViewpointId="clerk", ViewpointName="Ren", Title="Rest",Location="Cabin",
            Passage="The clock strikes four.", Actions=[
                new() { Id="callback", Label="Call Tay", Passage="I am free.",
                    MessageRequires=new("first","missed"),
                    Message=new("return","send","I am free.") { RecipientId="protagonist", Channel="phone",
                        Topic=Topic, Text="I am free." } },
                new() { Id="stay", Label="Stay here", Passage="I wait." }]
        });
        book.Scenarios.Add(new() { Id="room",Title="Rest", Scene="room" });
        var schedule=JsonSerializer.SerializeToNode(book,JsonSerializerOptions.Web)!;
        schedule["calendar"]=JsonSerializer.SerializeToNode(new StoryCalendar { Schedules=[
            new("clerk",[new(0,6,"room","work","The clock strikes four.")])] },JsonSerializerOptions.Web);
        schedule["eventRules"]=JsonSerializer.SerializeToNode(new StoryEventRule[]
        {
            new("return-call",new("desk","call"),"clerk","room","Check the unanswered call.")
            {
                Delay=2, Evidence="The clock strikes four.",
                Initiative=new(4) { MessageId="first", ResponseId="callback", GraceMinutes=8 }
            }
        },JsonSerializerOptions.Web);
        var package=StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(schedule),
            """{"entries":[]}"""u8.ToArray());
        var sent=StoryEngine.Apply(package.Book,package.StartReading(),"call");
        var deferred=Wait(package.Book,sent,3);
        var after=Wait(package.Book,deferred,4);
        Check.That(deferred.Events.Single().DueMinute==6 &&
            Correspondence.Status(after,"return","protagonist")=="delivered" &&
            Correspondence.Status(Wait(package.Book,sent,7),"return","protagonist")=="delivered" &&
            StoryEvents.AtRevision(after,sent.Revision).Single().DueMinute==2,
            "the clerk independently returns a missed call once free, preserving the original deadline on the parent");
    }

    private static void Studio()
    {
        var source=new ImportedBook("Ferry.pdf","ferry",1,[new(1,"The wharf",[new("pier",1,1,Evidence)])],[]);
        var citation=new StudioEvidence("pier",Evidence);
        var options=new ScenePlan("clerk",2,[
            new("Consult the notice.","The clerk turns to the notice.")
                { Initiative=new(4) { Inquiry=new(Topic,"Is the gate open?")
                    { Observation="the gate is open",Sense="sight" } } },
            new("Stay at the desk.","The clerk remains seated.") { Initiative=new(1) }]);
        var scene=new AdaptedScene(1,1,"jo","Desk","Wharf",Evidence,["clerk"],[],[citation],[],
            [new("Wait here","I wait.","",null,null,"","") { Local=true,Minutes=3 },
             new("Leave","I leave.","",null,null,"","")])
            { World=new() { Plans=[new(options,"inferred",citation)] } };
        var draft=new StudioDraft(new("A summer","Wharf",["Follow the timetable."],[],[citation]),
            [new("jo","Jo",[],"A traveller.","","",[citation]),
             new("clerk","Ren",[],"A clerk.","","",[citation])],[scene]);
        var temp=Directory.CreateTempSubdirectory("numa-curiosity-");
        try
        {
            var directory=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"ferry","1.0","The wharf","Writer",draft,source,["jo"]);
            var package=StoryPackage.Load(directory);
            var opening=package.StartReading("as-jo");
            var action=StoryEngine.Available(package.Book,opening).Single(a=>a.Label=="Wait here");
            var result=StoryEngine.Apply(package.Book,opening,action.Id);
            Check.That(package.Book.FormatVersion==18 &&
                result.CharacterMemories.Exists(m=>m.CharacterId=="clerk" && m.Topic==Topic),
                "Studio compiles a private, source-backed investigation that plays offline");
        }
        finally { temp.Delete(true); }
    }
}
