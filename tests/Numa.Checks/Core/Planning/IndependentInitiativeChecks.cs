using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class IndependentInitiativeChecks
{
    private const string Site = "s41";
    private const string Planner = "meret";
    private const string Helper = "sen";
    private const string Source = "tobin";
    private const string Topic = "vesper slat";
    private const string Goal = "renewal";
    private const string Evidence = "Meret must find the vesper slat. Tobin keeps the register. Sen can cut a replacement.";
    private const string Question = "Where is the vesper slat?";
    private const string Answer = "The vesper slat is in the north chest.";
    private const string Invitation = "Can you cut a replacement for the vesper slat?";
    private const string Result = "A fresh slat lies across the bench.";

    private static BookEdition Fixture(int format = BookEdition.AgencyFormat)
    {
        static ScenePerson Person(string id,string name) => new()
        {
            Id=id, Name=name, CanConverse=true, HearsSpeech=true, ObservesActions=true
        };
        static StoryAction Go(string id,string name,string to) =>
            new() { Id=id, Label=name, Passage="The light shifts.", To=to, Minutes=1 };
        static Scene Role(string id,string name) => new()
        {
            Id=id, Title="A different task", Location="Lane", ViewpointId=id, ViewpointName=name,
            Passage="I stand in the lane.", Actions=[Go("a4","Climb the stair","s83")]
        };
        var opening = new StoryEventRule("r71",null,Planner,Site,"Resolve a shortage before dusk.")
        {
            PlanId="p4", OnEntry=[Site], Permanent=true, Delay=2, Evidence=Evidence,
            Initiative=new(2), Strategy=new(Goal,"start","finished",4)
        };
        var ask = opening with
        {
            Id="r18", Intention="Consult the keeper.",
            Initiative=new(12) { Inquiry=new(Topic,Question) { SourceId=Source } },
            Strategy=new(Goal,"start","asked",4)
        };
        var known = new StoryEventRule("r62",null,Planner,Site,"Use the existing material.")
        {
            AfterEvent=ask.Id, Permanent=true, Delay=2, Evidence=Evidence,
            Initiative=new(8) { AfterResult="answered" }, Strategy=new(Goal,"asked","finished",4),
            Discoveries=[new(Site,"The north chest stands open.")]
        };
        var inspect = known with
        {
            Id="r31", PlanId="p8", Intention="Check the reserve supply.",
            Initiative=new(3) { AfterResult="unanswered" },
            Discoveries=[new(Site,"The spare rack has been checked.")]
        };
        var recruit = inspect with
        {
            Id="r47", Intention="Seek the cutter's help.", Topic=Topic, Discoveries=[],
            Initiative=new(11) { AfterResult="unanswered" },
            Strategy=new(Goal,"asked","assigned",4) { DelegateTo=Helper },
            Exchange=[
                new(Planner,Helper,"say",Invitation),
                new(Helper,Planner,"say","Yes, I can do that.") { Intent="support" }
            ]
        };
        var work = new StoryEventRule("r25",null,Helper,Site,"Prepare the replacement.")
        {
            AfterEvent=recruit.Id, Permanent=true, Delay=3, Evidence=Evidence,
            Initiative=new(8) { AfterResult="completed" }, Strategy=new(Goal,"recruited","finished",3),
            Add=["f54"], Discoveries=[new(Site,Result) { Sense="sight" }]
        };
        return new()
        {
            FormatVersion=format, Id="slats", Edition="1.0", Title="The mill", Author="Writer", Cover="cover.png",
            Description="A mill at dusk.", StartScene="s10", IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
            Characters=[new() { Id=Planner,Name="Meret" },new() { Id=Helper,Name="Sen" },new() { Id=Source,Name="Tobin" }],
            Facts=[new() { Id="f54", Kind="event", Label="The replacement is ready", KnownTo=[Helper] }],
            EventRules=[opening,ask,known,inspect,recruit,work],
            Scenes=[
                new() { Id="s10", Title="The yard", Location="Yard", ViewpointName="Ira", Passage="I cross the yard.",
                    Actions=[Go("a9","Enter the workshop",Site),Go("a1","Head straight upstairs","s83")] },
                new() { Id=Site, Title="The workshop", Location="Workshop", ViewpointName="Ira", Passage=Evidence,
                    People=[Person(Planner,"Meret"),Person(Helper,"Sen"),Person(Source,"Tobin")],
                    Actions=[Go("a5","Climb to the loft","s83")] },
                new() { Id="s83", Title="The loft", Location="Loft", ViewpointName="Ira", Passage="I watch the clouds.",
                    Actions=[Go("a6","Return to the workshop",Site),Go("a2","Join Meret",Planner),Go("a8","Join Sen",Helper)] },
                Role(Planner,"Meret"),Role(Helper,"Sen")
            ]
        };
    }

    private static Reading Wait(BookEdition book,Reading state,int minutes) =>
        PhysicalItems.Wait(book,state,$"wait {minutes} minutes")!.Value.State;

    internal static async Task RunAsync()
    {
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(Fixture(),JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        var book = package.Book;
        var published = new PublishedBook(book,package.Guide,"mill",new Dictionary<string,string>());
        static SavedRun Reload(SavedRun saved) =>
            JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;
        Task<SavedRun> Go(SavedRun saved,string action) =>
            PreviewNavigation.AdvanceAsync(published,saved,action,null,() => null);
        Task<SavedRun> WaitFor(SavedRun saved,string request) =>
            PreviewNavigation.AdvanceAsync(published,saved,null,request,() => null);

        var start = PreviewNavigation.Open(published,package.StartReading());
        var skipped = await WaitFor(await Go(start,"a1"),"wait 12 minutes");
        Check.That(skipped.State.Events.Count == 0 && !skipped.State.Facts.Contains("f54"),
            "skipping the encounter cannot begin another character's plan");
        var away = await Go(await Go(start,"a9"),"a5");
        var first = Reload(await WaitFor(away,"wait 1 minute"));
        Check.That(first.State.Events is [
                { RuleId:"r18", Outcome:EventOutcome.Applied, ResolvedMinute:3 },
                { RuleId:"r31", InitialRule:"r31", ParentOccurrence:0, CauseMinute:3, DueMinute:5,
                    Outcome:EventOutcome.Pending, Decisions:null }] &&
            first.State.SocialHistory.Single(s => s.Kind == "consultation").Response == "unanswered" &&
            !first.State.CharacterMemories.Any(m => m.Item == Invitation),
            "only one pending decision follows an actual unanswered question, without choosing its strategy early");

        var assigned = Reload(await WaitFor(first,"wait 2 minutes"));
        Check.That(assigned.State.Events is [_,{ RuleId:"r47", ResolvedMinute:5 },
                { RuleId:"r25", ParentOccurrence:1, CauseMinute:5, DueMinute:8, Outcome:EventOutcome.Pending }] &&
            assigned.State.SocialHistory.Any(s => s.ActorId == Helper && s.Strategy?.Stage == "recruited") &&
            !assigned.State.Facts.Contains("f54"),"an accepted invitation starts the helper's task with its own delay");
        var finished = await WaitFor(assigned,"wait 6 minutes");
        var longWait = await WaitFor(away,"wait 9 minutes");
        foreach (var run in new[] { finished,longWait })
        {
            var state = run.State;
            Check.That(state.Events.Count == 3 && state.Events.All(e => e.Outcome == EventOutcome.Applied) &&
                StoryEvents.Causes(state,2).Select(e => (e.RuleId,e.ResolvedMinute))
                    .SequenceEqual(new (string,int?)[] { ("r18",3),("r47",5),("r25",8) }) &&
                state.Facts.Contains("f54") && state.SocialHistory.Any(s => s.ActorId == Helper && s.Strategy?.Stage == "finished") &&
                state.CharacterMemories.Any(m => m.CharacterId == Helper && m.Item == Invitation && m.ObservedAt == 5) &&
                !state.CharacterMemories.Any(m => m.CharacterId == "protagonist" && m.Item is Question or Invitation or Result) &&
                !run.Moments.Any(m => m.Text.Contains(Question) || m.Text.Contains(Invitation) || m.Text.Contains(Result)),
                "one long wait and a saved split wait preserve independent work without exposing remote events");
        }
        Check.That(StoryEvents.AtRevision(finished.State,first.State.Revision) is
            [_,{ RuleId:"r31", Decisions:null, Outcome:EventOutcome.Pending }] &&
            first.State.Events.Count == 2 && !first.State.Facts.Contains("f54"),
            "rewinding removes helper work and restores the undecided alternative");
        var returned = await Go(finished,"a6");
        Check.That(returned.State.Events.Count == 3 &&
            returned.State.CharacterMemories.Count(m => m.CharacterId == "protagonist" && m.Item == Result) == 1 &&
            !returned.State.CharacterMemories.Any(m => m.CharacterId == "protagonist" && m.Item is Question or Invitation),
            "re-entry reveals only a durable consequence and does not restart the permanent plan");

        CheckAlternatives(book,away.State,first.State,assigned.State);
        CheckInvalid();
        Console.WriteLine("Passed independent follow-ups, competing strategies, helper consent, remote discovery, re-entry and replay.");
    }

    private static void CheckAlternatives(BookEdition book,Reading away,Reading first,Reading assigned)
    {
        static Reading Informed(Reading state,string actor,bool confidential=false) => state with
        {
            CharacterMemories=[..state.CharacterMemories,
                new(actor,actor,"account-observed",Answer,Site,state.Revision)
                    { Topic=Topic, ObservedAt=state.Minute, Confidential=confidential }]
        };
        var heard = Wait(book,Informed(away,Source),9);
        Check.That(heard.Events is [{ RuleId:"r18" },{ RuleId:"r62", Outcome:EventOutcome.Applied }] &&
            heard.SocialHistory.Single(s => s.Kind == "consultation").Response == "answered" &&
            heard.CharacterMemories.Any(m => m.CharacterId == Planner && m.Item == Answer) &&
            !heard.CharacterMemories.Any(m => m.CharacterId == "protagonist" && m.Item == Answer),
            "the planner's actual receipt of a reply opens only the answered branch");
        var silent = Wait(book,Informed(away,Source,confidential:true),9);
        Check.That(silent.Events is [{ RuleId:"r18" },{ RuleId:"r47" },{ RuleId:"r25" }] &&
            silent.SocialHistory.Single(s => s.Kind == "consultation").Response == "unanswered" &&
            !silent.CharacterMemories.Any(m => m.CharacterId == Planner && m.Item == Answer),
            "a confidential answer retained by the source cannot select the planner's answered branch");
        var informed = Wait(book,Informed(first,Planner),8);
        Check.That(informed.Events is [_,{ Outcome:EventOutcome.Cancelled }] &&
            !informed.CharacterMemories.Any(m => m.Item == Invitation),"new knowledge closes a stale unanswered follow-up");

        var lost = Wait(book,first with { SocialHistory=first.SocialHistory.Where(s => s.Kind != "consultation").ToList() },8);
        var changed = Wait(book,first with { SocialHistory=first.SocialHistory.Select(s => s.Kind == "consultation" ?
            s with { SubjectId=Helper } : s).ToList() },8);
        Check.That(new[] { lost, changed }.All(run => run.Events is [_,{ Outcome:EventOutcome.Cancelled }] &&
            !run.Facts.Contains("f54")),"a missing or mismatched consultation cannot authorise later work");
        var unwilling = first with { SocialHistory=[..first.SocialHistory,
            new(first.Revision,Site,"conflict",Helper,Planner,"reaction")
                { Minute=first.Minute, Attitude=new() { Resentment=4 } }] };
        var alone = Wait(book,unwilling,8);
        Check.That(alone.Events is [_,{ RuleId:"r31", Outcome:EventOutcome.Applied }] &&
            !alone.CharacterMemories.Any(m => m.Item == Invitation) && !alone.Facts.Contains("f54"),
            "a helper can decline at decision time without leaving a phantom exchange or starting a child");
        var controlled = Wait(book,StoryEngine.Apply(book,first,"a2"),8);
        var beforeInvitation = Wait(book,StoryEngine.Apply(book,first,"a8"),8);
        var playingHelper = Wait(book,StoryEngine.Apply(book,assigned,"a8"),8);
        Check.That(controlled.Events is [_,{ Outcome:EventOutcome.Cancelled }] &&
            !beforeInvitation.SocialHistory.Any(s => s.ActorId == Helper && s.Strategy != null) &&
            playingHelper.Events is [_,_,{ Outcome:EventOutcome.Cancelled }] && !playingHelper.Facts.Contains("f54"),
            "taking either role leaves its pending decision with the reader");
    }

    private static void CheckInvalid()
    {
        static void Reject(string id,Func<StoryEventRule,StoryEventRule> alter)
        {
            var book = Fixture();
            int index = book.EventRules.FindIndex(r => r.Id == id);
            book.EventRules[index] = alter(book.EventRules[index]);
            Check.Throws<BookValidationException>(book.Validate,"invalid autonomous follow-up must fail validation");
        }
        Check.Throws<BookValidationException>(Fixture(BookEdition.OutlookFormat).Validate,"edition 35 cannot run outcome-driven plans");
        Reject("r62",r => r with { ActorId=Source, Strategy=null });
        Reject("r62",r => r with { Initiative=r.Initiative! with { AfterResult="guess" } });
        Reject("r25",r => r with { Initiative=r.Initiative! with { AfterResult="answered" } });
        Reject("r47",r => r with { AfterEvent="r71" });
        Reject("r25",r => r with { Delay=0 });
    }
}
