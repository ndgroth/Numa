using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class SeededVirtualReaderChecks
{
    private const string Private = "The diver hid a receipt inside the tide clock.";
    private const string Closed = "The copper shutter is down.";
    private const string Open = "The copper shutter is raised.";

    internal static async Task RunAsync()
    {
        await UnseenManuscriptAsync();
        await SharedContinuationAsync();
        foreach (var scheduled in new[] { false, true })
        {
            var clean = await VirtualReaders.RunAsync(Station(scheduled:scheduled));
            Check.That(clean.Paths.Single(p=>p.Id=="source") is { Status:"passed", Steps.Count:2 },
                "a valid route with the correct fixture and no disclosed secret passes");
        }
        await ExpectAsync(() => Station(disclose:true),"private-knowledge",1);
        await ExpectAsync(() => Station(stale:true),"contradiction",1);
        await ExpectAsync(() => Station(stale:true,scheduled:true),"forgotten-event",2);
        await ExpectAsync(() => Station(loop:true),"repetition",2);
        await ExpectAsync(() => Station(exhaustClock:true),"impossible-action",1);
        await ExpectAsync(() => Station(brokenExit:true),"dead-end",1);
        Console.WriteLine("Passed an unseen manuscript and offline reproduction of six seeded virtual reader faults.");
    }

    private static async Task SharedContinuationAsync()
    {
        var book = new BookEdition
        {
            Id = "overnight", Edition = "1.0", Title = "Overnight", Author = "Writer", Cover = "cover.png",
            Description = "An evening train.", StartScene = "platform",
            Facts = [new() { Id = "booked", Label = "The berth was reserved.", Kind = "condition" }],
            EventRules = [new("reserve", new("platform", "reserve-berth"), "protagonist", "platform", "The berth was reserved.")
                { Delay = 1, Add = ["booked"] }],
            Scenes = [
                new() { Id = "platform", Title = "Platform", Location = "Station", Passage = "The train is ready.",
                    Actions = [
                        new() { Id = "direct", Label = "Go to the private berth", To = "berth", Requires = ["booked"],
                            Passage = "The conductor unlocks the berth." },
                        new() { Id = "normal", Label = "Board the train", To = "coach", Passage = "The conductor checks the ticket." },
                        new() { Id = "reserve-berth", Label = "Reserve a berth", Minutes = 1, Add = ["booked"],
                            Passage = "The reservation goes through." }
                    ] },
                new() { Id = "berth", Title = "Berth", Location = "Train", Passage = "The window is shut.", Ending = true },
                new() { Id = "coach", Title = "Coach", Location = "Train", Passage = "The coach is quiet.", Ending = true }
            ]
        };
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book, JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        var report = await VirtualReaders.RunAsync(package);
        var pair = report.Pairs.Single(p => p.Right == "events-changed");
        var first = report.Paths.Single(p => p.Id == pair.Left);
        var second = report.Paths.Single(p => p.Id == pair.Right);
        Check.That(pair is { Failure: null, Progress: { SharedSteps: 1, Stop: "both-ended", LeftScene: "coach", RightScene: "coach" } } &&
            first.Steps.Last().Input == "normal" && second.Steps.Last().Input == "normal" &&
            pair.Checkpoints?.FirstOrDefault() is { After: 0 } initial && initial.StateDifferences.Contains("eligible actions"),
            $"a newly ranked opening can differ while both readers still have a valid common continuation. {pair.Progress} · " +
            $"{pair.Failure} · {string.Join(", ", first.Steps.Select(s => s.Input))} / {string.Join(", ", second.Steps.Select(s => s.Input))}");
        Check.That(report.Paths.Single(p => p.Id == "challenge").Steps is [{ Kind: "reject-gate", Input: "unavailable", Offset: 0 }],
            "guarded route labels stay out of an offline refusal trace");
    }

    private static async Task ExpectAsync(Func<StoryPackage> load, string code, int turn)
    {
        var report = await VirtualReaders.RunAsync(load());
        var path = report.Paths.Single(p => p.Id == "source");
        Check.That(path.Status == "failed" && path.Failure?.Code == code && path.Failure.Turn == turn &&
            path.Steps.Count == turn, $"expected {code} at command {turn}, got {path.Status} {path.Failure}");
        var saved = JsonSerializer.SerializeToUtf8Bytes(report,JsonSerializerOptions.Web);
        Check.That(!System.Text.Encoding.UTF8.GetString(saved).Contains(Private,StringComparison.Ordinal),
            "a virtual reader report does not publish the undisclosed text that triggered a finding");
        var restored = JsonSerializer.Deserialize<VirtualReaderReport>(saved,JsonSerializerOptions.Web)!;
        var replay = await VirtualReaders.ReplayAsync(load(),restored,path.Id);
        Check.That(replay.Status == "failed" && replay.Failure == path.Failure &&
            replay.Steps.SequenceEqual(path.Steps), $"replay finds the same first {code} and stops at that command");
    }

    private static StoryPackage Station(bool disclose=false, bool stale=false, bool scheduled=false,
        bool loop=false, bool exhaustClock=false, bool brokenExit=false)
    {
        var start = new Scene
        {
            Id="quay",Title="The boarding gate",Location="Quay",Passage=Closed,Fixtures=["shutter"],
            Actions=[new() { Id="ring",Label="Ring the bell", Passage="The bell sounds.",
                To=loop ? null : "landing", Minutes=loop ? 0 : 1,
                Add=loop || scheduled ? [] : ["raised","secret"] }]
        };
        var landing = new Scene
        {
            Id="landing",Title="The pier",Location="Quay",Fixtures=["shutter"],
            Passage=disclose ? Private : scheduled || stale ? Closed : Open,
            Actions=[new() { Id="walk",Label="Walk to the cabin",Passage="A short walk.",Minutes=2,To="cabin" }]
        };
        var cabin = new Scene { Id="cabin",Title="Cabin",Location="Quay",Fixtures=["shutter"],
            Passage=stale ? Closed : Open,Ending=true };
        var book = new BookEdition
        {
            Id="tide-clock",Edition="1.0",Title="Tide Clock",Author="Writer",Description="A crossing.",
            Cover="cover.png",StartScene=start.Id,Scenes=loop ? [start] : [start,landing,cabin],
            // This intentionally exhausts the story clock on the first offered action.
            Scenarios=[new() {Id="board",Title="At the quay",Scene=start.Id,InitialFacts=["down"],
                StartMinute=exhaustClock ? int.MaxValue : 0}],
            Facts=[
                new() { Id="down",Kind="condition",Fixture="shutter",Label=Closed },
                new() { Id="raised",Kind="condition",Fixture="shutter",Label=Open },
                new() { Id="secret",Kind="knowledge",Label=Private,KnownTo=["diver"] }
            ],
            EventRules=scheduled ? [new("raise",new("quay","ring"),"protagonist","quay","Open the boarding gate.")
                { Delay=2,Add=["raised"] }] : []
        };
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web),"""{"entries":[]}"""u8.ToArray());
        // A missing exit is normally rejected by load-time reachability. Simulate
        // a lost route after validation on each fresh, in-memory test copy only.
        if (brokenExit) package.Book.Scenes.Single(s => s.Id == "landing").Actions.Clear();
        return package;
    }

    private static async Task UnseenManuscriptAsync()
    {
        var source = new ImportedBook("floodlights.pdf","harbour-lights",2,[
            new(1,"Dusk",[new("west",1,1,"Eda waited at the west pier. Oren watched Eda.")]),
            new(2,"The crossing",[new("east",2,2,"Eda noticed the red lights along the east pier.")])
        ],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("Floodlights","Writer","",["Eda"]));
        var lead = draft.Cast.Single(p => p.Name=="Eda");
        var root = Directory.CreateTempSubdirectory("numa-seeded-readers-");
        try
        {
            var directory = Path.Combine(root.FullName,"floodlights");
            EditionCompiler.Write(directory,"floodlights","1.0","Floodlights","Writer",draft,source,[lead.Id]);
            var package = StoryPackage.Load(directory);
            var report = await VirtualReaders.RunAsync(package);
            var sourcePath = report.Paths.Single(p => p.Id == "source");
            Check.That(sourcePath is { Scenario:"as-source-narrator", Status:"passed", Steps.Count: >=2 } &&
                report.Paths.All(p=>p.Failure==null) && report.Pairs.Any(p=>p.Failure==null),
                "a new manuscript completes its original route and paired playtest without a false alarm. " +
                string.Join("; ", report.Paths.Select(p => $"{p.Id} {p.Status} ({p.Steps.Count}): {p.Failure ?? (object?)p.Note}")) +
                $" · {report.Pairs.Count} comparisons");
            Check.That(sourcePath.Completion is { Reason: "ending", Revision: >= 2 } &&
                sourcePath.Steps.Any(step => step.Kind == "choice" && ReadingControls.PassageLink(
                    package.Book.FindScene(step.SceneId)!.Actions.Single(a => a.Id == step.Input))),
                "ordinary chapter navigation reaches the ending with no suggestion card");
            var weather = report.Pairs.Single(p => p.Right == "weather-changed");
            Check.That(weather.Progress is { SharedSteps: > 0, Stop: "both-ended" } &&
                weather.Checkpoints?.FirstOrDefault() is { After: 0 } initial &&
                initial.VisibleDifferences.Contains("surroundings"),
                "compare the weather change immediately and record why the shared continuation ended");

            var replay = await VirtualReaders.ReplayAsync(StoryPackage.Load(directory),report,sourcePath.Id);
            Check.That(replay.Status=="passed" && VirtualReaders.FirstReplayDifference(sourcePath,replay) == null,
                "a fresh import replays from a separate package load");
            var legacy = sourcePath with { Completion = null, Steps = sourcePath.Steps.Select(s => s with { Receipt = null }).ToArray() };
            Check.That(VirtualReaders.FirstReplayDifference(legacy,replay) == null,
                "older reports can replay without optional receipts or completion details");
            var staleEnding = sourcePath with { Completion = sourcePath.Completion! with { SceneId = "another-ending" } };
            Check.That(VirtualReaders.FirstReplayDifference(staleEnding,replay) is { Step: null },
                "a changed terminal scene is still a mismatch with matching inputs");
            var altered = sourcePath with { Steps = [sourcePath.Steps[0] with { Receipt = "changed" }, .. sourcePath.Steps.Skip(1)] };
            Check.That(VirtualReaders.FirstReplayDifference(altered,replay) is { Step: 1 },
                "name the first mismatched receipt");
            await Check.ThrowsAsync<InvalidDataException>(() =>
                VirtualReaders.ReplayAsync(package, report with { Paths = [sourcePath, sourcePath] }, sourcePath.Id),
                "duplicate path identifiers cannot select a replay");
        }
        finally { root.Delete(true); }
    }
}
