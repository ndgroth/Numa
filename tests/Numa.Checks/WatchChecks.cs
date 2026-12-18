using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class WatchChecks
{
    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Play(PublishedBook book,SavedRun prior,params string[] steps)
    {
        foreach (var step in steps)
            prior = await PreviewNavigation.AdvanceAsync(book,prior,null,step,()=>null);
        return prior;
    }

    private static BookEdition Fixture(bool visible = true,int version = 19) => new()
    {
        Id="office", Title="The quay", Author="Writer", Description="A crossing", Edition="1.0", FormatVersion=version,
        StartScene="desk", Cover="cover.png", IncidentalPolicy=new(),
        NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
        Facts=[new() { Id="started", Kind="event",Label="The first page is dry." },
            new() { Id="finished", Kind="event", Label="The book is dry." }],
        Scenes=[new()
        {
            Id="desk", Title="Desk",Location="Wharf", ViewpointName="Tay",
            Passage="The gate is shut. A book lies on the desk.",
            People=[new() { Id="clerk",Name="Ren",ObservesActions=true },new() { Id="porter",Name="Vic" }],
            World=new() { Senses=visible ? ["sight","hearing"] : ["hearing"], Reality=new()
                { Encounters=[new("visit","porter","enter","Vic steps inside.") { AfterMinutes=5 }] } },
            Actions=[
                new() { Id="stay",Label="Remain here",Passage="I stand still." },
                new() { Id="dry",Label="Dry the book",Minutes=12,Passage="The book is dry.",Add=["finished"],
                    Timing=new("I put down the cloth.") { Activity="working", Phases=[new(2) { Add=["started"] }] } }
            ]
        }],
        EventRules=[new("open",null,"clerk","desk","Let people onto the quay.")
            { OnEntry=["desk"],Delay=3,Discoveries=visible ? [new("desk","The gate opens.")] : [] }]
    };

    internal static async Task RunAsync()
    {
        Check.Throws<BookValidationException>(()=>Fixture(version:18).Validate(),"Activity needs format 19.");
        var data = Fixture();
        data.Scenes.Add(new()
        {
            Id="room",Title="Office",Location="Office",ViewpointId="clerk", ViewpointName="Ren",
            Passage="I have the desk number.",Actions=[
                new() { Id="call-desk",Label="Call the desk", Passage="I dial the number. Are you ready?", To="desk",
                    Message=new("call","send","I dial the number.")
                        { Channel="phone",Topic="the crossing",RecipientId="protagonist",Text="Are you ready?",Delay=4 } },
                new() { Id="stay-inside",Label="Stay inside",Passage="I wait." }]
        });
        data.Scenarios.Add(new() { Id="caller",Title="The caller",Scene="room" });
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        var book = new PublishedBook(package.Book,package.Guide,"watch",new Dictionary<string,string>());
        var opening = PreviewNavigation.Open(book,package.StartReading());
        var armed = Reload(await Play(book,opening,"Tell me when the gate opens."));
        var stopped = await Play(book,armed,"wait 20 minutes");
        Check.That(stopped.State.Minute == 3 && stopped.State.Revision == 2 &&
            stopped.State.Directives.Any(d => d.Kind == "fulfilled") &&
            stopped.Moments[^1].Text.Contains("gate opens") &&
            (await Play(book,stopped,"wait 10 minutes")).State.Minute == 13,
            "An observable one-shot watch interrupts a long wait exactly once.");
        var other = await Play(book,armed,"cancel intention 1","wait 20 minutes");
        Check.That(other.State.Minute == 20 && armed.State.Directives.Count == 1,"Cancelling stays on the fork.");
        var work = await Play(book,opening,"Keep working until somebody arrives.");
        Check.That(work.State.Minute == 5 && work.State.Facts.SequenceEqual(["started"]) &&
            work.Moments[^1].Text.Contains("put down the cloth") &&
            work.State.Turns.Single().ActionId == "interrupted:dry",
            "The job stops at a visible arrival, keeping earned progress without completion.");
        var reminder = Reload(await Play(book,opening,"If nobody calls by noon, remind me to leave."));
        var noon = await Play(book,reminder,"wait 24 hours");
        Check.That(noon.State.Minute == 720 && noon.Moments[^1].Text.Contains("Reminder to leave") &&
            noon.State.SceneId == "desk", "An absence reminder has a deadline and cannot move the reader.");
        var call = await Play(book,PreviewNavigation.Open(book,package.StartReading("caller")),"call-desk");
        var answered = Reload(await Play(book,call,"If nobody calls by noon, remind me to leave.","Wait until someone calls."));
        Check.That(answered.State.Minute == 4 && answered.State.Directives.Any(d => d.Kind == "fulfilled") &&
            (await Play(book,answered,"wait 24 hours")).State.ClockHistory.All(e => !e.Text.Contains("Reminder to leave")),
            "An incoming call satisfies the watch and suppresses a conflicting absence reminder after reload.");
        var hidden = Fixture(false);
        var start = StoryEngine.Start(hidden);
        var blind = ReaderIntentions.Control(hidden,start,"Wait until somebody arrives, up to 9 minutes.",
            StoryEngine.Available(hidden,start));
        Check.That(blind?.State.Minute == 9 && blind.Value.State.ClockHistory.All(c => !c.Text.Contains("has arrived")),
            "An unobserved event never shortens a watch.");
        var report = await VirtualReaders.DiscoverAsync(package);
        foreach (var path in report.Paths)
        {
            var replay = await VirtualReaders.ReplayAsync(package,report,path.Id);
            var legacyJob = path.Steps.LastOrDefault()?.Input is "elapsed-work" or "repeat-work";
            Check.That((legacyJob ? path.Failure?.Code == path.Steps[^1].Input : path.Failure == null) &&
                path.Failure == replay.Failure && path.Steps.SequenceEqual(replay.Steps),
                $"Each bounded variation replays from a fresh opening, including legacy work failures ({path.Id}).");
        }
        Check.That(report.Paths.Count(p => p.Failure != null) == 2, "Both legacy work faults were found.");
        var current = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(Fixture(version:20),JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        var corrected = await VirtualReaders.DiscoverAsync(current);
        Check.That(corrected.Paths.All(p => p.Failure == null) &&
            corrected.Paths.Any(p => p.Steps.LastOrDefault()?.Input == "elapsed-work") &&
            corrected.Paths.Any(p => p.Steps.LastOrDefault()?.Input == "repeat-work"),
            "The same work tests pass with time and completion receipts.");
        Check.That(report.Paths.Any(p => p.Id.StartsWith("check-privacy-")), "Discovery checks alternate private evidence.");
        Console.WriteLine("Passed conditional waits, observable arrivals, cancellable reminders, timed work and private variations.");
    }

    internal static async Task CandidateAsync(PublishedBook gold)
    {
        var gate = await Play(gold,PreviewNavigation.Open(gold,gold.StartReading(null)),
            "open-gate","take-room","learn-the-gate","try-latch-yourself");
        var inquiry = await Play(gold,gate,"wait 4 minutes");
        var watch = await Play(gold,gate,"Tell me when the gate opens.","leave-side-gate-ajar");
        Check.That(watch.State.Directives.Any(d => d.Kind == "fulfilled") &&
            watch.Moments[^1].Text.Contains("The gate is open."),"A visible fixture change triggers the saved reminder.");
        Check.That(inquiry.State.Events.Any(e => e.RuleId == "price-catch" && e.Outcome == EventOutcome.Applied),
            "An informative inspection changes the planned estimate.");
        var mark = await Play(gold,gate,"gate-ask-wear","How do you know?");
        Check.That(mark.Moments[^1].Text.Contains("myself"),"The witness explains the source of the mark.");
        if (gold.Book.FormatVersion >= 20)
        {
            var verified = Reload(await Play(gold,mark,"verify-wear"));
            int Score(SavedRun s,string topic) => KnowledgeHistory.Reliability(s.State,"protagonist","graham-pike",topic);
            Check.That(Score(mark,"the mark on the post")==0 && Score(verified,"the mark on the post")==1 &&
                Score(verified,"the wages")==0,
                "Checking Graham's statement supports this subject only on the branch that examined the catch.");
        }
        var question = Reload(await Play(gold,gate,"test-gate-weight"));
        var compound = await Play(gold,question,"It's the catch. When will you fix it?");
        Check.That(compound.Moments[^1].Text.Contains("binds") && compound.Moments[^1].Text.Contains("agree to the price"),
            "A single line answers and asks about repairs.");
        var sent = Reload(await Play(gold,gate,"back-to-back-steps","prepare-gate-text","send-gate-text"));
        var soon = await Play(gold,sent,"Wait until Graham replies, up to 4 minutes.");
        Check.That(soon.State.Minute == sent.State.Minute+4 &&
            Correspondence.Status(soon.State,"gate-reply","protagonist")==null,
            "A deadline can arrive before a reply.");
        foreach (var line in new[] { "Wait for Graham's reply.", "Wait until Graham replies, but no longer than ten minutes.",
            "Keep working until Graham replies." })
        {
            var received = await Play(gold,sent,line);
            await Check.ThrowsAsync<ClarificationNeeded>(() => Play(gold,received,"Wait for Graham's reply."),
                "A second wait cannot skip over an unread reply.");
            Check.That(received.State.Minute == sent.State.Minute+6 &&
                Correspondence.Status(received.State,"gate-reply","protagonist") == "delivered" &&
                received.State.CharacterMemories.All(m => m.CharacterId!="protagonist" || m.Topic!="The barrow wheel") &&
                !received.Moments[^1].Text.Contains("Give me room"),"A visible reply stops activity before its contents are known.");
        }
        Console.WriteLine("Passed staged combined questions, explanation, informed plans, timed work and reply deadlines.");
    }
}
