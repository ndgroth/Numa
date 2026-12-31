using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingLightingChecks
{
    private static IReadOnlyList<LightingCue> Cues(ReadingView view) => view.LightingAt(0);

    internal static async Task RunAsync()
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        ReaderLibrary Reader(BookCatalog catalog) => new(catalog, store, new TestIdentity("reader-a", registered:true), writer, menus);

        var catalog = new BookCatalog(Program.LatestBookPath(Program.NikaId));
        var reader = Reader(catalog);
        var edition = catalog.Current(Program.NikaId).Book;
        var start = edition.Scenarios.Single(s => s.Id == "as-source-narrator").StartMinute;
        var picker = await reader.StartAsync(Program.NikaId);
        Check.That(Cues(picker).Count == 0, "choose a viewpoint before applying that scene's lighting");
        var max = await reader.ChoosePersonaAsync(picker.Id, picker.Revision,
            picker.Personas.Single(p => p.Name == "Max").ActionId, picker.SubmissionId);
        var cues = Cues(max);
        var afternoon = max.Passage.First(b => b.Text.StartsWith("That afternoon", StringComparison.Ordinal));
        Check.That(cues[0].Minute == (start == 0 ? null : start) && cues[0].Sky == "windy-clouds" && cues.All(c => c.Sky != "storm"),
            "opening keeps the established sky without borrowing tomorrow's forecast");
        Check.That(cues.Any(c => c.Minute == 840 && c.End == afternoon.WordStart + 2 && !c.Paced) &&
            cues[^1].PhaseLabel == "Before dawn", "afternoon and predawn arrive with the prose");
        var sourceReading = await reader.StartAsync(Program.NikaId, "as-source-narrator");
        foreach (var opening in new[] { max, sourceReading })
        {
            var phases = Cues(opening);
            var errands = opening.Passage.First(b => b.Text.StartsWith("That afternoon", StringComparison.Ordinal));
            var rain = opening.Passage.First(b => b.Text.StartsWith("Rain woke him before dawn", StringComparison.Ordinal));
            LightingCue At(int end) => phases.Last(c => c.End <= end);
            Check.That(opening.Context is { NarrativeTime: true } context && opening.Minute == start &&
                (start == 0 ? context is { RelativeTime: true, Time: "Time unspecified" } :
                    !context.RelativeTime && context.Time.EndsWith("12:30", StringComparison.Ordinal)) &&
                At(errands.WordStart + 1).Minute != 840 && At(errands.WordStart + 2).Minute == 840 &&
                At(rain.WordStart + 4).PhaseLabel == "Afternoon" && At(rain.WordStart + 5).PhaseLabel == "Before dawn",
                "Max and the complete book reveal each time only once its last word is on the page");
            Check.That(phases.Any(c => c.Paced && c.End < 480) &&
                (start == 0 ? At(480) is { Minute: null, ClockLabel: not null } :
                    At(0).Minute == 750 && At(480).Minute is > 750 and < 760 &&
                    At(rain.WordStart + 5).ClockLabel == "Day 2 · 05:00"),
                "the opening conversation advances the displayed minutes without charging a turn");
        }
        var library = await reader.ChooseAsync(sourceReading.Id, sourceReading.Revision,
            sourceReading.ContinueReading!.Id, sourceReading.SubmissionId);
        var shelves = await reader.ChooseAsync(library.Id, library.Revision, library.ContinueReading!.Id, library.SubmissionId);
        var firstChapter = edition.Scenes.Single(s => s.ViewpointId == "source-narrator" && s.Chapter == 1);
        var anchored = firstChapter.Actions.Single(a => a.Id == sourceReading.ContinueReading!.Id).Minutes > 0;
        Check.That(library.Departure is null && shelves.Departure is null && library.Context!.TimeUnspecified != anchored &&
            (anchored ? library.Minute > start && shelves.Minute > library.Minute : library.Minute == start && shelves.Minute == start) &&
            Cues(library).Any(c => c.PhaseLabel == "Late afternoon") &&
            Cues(shelves).Any(c => c.PhaseLabel == "Evening"),
            "chapter links preserve authored time jumps while earlier untimed editions still follow the prose");
        Check.That(new DecisionHint(2940) { ChangesChapter = true }.DurationLabel() == "Next scene in 2 days 1 h" &&
            new DecisionHint(5).DurationLabel() == "≈ 5 min", "readers see the interval to a new scene separately from local effort");
        var restored = await reader.GetAsync(max.Id);
        Check.That(restored.Revision == max.Revision && Cues(restored).SequenceEqual(cues) &&
            restored.History.SequenceEqual(max.History), "reopening the linked chapter retains the same lighting boundaries");
        var other = await reader.StartAsync(Program.NikaId);
        var karla = await reader.ChoosePersonaAsync(other.Id, other.Revision,
            other.Personas.Single(p => p.Name == "Karla").ActionId, other.SubmissionId);
        Check.That(Cues(karla).SequenceEqual(Cues(await reader.GetAsync(karla.Id))) &&
            !Cues(karla).SequenceEqual(cues), "the alternate viewpoint uses its own passage");

        var scratch = Directory.CreateTempSubdirectory("numa-lighting-clock-");
        try
        {
            var book = new BookEdition
            {
                FormatVersion = 12, Id = "ferry", Edition = "1.0", Title = "The crossing", Author = "Author",
                Description = "A night watch.", Cover = "cover.png", StartScene = "quay", Calendar = new(),
                NarrativeStyle = new() { Perspective="Third person", Tense="Present", Tone="Quiet" }, IncidentalPolicy = new(),
                Scenes = [
                    new() { Id = "quay", Title = "The quay", Location = "Quay", Passage = "The river narrows here.",
                        Actions = [new() { Id = "board", Label = "Board the ferry", Passage = "The gangway creaks.", To = "cabin" }] },
                    new() { Id = "cabin", Title = "The cabin", Location = "Cabin", Passage = "The watch begins.", Ending = true }
                ]
            };
            File.Copy(Program.Fixture("station","assets","cover.png"), Path.Combine(scratch.CreateSubdirectory("assets").FullName,book.Cover));
            await File.WriteAllBytesAsync(Path.Combine(scratch.FullName,"book.json"), JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(scratch.FullName,"world.json"), """{"entries":[]}""");
            await File.WriteAllTextAsync(Path.Combine(scratch.FullName,"catalog.json"), """
                {"lightingByScene":{"cabin":{"phase":"evening","light":"candle"}},
                 "weatherByScene":{"cabin":{"today":"fog","tomorrow":"snow"}}}
                """);
            await store.GrantBookAsync("reader-a", book.Id, default);
            var ferry = Reader(new BookCatalog(scratch.FullName));
            var quay = await ferry.StartAsync(book.Id);
            var waited = await ferry.CustomAsync(quay.Id, quay.Revision, "wait 720 minutes", quay.SubmissionId);
            Check.That(Cues(quay) is [{ Minute: 0 }] && Cues(waited) is [{ Minute: 720 }] &&
                quay.Context is { RelativeTime: false } && quay.Context.Time.EndsWith("00:00", StringComparison.Ordinal) &&
                waited.Context is { RelativeTime: false } && waited.Context.Time.EndsWith("12:00", StringComparison.Ordinal),
                "an explicit standard calendar advances with a normal wait");
            var dark = await ferry.ChangeEnvironmentAsync(quay.Id, waited.Revision, "switch off the lights");
            var reset = await ferry.ChangeEnvironmentAsync(quay.Id, dark.Revision, "turn the lights back on");
            Check.That(Cues(dark).All(c => c.Blackout) && Cues(reset).All(c => !c.Blackout && c.Light != "dark"),
                "a reader blackout and reset follow saved conditions");
            var cabin = await ferry.ChooseAsync(quay.Id, reset.Revision, "board", reset.SubmissionId);
            var arrival = cabin.Passage.Single(b => b.BeginsArrival);
            Check.That(Cues(cabin) is [{ Light:null, Sky:null }, { Minute:1140, Light:"candle", Indoors:true, Sky:"fog" } entry] &&
                entry.End == arrival.WordStart + 1, "the new room and its sky begin at the arrival word");

            var source = new SourceSegment[] {
                new([new("At dawn she read the chart.",0)], 18, []),
                new([new("She lit a lamp.",6)], 27, []),
                new([new("By evening",10,"Passenger"), new("At night",12) { IsCorrespondence = true }], null, [])
            };
            var split = quay with { SourceSegments = source };
            Check.That(split.LightingAt(0)[^1] is { Minute:360, Light:null } &&
                split.LightingAt(2) is [{ Minute:360, Light:"warm" }] && split.LightingAt(3).Count == 0,
                "later segments inherit only reached cues, excluding speech and correspondence");
            var wet = quay with { SourceSegments = [
                new([new("The rain was heavy.",0)], 18, []),
                new([new("There was lightning.",4), new("She remembered the rain had stopped.",7)], 27, []),
                new([new("The rain had stopped.",13)], null, [])
            ] };
            Check.That(wet.LightingAt(0) is [{ Sky:null }, { End:4, Sky:"rain", WeatherChanged:true }] &&
                wet.LightingAt(1) is [{ Sky:"rain" }, { End:7, Sky:"storm" }] &&
                wet.LightingAt(2) is [{ Sky:"storm" }, { End:17, Sky:null }] &&
                wet.LightingAt(1)[^1].Sky == "storm",
                "observed rain, lightning and clearing are local to the reached page, reversible and independent of memory");
            var shared = new ChapterConditions(new(0, 1140), new(), null);
            var overnight = shared.Cues("At night it was raining. After midnight the rain stopped.", []);
            Check.That(overnight is [{ Minute:1140 }, { Minute:1320 }, { Minute:1320, Sky:"rain" },
                    { Minute:120, Sky:"rain", PhaseLabel:"Night" }, { Minute:120, Sky:null }] &&
                ReadingLighting.ClockMinute(new(), 1500) == 60 &&
                ReadingLighting.ClockMinute(null, 60) == 60 &&
                ReadingLighting.ClockMinute(null, null) == null &&
                ReadingLighting.ClockMinute(new() { MinutesPerDay = 900 }, 60) == null,
                "shared chapters distinguish night from after midnight and allow a dated scenario or standard clock");
            CheckPassageTime();
        }
        finally { scratch.Delete(true); }
        Check.That(provider.Calls == 0, "the lighting projection makes no generation requests");
        Console.WriteLine("Passed story time, environment, Nika viewpoints, source cuts, arrival and lighting replay.");
    }

    private static void CheckPassageTime()
    {
        static string Words(int count) => string.Join(' ', Enumerable.Repeat("yes", count));
        var clock = new PassageTimeline(new(0, 750), null, 750);
        var first = clock.Read([new(Words(144), 0, "Passenger")]);
        var second = clock.Read([new("At 20:30 I leave.", 144, "Passenger"),
            new("It was 23:50.", 148) { IsCorrespondence = true },
            new("Ten minutes later she stood up. At 23:59 she left.", 151),
            new(Words(150), 161, "Captain")]);
        Check.That(first is [{ Minute: 750 }] &&
            second is [{ Minute: 750 }, { Minute: 751, Paced: true },
                { End: 154, Minute: 761 }, { End: 159, Minute: 1439 },
                { Minute: 0, ClockLabel: "Day 2 · 00:00", Paced: true }],
            "pace crosses cuts, ignores times in dialogue and correspondence, and restarts at an observed hour");

        static IReadOnlyList<LightingCue> FromNoon(string text) =>
            new PassageTimeline(new(0, 750), null, 750).Read([new(text, 0)]);
        Check.That(FromNoon("He wasted 4h looking for his phone.") is
            [{ Minute: 750 }, { Minute: 990, End: 3, Paced: false, ClockLabel: "Day 1 · 16:30", PhaseLabel: "Late afternoon" }] &&
            FromNoon("He spent four hours looking for his phone. Ten minutes later he found it.")[^1].Minute == 1000 &&
            FromNoon("He waited a day. Six days later he left.")[^1].ClockLabel == "Day 8 · 12:30" &&
            FromNoon("It was 23:30. He slept for 8h.")[^1].ClockLabel == "Day 2 · 07:30" &&
            FromNoon("It was 10:00. The following afternoon he returned.")[^1].ClockLabel == "Day 2 · 14:00",
            "completed actions and explicit date changes control the clock and grade independently of text length");
        Check.That(FromNoon(Words(600) + ".") is [{ Minute: 750 }] &&
            FromNoon("“He wasted 4h looking for his phone,” she said.") is [{ Minute: 750 }] &&
            FromNoon("The house was a good ten minutes beyond the loop.") is [{ Minute: 750 }],
            "length, reported durations and travel estimates cannot impose a time jump");
        var resumed = new PassageTimeline(new(0, 750, "daylight"), null, 750);
        resumed.Restore("He wasted 4h looking for his phone.");
        resumed.Advance(10);
        Check.That(resumed.Read([new("The search lasted three hours.", 0)]) is
                [{ Minute: 1000 }, { Minute: 1180, ClockLabel: "Day 1 · 19:40", Light: null }],
            "a local turn keeps the previous interval, adds the timed action once and clears daylight at dusk");

        var shared = new PassageTimeline(new(0, 750), null, 750, shared: true);
        shared.Read(CorrespondenceLayout.Page(string.Concat(Enumerable.Repeat("She paced. ", 10))));
        var lines = shared.Read(CorrespondenceLayout.Page("He sat.\n\nShe left. He nodded."));
        Check.That(lines is [{ Minute: 750 }, { Minute: 751, Paced: true } tick] && tick.End == "He sat.She left.".Length,
            "shared pages carry partial minutes while screen positions omit paragraph separators");
        var dated = new PassageTimeline(new(0, 1439), new() { DaysPerYear = 1 }, 1439);
        Check.That(dated.Read([new("A minute later the bell rang.", 0)])[^1].ClockLabel == "Year 2, day 1 · 00:00" &&
            FromNoon("The clock read 12:29.")[^1].ClockLabel ==
                "Day 1 · 12:29", "dates roll at midnight but not for small corrections to an estimate");
    }
}
