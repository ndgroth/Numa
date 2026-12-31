using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ManuscriptSoundRuleChecks
{
    internal static void Run()
    {
        CheckActionEvidence();
        PhysicalSoundChecks.Run();
        var directory = Directory.CreateTempSubdirectory("numa-detection-");
        try
        {
            var file = Path.Combine(directory.FullName, "orchestra.detection.json");
            const string extension = """
                {
                  "version": 1,
                  "rules": [
                    {"pattern": "\\bviola sang\\b",
                     "design": {"description": "bowed viola", "mode": "once", "seconds": 3},
                     "need": {"source": "viola", "style": "bowed", "gain": 0.55}},
                    {"cue": "keys", "pattern": "\\bkeyring jingled\\b"}
                  ]
                }
                """;
            File.WriteAllText(file, extension);
            var rules = SoundDirector.ManuscriptRules.Load(directory.FullName);
            const string passage = "Ari held the score. The viola sang. A keyring jingled. The phone rang.";
            var start = passage.IndexOf("viola", StringComparison.Ordinal);
            var score = SoundDirector.MergeSourceSounds(rules, passage, describeUnmatched: true);
            var viola = score.Single(s => s.Design?.Description == "bowed viola");
            Check.That(viola.Start == start && viola.Length == "viola sang".Length &&
                StorySound.IsPassageCue(viola, StorySound.DescribedFormat) && score.Any(s => s.Cue == "keys") &&
                score.Any(s => s.Design?.Description == "phone ringing"),
                "extensions add native and custom sounds at the source offsets alongside installed rules");

            const string silent = "“The viola sang,” said Ari. She remembered how the viola sang. " +
                "If the viola sang, she would smile. The keyring never jingled.";
            Check.That(SoundDirector.MergeSourceSounds(rules, silent, describeUnmatched: true).Count == 0,
                "extensions respect quotation, memory and conditional evidence filters");
            var book = new BookEdition
            {
                Scenes =
                [
                    new() { Id = "rehearsal", Passage = passage },
                    new() { Id = "reviewed", Passage = passage, PassageSounds = [viola] },
                    new() { Id = "quiet", Passage = passage, Ambience = StorySound.Silence },
                    new() { Id = "recollection", Passage = silent },
                    new() { Id = "alternative", Passage = passage, PassageSounds =
                        [viola with { Design = new("single plucked string", "once") }] }
                ]
            };
            var needs = SoundDirector.ImportNeeds(book, default, rules).Where(n => n.Source == "viola").ToArray();
            Check.That(needs is [{ SceneId: "rehearsal" }, { SceneId: "reviewed" }] &&
                needs[0].Key == $"custom:{start}:{viola.Length}" && needs[1].Key == $"custom:{start}" &&
                needs.All(n => n is { Description: "bowed viola", Seconds: 3, Style: "bowed", Gain: .55,
                    Loop: false, CanGenerate: false }),
                "import preserves reviewed anchors, explicit silence and a fixed, local-only request by default");
            var clip = new SoundClip(new string('f', 64), "Bowed viola", 3, false, "local", true, DateTime.UnixEpoch)
                { Keywords = "source:viola bowed" };
            Check.That(new FoleyLibraryIndex([clip]).Choose(needs[0]) == clip,
                "an approved recording tagged with a new source can fulfill the detected request");

            foreach (var invalid in new[] { extension.Replace("bowed viola", "../private"),
                         extension.Replace("viola sang", "(?=viola)"), extension.Replace("0.55", "5") })
            {
                File.WriteAllText(file, invalid);
                Check.Throws<InvalidDataException>(() => SoundDirector.ManuscriptRules.Load(directory.FullName),
                    "invalid sound designs, unsafe regular expressions and invalid gains fail during loading");
            }
        }
        finally { directory.Delete(recursive: true); }
        Console.WriteLine("Passed manuscript rule extension, evidence and catalogue matching checks.");
    }

    private static void CheckActionEvidence()
    {
        const string pending = "Ari wanted Jo to open the door. She asked the porter to knock on the door. " +
            "He hadn’t yet turned the page. He hasn't opened the window. He will not open the door. " +
            "If he hesitated, then opened the door, the alarm would go off. " +
            "She would have crossed the hall, then opened the door. " +
            "She read on her tablet, then turned three pages. " +
            "He might take the key, then open the door.";
        Check.That(SoundDirector.MergeSourceSounds(pending, describeUnmatched: true).Count == 0 &&
            SoundDirector.PriorContext([pending]) is null,
            "requests, negations and conditional sequences make no sounds and leave doors and windows untouched");

        const string action = "Ari waited until it was clear Jo would not answer, then opened the door.";
        const string evidence = "opened the door";
        var start = action.IndexOf(evidence, StringComparison.Ordinal);
        var sounds = SoundDirector.MergeSourceSounds(action, describeUnmatched: true);
        Check.That(sounds is [{ Cue: "door" } opening] && opening.Start == start &&
            SoundDirector.PriorContext([action])?.Openings.DoorOpen == true,
            "a completed action after a refusal has its own sound and changes the acoustic setting");
        var book = new BookEdition { Scenes = [new() { Id = "entry", Passage = pending + " " + action }] };
        Check.That(SoundDirector.ImportNeeds(book, default) is [{ Source: "door" } need] &&
            need.Key == $"door:{pending.Length + 1 + start}:{evidence.Length}",
            "Foley preparation uses only the completed action and keeps its passage offset");
    }
}
