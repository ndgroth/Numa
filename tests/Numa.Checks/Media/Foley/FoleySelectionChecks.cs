using System.Globalization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FoleySelectionChecks
{
    internal static void Run(PublishedBook book)
    {
        var needs = SoundDirector.ImportNeeds(book.Book, default);
        var byScene = needs.ToLookup(n => n.SceneId);
        var chapters = book.Book.Scenes.Where(s => s.Id.StartsWith("role.source-narrator.", StringComparison.Ordinal) && !s.Ending)
            .ToDictionary(s => s.Chapter);
        var silent = book.Book.Scenes.Where(s => !s.Ending && s.Ambience == StorySound.Silence &&
            s.PassageSounds is not { Count: > 0 }).ToArray();
        Check.That(silent.Length > 0 && silent.All(s => !byScene.Contains(s.Id)),
            "explicitly silent viewpoint scenes with no authored cues stay silent at import");
        var lightning = chapters.Values.Single(s => s.Passage.Contains("lightning", StringComparison.OrdinalIgnoreCase));
        var authored = (lightning.PassageSounds ?? []).Where(c => c.Cue is "thunder" or "thunderroll")
            .Select(c => $"{c.Cue}:{c.Start}").ToHashSet();
        Check.That(authored.Count > 0 && byScene[lightning.Id].All(n => n.Source != "lightning" &&
            (n.Source != "thunder" || authored.Contains(n.Key))),
            "a visible flash adds no sound beyond the authored thunder");
        foreach (var (number, phrase) in new[] { (75, "without laughing"), (79, "never laughed") })
        {
            var scene = chapters[number];
            var at = scene.Passage.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
            Check.That(at >= 0 && !byScene[scene.Id].Any(n => n.Source is "laugh" or "giggle" &&
                Math.Abs(int.Parse(n.Key.Split(':')[1], CultureInfo.InvariantCulture) - at) < 30),
                "negated laughter cannot trigger a performance");
        }

        var latex = needs.Where(n => n.Source == "latex").ToArray();
        Check.That(latex.Length > 0 && latex.All(n => n.Material == "latex" && !n.Loop && n.Voice == null) &&
            new[] { "rub", "stretch", "crease", "squeak" }.All(style => latex.Any(n => n.Style == style)),
            "the manuscript distinguishes several physical garment movements");
        var cue = chapters[56].PassageSounds!.Single(c => c.Design?.Description == "latex squeak");
        var squeak = latex.Single(n => n.SceneId == chapters[56].Id && n.Key == $"{cue.Cue}:{cue.Start}");
        Check.That(squeak.Style == "squeak" && latex.Count(n => n.SceneId == squeak.SceneId &&
            int.Parse(n.Key.Split(':')[1], CultureInfo.InvariantCulture) == cue.Start) == 1,
            "an authored squeak wins over the inferred rub at the same movement");
        CheckLatex(squeak);
        CheckGestures();
        void CheckGestures()
        {
            Check.That(byScene[chapters[84].Id].Where(n=>n.Source=="whip").Sum(n=>n.Contacts)==2 &&
                byScene[chapters[48].Id].Count(n=>n.Source=="whip")==3 &&
                byScene[chapters[72].Id].Any(n=>n.Source=="crop"),
                "counted and separately narrated strikes are heard once each");
            Check.That(byScene[chapters[45].Id].Count(n=>n.Source=="slap")==1 &&
                byScene[chapters[59].Id].All(n=>n.Source!="slap") &&
                byScene[chapters[102].Id].Count(n=>n.Source=="finger")==2,
                "distinguish present gestures from dialogue and a reference to a prior impact");
            Check.That(byScene[chapters[92].Id].Any(n=>n.Source=="silk") &&
                byScene[chapters[78].Id].Any(n=>n.Source=="leather") &&
                byScene[chapters[93].Id].Any(n=>n.Source=="latex") &&
                byScene[chapters[66].Id].All(n=>n.Source!="latex"),
                "separate silk and glove movement, latex removal and static clothing descriptions");
            var cross=Clip(40,"Glossy vinyl boot shafts touching.","pvc boots crossing");
            var release=Clip(41,"Glossy vinyl boots separating.","pvc boots uncrossing");
            var index=new FoleyLibraryIndex([cross,release,Clip(42,"Leather boot creak.","leather creak")]);
            var boot=squeak with { Source="pvc",Style="crossing",Material="pvc",Description="Glossy PVC boots" };
            Check.That(index.Choose(boot)==cross && index.Choose(boot with { Style="uncrossing" })==release &&
                index.Choose(squeak)==null,"PVC movement and release cannot substitute for latex");
        }
        var solo = needs.First(n => n is { Source:"laugh", Voice:"female", Style:"amused" });
        Check.That(byScene[chapters[1].Id].All(n=>n.Key!="custom:2325:16") &&
            needs.Any(n=>n is {Source:"laugh",Performer:not null}) &&
            needs.All(n=>n.Performer==null || !n.Description.Contains(n.Performer,StringComparison.Ordinal)),
            "a photograph stays silent and private speaker assignments stay out of provider prompts");
        var group = byScene[chapters[87].Id].Single(n => n.Key.StartsWith("laughter:", StringComparison.Ordinal));
        Check.That(group is { Source:"laugh", Voice:"group" } &&
            byScene[chapters[46].Id].Any(n => n is { Source:"laugh", Voice:"group" }) &&
            byScene[chapters[76].Id].Any(n => n is { Source:"laugh", Voice:"group" }),
            "both, a plural pronoun and a named companion each identify a group reaction");
        CheckVoices(solo, group);
        var rain = needs.First(n => n is { Source:"rain", Style:"light", Material:"glass", Loop:true });
        var glass = Clip(30, "Gentle light rain on window glass. No thunder, no people.", loop:true, seconds:12);
        var weather = new FoleyLibraryIndex([glass]);
        var longRain = glass with { Seconds = StoryRecording.MaximumCatalogueSeconds };
        var longWeather = new FoleyLibraryIndex([longRain]);
        Check.That(longWeather.Choose(rain) == longRain &&
            longWeather.Choose(rain with { Seconds = 620 }) == longRain &&
            longWeather.Choose(rain with { Loop = false }) is null &&
            new FoleyLibraryIndex([longRain with { Seconds = 901 }]).Choose(rain) is null,
            "long rain beds are reusable at full length and stay out of transient cues");
        Check.That(weather.Choose(rain) == glass && weather.Choose(rain with { Material = "roof" }) == null &&
            weather.Choose(rain with { Style = "heavy" }) == null && weather.Choose(rain with { Loop = false }) == null &&
            weather.Choose(rain with { Source = "thunder", Style = null, Material = null }) == null,
            "a rain loop needs the right intensity and surface, and exclusions do not supply more sounds");
        Console.WriteLine($"Passed {book.Book.Title} Foley selection, quiet passages and garment variations.");
    }

    private static void CheckLatex(FoleyNeed squeak)
    {
        // The extracted passage supplies the timing. Exercise additional library
        // styles separately without attaching invented movements to the edition.
        string[] styles = ["rub", "squeak", "stretch", "snap", "walk", "crease"];
        var samples = styles.Select((style,i) => Clip(i + 1, $"Latex clothing {style}.", $"latex {style}")).ToArray();
        var library = new FoleyLibraryIndex(samples);
        for (var i = 0; i < styles.Length; i++)
            Check.That(library.Choose(squeak with { Style = styles[i] }) == samples[i],
                $"latex {styles[i]} selects its own performance");
        var variations = new[] { samples[1], Clip(10, "A dry latex squeak.", "latex squeak"),
            Clip(11, "Small latex squeak.", "latex squeak") };
        var mix = new FoleyLibraryIndex([.. variations, Clip(12, "Latex squeak.") with { Approved = false },
            Clip(13, "Fabric movement, no latex squeak."), Clip(14, "Latex squeak while walking.", "latex walk"),
            Clip(15, "A dry latex balloon squeak.", "latex squeak")]);
        var selected = Enumerable.Range(0, 3).Select(i => mix.Choose(squeak, i)?.Id).ToArray();
        Check.That(selected.Distinct().Count() == 3 && variations.All(v => selected.Contains(v.Id)) &&
            mix.Choose(squeak, 3)?.Id == selected[0],
            "equivalent approved latex takes rotate deterministically without using a walk, negation or candidate");
    }

    private static void CheckVoices(FoleyNeed solo, FoleyNeed group)
    {
        var woman = Clip(20, "Amused solo female laughter.");
        var together = Clip(21, "Amused group laughter from several women.");
        var male = Clip(22, "Amused solo male laughter.");
        var voices = new FoleyLibraryIndex([woman, male, together]);
        var bound = woman with { Model=SoundClip.CastModel+"test" };
        Check.That(new FoleyLibraryIndex([bound]).Choose(solo)==null,
            "a reaction bound to another cast member cannot become a generic recording");
        Check.That(voices.Choose(solo) == woman && voices.Choose(group) == together &&
            voices.Choose(solo with { Voice = "male" }) == male &&
            new FoleyLibraryIndex([together, male]).Choose(solo) == null &&
            new FoleyLibraryIndex([woman, male]).Choose(group) == null &&
            voices.Choose(solo with { Source = "giggle" }) == null &&
            voices.Choose(solo with { Style = "mocking" }) == null &&
            voices.Choose(solo with { Style = "haughty" }) == null,
            "vocal selection keeps the performer, number, reaction and mood separate");
        var breath = Clip(23, "One adult woman, laboured breathing from physical effort.");
        var exertion = Clip(24, "One adult woman, nonsexual groan of exertion.");
        var reactions = new FoleyLibraryIndex([breath, exertion]);
        var need = solo with { Source = "breathing", Style = "laboured" };
        Check.That(reactions.Choose(need) == breath &&
            reactions.Choose(need with { Style = "exhausted" }) == null &&
            reactions.Choose(need with { Source = "gasp", Style = "short" }) == null &&
            reactions.Choose(need with { Source = "moan", Style = "exertion" }) == exertion &&
            reactions.Choose(need with { Source = "crying", Style = "soft" }) == null,
            "different kinds of nonverbal vocal effort require distinct recordings");
    }

    private static SoundClip Clip(int id, string prompt, string labels = "", int seconds = 2, bool loop = false) =>
        new(id.ToString("x64", CultureInfo.InvariantCulture), prompt, seconds, loop, "fixture", true, DateTime.UnixEpoch)
            { Keywords = labels };
}
