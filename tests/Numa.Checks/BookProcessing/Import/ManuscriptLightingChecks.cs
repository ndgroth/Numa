using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ManuscriptLightingChecks
{
    internal static async Task RunAsync()
    {
        static void Expect(string passage, string? phase = null, string? light = null) =>
            Check.That(ManuscriptLighting.Observe(passage) == new SceneLighting(phase, light),
                $"Current lighting evidence for {passage}");
        Expect("At dawn she switched the bedside lamp off.", "dawn", "dark");
        Expect("The following morning the cabin was full of lamplight.", "morning", "warm");
        Expect("That afternoon they rowed upstream.", "afternoon");
        Expect("Rain woke him before dawn.", "predawn");
        Expect("Avant l’aube elle se leva.", "predawn");
        Expect("By evening he had put the books away.", "evening");
        Expect("In what remained of the afternoon light he could make out the shore.", "golden");
        Expect("The reading lamp was still burning.", light: "warm");
        Expect("It was a cloudless, northern, summer night.", "night");
        Expect("The night was pitch black. At dawn he opened his eyes.", "dawn");
        Expect("Just after midnight he turned on a desk lamp.", "midnight", "warm");
        Expect("She lit a candle at sunset.", "evening", "candle");
        Expect("It was night. The fluorescent tubes hummed overhead.", "night", "cool");
        Expect("Il faisait nuit. La pièce était baignée de clair de lune.", "night", "moon");
        Expect("À l’aube, elle alluma la lampe.", "dawn", "warm");
        Expect("Dans l’après-midi il est sorti en plein soleil.", "afternoon", "daylight");
        Expect("La pièce était dans le noir. Le courant revint.", light: "neutral");
        Expect("“It was night. The lights went out,” he said. « Elle alluma la lampe. »");
        Expect("They will leave at dawn. The weather forecast predicts snow by evening.");
        Expect("She could switch the lights off. They booked a room for the following evening.");
        Expect("She remembered the garden. Moonlight fell through the branches.");
        Expect("He nearly described what he had done that morning.");
        Expect("She saw the steps where she had sat in the evening.");
        Expect("She had lived there long enough to recognise the bell in daylight.");
        Expect("She told him how much better she did first thing in the morning.");
        Expect("He began to tell her how much better he did first thing in the morning.");
        Expect("On the third night the bell rang.", "night");
        Expect("At three in the morning a boat came ashore.", "overnight");
        Expect("After midnight the rain fell harder.", "overnight");
        Expect("Après minuit la pluie redoubla.", "overnight");
        Expect("À deux heures du matin elle ouvrit la fenêtre.", "overnight");
        Expect("If she switched the lamp off, he would be in darkness.");
        Expect("The fluorescent lights were not on. Elle n’alluma pas la lampe.");
        Expect("His morning walk, her soft dark hair and the tower that stays dark.");
        Expect("Her photograph showed a candlelit room. He bought a lamp.");
        Expect("He remembered the old room. He lit a candle.\n\nBy evening the lights came back.", "evening", "neutral");
        var paragraph = "At dawn she switched on the lamp. By evening she switched it off. The lights went out.";
        var cues = ManuscriptLighting.Cues(paragraph).ToArray();
        Check.That(cues.Select(c => c.Lighting).SequenceEqual(
            [new("dawn"), new(Light: "warm"), new("evening"), new(Light: "dark")]) &&
            cues[0].End == "At dawn".Length && cues[1].End == paragraph.IndexOf('.') &&
            cues[^1].End == paragraph.Length - 1, "lighting changes carry exact source boundaries");
        Check.That(!ManuscriptLighting.Cues(new string('x', 8192) + " At dawn").Any() &&
            ManuscriptLighting.Cues(string.Concat(Enumerable.Repeat("At dawn. ", 100))).Count() == 32,
            "long or repetitive blocks have bounded interpretation");
        CheckPageTime();
        CheckNarratedIntervals();
        var book = new BookEdition
        {
            StartScene = "choose-viewpoint",
            Scenes = [
                new() { Id = "choose-viewpoint", Passage = "The lights went out." },
                new() { Id = "pier", Chapter = 1, Passage = "At dawn she waited.\n\nBy evening the tide was in." },
                new() { Id = "inside", Chapter = 1, Passage = "She waited.\n\nShe lit a candle." },
                new() { Id = "outside", Chapter = 1, Passage = "He arrived\n\nat midnight.",
                    Interventions = [new("first", "He arrived".Length, "choice")] }
            ]
        };
        var entries = ManuscriptLighting.Analyze(book);
        Check.That(entries.Count == 1 && entries.GetValueOrDefault("pier") == new SceneLighting("dawn"),
            "the opening excludes picker cues, other viewpoints, later text and future decisions");
        await CheckCompilationAsync();
        Console.WriteLine("Passed English and French lighting cues, source positions, Studio compilation and catalogue validation.");
    }

    private static void CheckNarratedIntervals()
    {
        foreach (var (sentence, minutes) in new (string, int)[]
        {
            ("He wasted 4h looking for his phone.", 240), ("She spent four hours repairing the engine.", 240),
            ("He slept 8h.", 480), ("They waited for twenty minutes.", 20), ("They searched for four hours.", 240),
            ("It took him 2h30.", 150), ("The search lasted 45 minutes.", 45), ("4h later, they left.", 240),
            ("He walked for an hour and a half.", 90), ("She drove two hours and twenty minutes.", 140),
            ("Il a perdu 4 h à chercher son téléphone.", 240), ("Elle passa quatre heures à la gare.", 240),
            ("Ça lui a pris deux heures et demie.", 150), ("Ils attendirent pendant vingt minutes.", 20),
            ("La recherche a duré quarante-cinq minutes.", 45), ("Elle a dormi huit heures.", 480),
            ("Six days later, the gate reopened.", 8640), ("Two days passed.", 2880),
            ("Une semaine plus tard, il revint.", 10080), ("He waited a day.", 1440)
        })
            Check.That(ManuscriptLighting.PageCues(sentence).ToArray() is [{ ElapsedMinutes: var duration, ClockMinute: null }] &&
                duration == minutes, $"Complete narrated duration in {sentence}");

        Check.That(ManuscriptLighting.PageCues("He wasted 4h looking for his phone and then slept 8h.").ToArray()
                is [{ End: 12, ElapsedMinutes: 240 }, { ElapsedMinutes: 480 }] &&
            ManuscriptLighting.PageCues("The following afternoon the evening light faded.").ToArray()
                is [{ Lighting.Phase: "afternoon", ElapsedMinutes: 1440 }, { Lighting.Phase: "evening", ElapsedMinutes: null }] &&
            ManuscriptLighting.PageCues("À 4h il sortit.").Single() is { ClockMinute: 240, ElapsedMinutes: null },
            "elapsed cues use the last visible word and distinguish a time of day from a duration");

        foreach (var phrase in new[] {
            "He had wasted 4h looking for his phone.", "She planned to leave 4h later.", "They never slept eight hours.",
            "He said he spent four hours on the road.", "“He waited a day,” she said.", "He slept 8h every night.",
            "She worked four hours a day.", "Il avait attendu une heure.", "Il a dormi huit heures chaque nuit.",
            "He waited until 4h.", "The battery lasts four hours.", "He spent 0h there.", "It took 2h90.",
            "999 weeks later the doors opened.", "720 minutes pass.", "Une minute passe."
        })
            Check.That(!ManuscriptLighting.PageCues(phrase).Any(), $"No newly completed interval in {phrase}");
    }

    private static void CheckPageTime()
    {
        var paragraph = "At 18:25 she lit a candle. Ten minutes later the clock read 18:35. It was 9:15 p.m.";
        var cues = ManuscriptLighting.PageCues(paragraph).ToArray();
        Check.That(cues is [{ ClockMinute: 1105 }, { Lighting.Light: "candle" }, { ElapsedMinutes: 10 },
                { ClockMinute: 1115 }, { ClockMinute: 1275 }] &&
            cues[0].End == "At 18:25".Length &&
            cues[2].End == paragraph.IndexOf(" the clock", StringComparison.Ordinal) &&
            cues[^1].End == paragraph.Length - 1 &&
            ManuscriptLighting.Cues(paragraph).Single().Lighting == new SceneLighting(Light: "candle"),
            "clock observations, durations and lamps are revealed in source order without changing the catalogue");
        Check.That(ManuscriptLighting.PageCues("At noon she left. An hour passed. Half an hour later she returned.").ToArray()
                is [{ ClockMinute: 720, Lighting.Phase: "afternoon" }, { ElapsedMinutes: 60 }, { ElapsedMinutes: 30 }] &&
            ManuscriptLighting.PageCues("It was 12:05 AM. The watch showed 12:15 pm. At midnight they left.").ToArray()
                is [{ ClockMinute: 5 }, { ClockMinute: 735 }, { ClockMinute: 0, Lighting.Phase: "midnight" }],
            "exact noon, midnight and twelve-hour notation retain their intended hour");
        Check.That(ManuscriptLighting.PageCues("Il était 18\u202fh\u202f25. Dix minutes plus tard, elle revint. Une demi-heure passa.").ToArray()
            is [{ ClockMinute: 1105 }, { ElapsedMinutes: 10 }, { ElapsedMinutes: 30 }],
            "French clock and elapsed observations use the same local-minute scale");
        Check.That(ManuscriptLighting.PageCues("At three in the morning she woke. At 1:15 in the afternoon he left. À sept heures du soir elle rentra.").ToArray()
            is [{ ClockMinute: 180, Lighting.Phase: "overnight" }, { ClockMinute: 795, Lighting.Phase: "afternoon" },
                { ClockMinute: 1140 }], "a spoken hour and its period reach the reader together");
        foreach (var phrase in new[] {
            "The meeting was at 18:30.", "Her appointment is at noon.", "She would arrive at 10:00.",
            "At 17:00 tomorrow the doors open.", "At 5:00 p.m. tomorrow the doors open.", "It was 9:15 p.m.?",
            "“It was 9:15 p.m. Ten minutes later I left.”", "She remembered the garden. An hour passed.",
            "If the clock read 9:30, she might miss the ferry.", "It was 25:00. At 18:61 he left. It was 13 pm.",
            "Le rendez-vous est à 18 h 25.", "Il était 18 h 25 hier.", "A few minutes later she turned."
        })
            Check.That(!ManuscriptLighting.PageCues(phrase).Any(), $"No current clock evidence in {phrase}");
        Check.That(ManuscriptLighting.PageCues(string.Concat(Enumerable.Repeat("Ten minutes later. ", 100))).Count() == 32,
            "elapsed observations respect the existing per-block scan bound");
    }

    private static async Task CheckCompilationAsync()
    {
        var source = new ImportedBook("ferry.md", new string('b', 64), 0, [
            new(1, "The crossing", [
                new("p1", 0, 0, "Rin watched the jetty at dawn and switched on the lamp."),
                new("p2", 0, 0, "By evening Rin had crossed the river.")]),
            new(2, "The return", [new("p3", 0, 0, "Rin opened the gate.")])
        ], []);
        var draft = FullBookCompiler.CreateDraft(source, new("Ferry", "Author", "", ["Rin"]));
        var lead = draft.Cast.Single(c => c.Name == "Rin").Id;
        var scratch = Directory.CreateTempSubdirectory("numa-lighting-");
        try
        {
            EditionCompiler.Write(scratch.FullName, "ferry", "1.0", "Ferry", "Author", draft, source, [lead]);
            var edition = new BookCatalog(scratch.FullName).Current("ferry");
            var entries = edition.Metadata.LightingByScene;
            var chapter = edition.Book.Scenarios.Single(s => s.Id == "as-" + FullBookCompiler.BaselineId).Scene;
            var character = edition.Book.Scenarios.Single(s => s.Id == "as-" + lead).Scene;
            Check.That(entries is { Count: 2 } && entries.GetValueOrDefault(chapter) == new SceneLighting("dawn", "warm") &&
                entries.GetValueOrDefault(character) == entries[chapter], "Studio supplies light only for verified scene openings");
            var path = Path.Combine(scratch.FullName, "catalog.json");
            foreach (var (id, cue) in new (string, SceneLighting?)[]
                { ("missing", new("night")), (chapter, new("autumn")), (chapter, new(Light: "text")), (chapter, new()), (chapter, null) })
            {
                await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new
                {
                    lightingByScene = new Dictionary<string, SceneLighting?> { [id] = cue }
                }, JsonSerializerOptions.Web));
                Check.Throws<BookValidationException>(() => _ = new BookCatalog(scratch.FullName), "invalid scene lighting");
            }
            Check.Throws<JsonException>(() => CatalogMetadata.Parse("""{"lightingByScene":{"room":{"hidden":"notes"}}}"""u8),
                "lighting entries cannot carry unrecognised details");
            await File.WriteAllTextAsync(path, "{}");
            var legacy = new BookCatalog(scratch.FullName).Current("ferry");
            Check.That(legacy.Metadata.LightingByScene == null && legacy.Digest == edition.Digest,
                "an earlier catalogue remains playable with the same reading digest");
        }
        finally { scratch.Delete(true); }
    }
}
