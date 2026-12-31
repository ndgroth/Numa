using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class Planning19Checks
{
    internal static async Task RunAsync()
    {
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
