using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CharacteristicCurveChecks
{
    internal static void Run()
    {
        const int span = ProfileTimeline.MinutesPerChapter;
        var a = new ProfilePoint("ada", null, "patience", 1, 0, 25, Step: true, ThroughChapter: 1) { IsObservation = true };
        var b = a with { Chapter = 5, ThroughChapter = 5, Value = 75 };
        ProfilePoint[] series = [a, b];
        string Trend(params ProfilePoint[] points) => CharacteristicCurve.Trend(points, span, 7 * span);
        var path = Trend(series);
        Check.That(path == "M16.667 75C33.333 75 50 25 66.667 25" &&
            ProfileTimeline.Evaluate(series, 3, 0) == null &&
            CharacteristicCurve.Plot(series, span, 7 * span).Count(c => c == 'M') == 2,
            "only the visual guide spans the missing chapters, without extrapolating or assigning a score");
        Check.That(Trend(a) == "" && Trend(a, b with { IsObservation = false }) == "" &&
            Trend(a, b with { SceneId = "other" }) == "" && Trend(a, b with { SceneOnly = true }) == "" &&
            Trend(a, b with { Duration = ProfileDuration.ChapterOnly }) == "" &&
            Trend(a, b with { ActorId = "bea" }) == "" && Trend(a, b with { EditRevision = 1 }) == "" &&
            Trend(a, new("ada", null, "patience", 3, 0, 45, Step: true), b) == "",
            "an isolated point, event, correction, role change or alternate route cannot create a trend");
        foreach (var key in new[] { "attention", "energy", "fear", "pain", "unclassified" })
            Check.That(Trend(a with { Trait = key }, b with { Trait = key }) == "", $"no inferred span for {key}");
        var sudden = CharacteristicCurve.Plot([a with { ThroughChapter = null }, b with { IsObservation = false }],
            span, 7 * span);
        Check.That(sudden.Contains('H'), "explicit jumps retain their vertical edge");

        static ProfileTrack Track(ProfilePoint[] observations) =>
            new(observations[0].Trait, "Trait", "Other", observations, observations, [], []);
        var single = Track([a]);
        var transient = Track([a with { Trait = "attention" }, b with { Trait = "attention" }]);
        var changing = Track(series);
        Check.That(CharacterTimeline.MostInformative([transient, single, changing], 3, 0, false) == changing &&
            CharacterTimeline.MostInformative([transient, single], 5, 0, false) == transient,
            "prefer a changing line, then a current score when there is no line");
        ProfilePoint[] standing = [a with { ThroughChapter = null }, b];
        var adjusted = ProfileTimeline.AuthorBaseline(standing,
            [new("ada", null, "patience", 3, 0, 60, Duration: ProfileDuration.ChapterOnly)]);
        Check.That(adjusted.Count > standing.Length &&
            CharacteristicCurve.Anchors(adjusted, span, 7 * span, standing).SequenceEqual(standing),
            "author adjustments and their synthetic return points do not appear as manuscript evidence");
        var many = Enumerable.Range(1, 300).Select(n => a with { Chapter = n, ThroughChapter = n }).ToArray();
        var markers = CharacteristicCurve.Anchors(many, span, 300 * span);
        Check.That(markers.Length == 128 && markers[0] == many[0] && markers[^1] == many[^1] &&
            CharacteristicCurve.Anchors(many, 16 * span, 17 * span - 1).Single() == many[15],
            "dense histories keep visible endpoints and restore observations when zooming");
        Console.WriteLine("Passed character chart trend, gap, sudden change, evidence and selection checks.");
    }
}
