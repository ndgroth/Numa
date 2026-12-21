using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class InterruptibleChecks
{
    private const string Interrupted = "I stopped short of the crossing.";
    private const string Seen = "The gate clanged shut.";
    private const string Completed = "I closed the gate from the far bank.";
    private const string Route = "Walk across the bridge";

    private static BookEdition Bridge(int format = 15, bool visible = true, ActionTiming? timing = null,
        StoryCalendar? calendar = null, CharacterRealityRules? reality = null)
    {
        return new()
        {
            Id = "timed-bridge", Edition = "1.0", FormatVersion = format, Title = "The crossing", Author = "Writer",
            Description = "The gate at the bridge", StartScene = "quay", Cover = "cover.png", Calendar = calendar,
            NarrativeStyle = new() { Perspective = "First person", Tense = "Past", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Facts = new[] { "open", "started", "midway", "late", "crossed", "witness" }
                .Select(id => new FactDefinition { Id = id, Kind = "event", Label = id }).ToList(),
            Scenes = [
                new()
                {
                    Id = "quay", Title = "The quay", Location = "Wharf", ViewpointName = "Ada", Passage = "The bell hung over the bridge.",
                    People = [new() { Id = "kit", Name = "Kit", ObservesActions = true }],
                    World = new() { Reality = reality, Routes = [new("walk", 5) { RequiresFact = "open" }] },
                    Actions = [
                        new() { Id = "open", Label = "Open the gate", Passage = "The gate swung back.", Add = ["open"] },
                        new() { Id = "run", Label = "Run across", Passage = Completed, Requires = ["open"], Minutes = 2,
                            Timing = new(Interrupted), Add = ["crossed"], Remove = ["open"], To = "bank" },
                        new() { Id = "walk", Label = Route, Passage = Completed, Minutes = 1, Add = ["crossed"],
                            Remove = ["open"], To = "bank", WitnessSummary = "crossed the bridge",
                            Timing = timing ?? new(Interrupted)
                            {
                                Phases = [new(0) { Add = ["started"] }, new(2) { Add = ["midway"] }, new(4) { Add = ["late"] }]
                            } },
                        new() { Id = "rest", Label = "Rest here", Passage = "I paused." }
                    ]
                },
                new() { Id = "bank", Title = "Across", Location = "The opposite bank", Passage = "I was across.", Ending = true }
            ],
            EventRules = [
                new("close", new("quay", "open"), "kit", "quay", "Secure the crossing.")
                {
                    Delay = 3, Maintain = ["open"], Remove = ["open"],
                    Discoveries = visible ? [new("quay", Seen)] : []
                },
                new("observe", new("quay", "open"), "kit", "quay", "Watch for progress.")
                {
                    Delay = 3, Requires = ["started", "midway"], Forbids = ["late", "crossed"], Add = ["witness"]
                },
                new("archive", new("quay", "walk"), "kit", "quay", "Record the completed trip.") { Delay = 1 }
            ]
        };
    }

    internal static async Task Run()
    {
        var book = Bridge();
        var opening = StoryEngine.Start(book);
        var open = StoryEngine.Apply(book, opening, "open");
        var stopped = StoryEngine.Apply(book, open, "walk");
        Check.That(stopped is { Revision: 2, Minute: 3, SceneId: "quay" } &&
            stopped.Facts.ToHashSet().SetEquals(["started", "midway", "witness"]) &&
            stopped.Events is [{ Outcome: EventOutcome.Applied }, { Outcome: EventOutcome.Applied }] &&
            stopped.Turns[^1] is { Passage: Interrupted, Comparison: not null } &&
            !stopped.CharacterMemories.Any(m => m.Kind == "witnessed-action") &&
            open.Events.All(e => e.Outcome == EventOutcome.Pending) && open.Facts.SequenceEqual(["open"]),
            "a visible closure cancels the destination, credit and success triggers while retaining earlier work");
        var fast = StoryEngine.Apply(book, open, "run");
        Check.That(fast is { SceneId: "bank", Minute: 2 } && fast.Facts.SequenceEqual(["crossed"]) &&
            fast.Events.Single(e => e.RuleId == "close").Outcome == EventOutcome.Cancelled,
            "an early completion cancels the later closure in its own fork");
        var hidden = Walk(Bridge(visible: false));
        Check.That(hidden.Minute == 4 && hidden.Turns[^1].Passage == Interrupted && !hidden.Facts.Contains("late") &&
            hidden.CharacterMemories.All(m => m.Item != Seen),
            "an unseen closure is discovered at the next attempted phase without a private observation");
        var bell = Walk(Bridge(calendar: new()
        {
            Routines = [new("bell", "quay", 1, 0, "A bell rang.", "The bell", Interrupt: true)]
        }));
        Check.That(bell.Minute == 1 && bell.Facts.ToHashSet().SetEquals(["started", "open"]) &&
            bell.ClockHistory is [{ Interrupted: true }] && bell.Events.All(e => e.Outcome == EventOutcome.Pending),
            "an earlier interruption preempts later progress and events");
        var called = Walk(Bridge(reality: new()
        {
            Encounters = [new("call", "kit", "interrupt", "Kit called out.") { AfterMinutes = 2, Sense = "hearing" }]
        }));
        Check.That(called.Minute == 2 && !called.Facts.Contains("midway") && CharacterReality.Interrupted(called),
            "a timed encounter interrupts before a simultaneous phase");
        Check.Throws<BookValidationException>(() => Bridge(format: 14).Validate(), "timing requires format 15");
        Check.Throws<BookValidationException>(() => Bridge(timing: new(Interrupted)
            { Phases = [new(5) { Add = ["late"] }] }).Validate(), "progress must precede completion");
        Check.Throws<BookValidationException>(() => Bridge(timing: new(Interrupted)
            { Phases = [new(0) { Add = ["unknown"] }] }).Validate(), "phase effects must bind to real facts");
        await CheckReader(book);

        static Reading Walk(BookEdition edition) =>
            StoryEngine.Apply(edition, StoryEngine.Apply(edition, StoryEngine.Start(edition), "open"), "walk");
    }

    private static async Task CheckReader(BookEdition book)
    {
        var root = Directory.CreateTempSubdirectory("numa-action-timing-");
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "book.json"),
                JsonSerializer.SerializeToUtf8Bytes(book, JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "world.json"), """{"entries":[]}""");
            var assets = Directory.CreateDirectory(Path.Combine(root.FullName, "assets"));
            File.Copy(Program.Fixture("station", "assets", "cover.png"),
                Path.Combine(assets.FullName, book.Cover));
            var catalog = new BookCatalog(root.FullName);
            var published = catalog.Current(book.Id);
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (offline, menus) = ProviderStub.Services(http, false);
            ReaderLibrary Reader() => new(catalog, store, new TestIdentity("timing"), offline, menus);
            var start = await Reader().StartAsync(book.Id);
            var open = await Reader().ChooseAsync(start.Id, start.Revision, "open");
            var walk = await Reader().ChooseAsync(open.Id, open.Revision, "walk");
            var loaded = await Reader().GetAsync(walk.Id);
            var alternative = await Reader().ForkAsync(walk.Id, 1);
            var run = await Reader().CustomAsync(alternative.Id, alternative.Revision, "Run across");
            Check.That(loaded.Paragraphs.SequenceEqual(walk.Paragraphs) && loaded.Paragraphs.Contains(Interrupted) &&
                loaded.Paragraphs.Contains(Seen) && !loaded.Paragraphs.Contains(Completed) && loaded.Minute == 3 &&
                run.Ended && run.Minute == 2 && run.Paragraphs.Contains(Completed),
                "reloading preserves only the witnessed outcome and a fork can beat the clock");
            var preview = PreviewNavigation.Open(published, published.StartReading(null));
            preview = await PreviewNavigation.AdvanceAsync(published, preview, "open", null, () => null);
            preview = await PreviewNavigation.AdvanceAsync(published, preview, null, Route + " then rest here", () => null);
            Check.That(preview.Moments[^1].Text == loaded.History[^1].Text &&
                preview.Moments[^1].Sequence is { Completed: 0, Stopped: not null, Next: null } && provider.Calls == 0,
                "typed Studio plans stop on the same interruption without a generation call");
        }
        finally
        {
            root.Delete(true);
        }
    }
}
