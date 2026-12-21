using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class Connected21Checks
{
    private const string Viewer="protagonist", Observer="lee", Topic="gate position";
    private const string Closed="The gate is closed.", Open="The gate is open.";
    private const string Evidence="Lee checks the gate by the desk.";

    private static BookEdition Fixture(int format=21) => new()
    {
        Id="changes", Title="The quay", Author="Writer", Description="A crossing", Edition="1.0", FormatVersion=format,
        StartScene="desk", Cover="cover.png", IncidentalPolicy=new(),
        NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
        Characters=[new() { Id=Viewer,Name="Tay" },new() { Id=Observer,Name="Lee" }],
        Facts=[
            new() { Id="open",Kind="condition",Label=Open,Fixture="gate" },
            new() { Id="closed",Kind="condition",Label=Closed,Fixture="gate" },
            new() { Id="confident",Kind="relationship",Label="I trust Lee.",ReaderVisible=true,
                Relationship=new(Viewer,Observer,"trust") }
        ],
        Observations=[new("open",Topic,Open),new("closed",Topic,Closed),new("confident","trust","I trust Lee.")],
        Situations=[new("cash",Viewer,"Cash") { Unit="dollars",InitialValue=10,Minimum=0 }],
        Scenes=[new()
        {
            Id="desk", Title="The quay", Location="Wharf", ViewpointName="Tay", Passage=Evidence,Fixtures=["gate"],
            People=[new() { Id=Observer,Name="Lee",SubjectName="Tay",ObservesActions=true }],
            Possessions=[new("stub","ticket stub",Viewer)],
            Actions=[
                new() { Id="guess",Label="Guess at the position",Passage="It seems shut.",
                    Account=new(Viewer,Topic,Closed,"inferred") },
                new() { Id="open-gate",Label="Open the gate",Passage="I lift the catch.",Add=["open"],
                    WitnessSummary="opened the gate" },
                new() { Id="close-gate",Label="Close the gate",Passage="I close it.",Add=["closed"],
                    WitnessSummary="closed the gate" },
                new() { Id="trust",Label="Trust Lee",Passage="I accept the offer.",Add=["confident"] },
                new() { Id="pay",Label="Pay the fare",Passage="I pay two dollars.",
                    SituationChanges=[new("cash") { Delta=-2 }] },
                new() { Id="give",Label="Hand over the stub",Passage="I pass it to Lee.",Handoff=new("stub",Viewer,Observer) },
                new() { Id="leave",Label="Leave the desk",Passage="I go inside.",To="cabin" }
            ],
            Arrivals=[new() { Requires=["open"],Passage=Open },new() { Requires=["closed"],Passage=Closed }]
        }, new()
        {
            Id="cabin", Title="Cabin",Location="Cabin", ViewpointName="Tay", Passage="The quay is out of sight.",
            Actions=[new() {Id="return",Label="Return to the desk",Passage="I return.",To="desk"}]
        }],
        EventRules=[
            new("shut",new("desk","open-gate"),Observer,"desk","Secure the quay.")
                { Delay=3,Add=["closed"],Maintain=["open"], Discoveries=[new("desk",Closed,["closed"])] },
            new("rota",new("desk","pay"),Observer,"desk","File the receipt.")
                { Delay=1,Topic="filing slot",Evidence=Evidence,Appointment=new(2) }
        ]
    };

    internal static void Run()
    {
        Check.Throws<BookValidationException>(Fixture(20).Validate,"Observed fact links require format 21.");
        var book=Fixture();
        var start=StoryEngine.Start(book);
        Reading Act(Reading s,string id) => StoryEngine.Apply(book,s,id);
        Reading Wait(Reading s,int n) => PhysicalItems.Wait(book,s,$"wait {n} minutes")!.Value.State;
        CharacterMemory? Known(Reading s,string actor,string topic=Topic) => KnowledgeHistory.Preferred(s,actor,topic);
        var guess=Act(start,"guess");
        Check.That(Known(guess,Viewer)?.Kind=="account-inferred" && !guess.Facts.Contains("closed"),
            "A suspicion is distinct from observation and never creates a condition.");
        var opened=Act(guess,"open-gate");
        Check.That(KnowledgeHistory.Stale(opened,Known(guess,Viewer)!) &&
            Known(opened,Viewer) is { Change:"caused",Item:Open } &&
            Known(opened,Observer) is { Change:"witnessed",Item:Open },"The actor and observer have distinct evidence.");
        var closed=Act(opened,"close-gate");
        Check.That(Known(closed,Viewer)?.Item==Closed && Known(closed,Observer)?.Item==Closed &&
            KnowledgeHistory.Matches(closed,Viewer,new(Topic,"changed")) && Known(opened,Viewer)?.Item==Open,
            "A second change in the same minute replaces the active account and preserves the earlier branch.");
        var away=Wait(Act(opened,"leave"),4);
        Check.That(away.Facts.Contains("closed") && Known(away,Viewer)?.Item==Open && Known(away,Observer)?.Item==Closed,
            "Private changes cannot tell an absent actor what happened.");
        var returned=Act(JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(away))!,"return");
        Check.That(Known(returned,Viewer) is { Change:"discovered",Item:Closed,SubjectId:Viewer },
            "Returning reveals the condition without disclosing its cause.");
        var paid=Act(Act(start,"trust"),"pay");
        Check.That(Known(paid,Viewer,"Cash")?.Item.Contains("8 dollars")==true &&
            Known(paid,Observer,"Cash")==null && Known(paid,Viewer,"trust")!=null &&
            Known(paid,Observer,"trust")==null,"Only the holder sees a private balance or personal judgment.");
        var filed=Wait(paid,4);
        Check.That(Known(filed,Observer,"filing slot")?.Item.Contains("completed")==true &&
            Known(filed,Viewer,"filing slot")==null,"The worker knows the outcome of a private appointment.");
        var handed=Act(start,"give");
        Check.That(Known(handed,Viewer,"ticket stub")?.Item.Contains("no longer held")==true &&
            Known(handed,Observer,"ticket stub")?.Item.Contains("carried")==true,
            "The same handover updates custody for giver and recipient.");
        Console.WriteLine("Passed observed changes, same-minute revisions, hidden events, appointments, relationships, custody and balances.");
    }

    private static async Task<SavedRun> Follow(PublishedBook book,SavedRun? from,params string[] steps)
    {
        var run=from ?? PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var step in steps)
            run=await PreviewNavigation.AdvanceAsync(book,run,null,step,()=>null);
        return run;
    }

    internal static async Task CandidateAsync(string root)
    {
        var gold=new BookCatalog(Path.Combine(root,"gold-rush","2.7.1")).Current("gold-rush");
        var hall=await Follow(gold,null,"open-gate");
        var pay=await Follow(gold,hall,"count-paid-days","What would a week pay?");
        Check.That(pay.Moments[^1].Text.Contains("$350.00"),"The seven-day calculation uses the rate on the page.");
        var gate=await Follow(gold,hall,"take-room","learn-the-gate","try-latch-yourself","check-catch-seat");
        var gap=await Follow(gold,gate,"leave-side-gate-ajar");
        Check.That(KnowledgeHistory.Preferred(gap.State,Viewer,"catch position")?.Item=="The catch is free." &&
            CharacterRecall.Assess(gold.Book,gap.State,"catch position").Evidence.Any(e=>e.Contains("free")),
            "An observable action synchronises the remembered position without a second check.");
        var reason=await Follow(gold,gap,"Why did I change my mind about the catch?");
        Check.That(reason.Moments[^1].Text.Contains("seated") && reason.Moments[^1].Text.Contains("free"),
            "The reader can explain the change of mind from its two receipts.");
        var later=await Follow(gold,reason,"wait 3 minutes");
        Check.That(KnowledgeHistory.Preferred(later.State,Viewer,"catch position") is
            { Change:"discovered",Item:"The catch is seated." },"Seeing the gate later updates the observation.");
        var sent=await Follow(gold,gate,"back-to-back-steps","prepare-gate-text","send-gate-text");
        var plan=await Follow(gold,sent,"When Graham replies, open his message.","wait 10 minutes");
        var card=ReaderIntentions.Visible(gold.Book,gold.Scene("service-path"),plan.State)
            .Single(c=>c.ReadyAction=="open-gate-reply");
        var promise=await Follow(gold,plan,"carry out "+card.Id,"consider-gate-reply","What has Graham promised to do?");
        Check.That(plan.State.Minute==sent.State.Minute+6 && promise.Moments[^1].Text.Contains("shut it on my way out"),
            "The unopened reply needs confirmation. Understanding gives the reader access to the promise.");
        var schedule=await Follow(gold,gate,"offer-gate","back-to-back-steps");
        const string query="Can I finish cleaning the steps and still get back in time to hold the gate?";
        var late=await Follow(gold,schedule,"wait 3 minutes");
        Check.That(GoalPlanning.Schedule(gold.Book,schedule.State,query) is { Feasible:true,Slack:1 } &&
            GoalPlanning.Schedule(gold.Book,late.State,query) is { Feasible:false,Slack:-2 },
            "A real client can compare work and travel with the gate commitment.");
        var beacon=new BookCatalog(Path.Combine(root,"the-last-beacon","2.7.0")).Current("the-last-beacon");
        var early=await Follow(beacon,null,"give-time","ask-about-tin","read-fare-time","check-fare-rule","read-quay-entry");
        var corrected=await Follow(beacon,early,"check-clock");
        var resolved=await Follow(beacon,corrected,"check-landing-print","check-camera-clock");
        bool CanAsk(SavedRun s) => StoryEngine.ResolveCustom(beacon.Book,s.State,"Ask Bea about the discrepancy in the log.")!=null;
        Check.That(CanAsk(early) && !CanAsk(corrected) && CanAsk(resolved),
            "Only a supported discrepancy enables confrontation.");
        var time=await Follow(beacon,corrected,"What time did the ferry actually leave?");
        var claims=await Follow(beacon,resolved,"Which parts of the harbour log are true?");
        Check.That(time.Moments[^1].Text.Contains("08:06") && claims.Moments[^1].Text.Contains("Supported") &&
            claims.Moments[^1].Text.Contains("Contradicted"),"The clock and the camera settle separate assertions.");
        var explained=await Follow(beacon,corrected,"Why did I doubt the harbour log?");
        Check.That(explained.Moments[^1].Text.Contains("8.12") && !explained.Moments[^1].Text.Contains("camera"),
            "Past reasons cannot borrow evidence from the other fork.");
        var letter=await Follow(beacon,early,"send-first-time","check-clock","send-correct-time","follow-bea","wait 3 minutes",
            "read-first-time","understand-first-time","copy-sailing","read-correct-time","understand-correct-time");
        var firstImpact=CorrectionHistory.Impacts(letter.State,"bea-vale").Single();
        Check.That(firstImpact.ActionId=="copy-sailing" && letter.State.Turns[firstImpact.Revision-1].ActionId=="copy-sailing" &&
            KnowledgeHistory.Preferred(letter.State,"bea-vale","the sailing")?.Item.Contains("08:06")==true &&
            StoryEngine.ResolveCustom(beacon.Book,letter.State,"copy-sailing")==null,
            "A correction changes the next decision and leaves the earlier one in the journal.");
        var amendment=await Follow(beacon,letter,"amend-sailing");
        Check.That(!StoryEngine.Available(beacon.Book,amendment.State).Any(a=>a.Id is "copy-sailing" or "amend-sailing") &&
            CorrectionHistory.Impacts(amendment.State,"bea-vale").Single()==firstImpact,
            "A completed entry cannot be repeated and its amendment preserves the decision history.");
        Console.WriteLine("Passed both staged editions with fee calculation, changing knowledge, plans, proof, claims and corrections.");
        await CheckDiscovery(Path.Combine(root,"gold-rush","2.7.1"),"observations","deadlines","intentions","measurements");
        await CheckDiscovery(Path.Combine(root,"the-last-beacon","2.7.0"),"measurements","assertions","conclusions","corrections");
        Console.WriteLine("Passed automatic discovery and replay for all seven connected reasoning checks.");
    }

    private static async Task CheckDiscovery(string path,params string[] required)
    {
        var package=StoryPackage.Load(path);
        var report=await VirtualReaders.DiscoverAsync(package);
        foreach (var kind in required)
        {
            var route=report.Paths.Single(p=>p.Steps.LastOrDefault() is { Kind:"verify" } step && step.Input==kind);
            Check.That(route.Status=="passed" && route.Failure==null,$"The search must exercise {kind}.");
            var repeated=await VirtualReaders.ReplayAsync(package,report,route.Id);
            Check.That(repeated.Status=="passed" && repeated.Failure==null && route.Steps.SequenceEqual(repeated.Steps),
                $"The discovered {kind} path and final observation must replay identically.");
        }
    }
}
