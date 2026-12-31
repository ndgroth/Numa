using System.Text;
using Numa.Core;

namespace Numa.Web.Components.Pages;

public partial class CharacteristicCurve
{
    internal static ProfilePoint[] Anchors(IReadOnlyList<ProfilePoint> track, long start, long end,
        IReadOnlyList<ProfilePoint>? manuscript = null)
    {
        const int limit = 128;
        // A temporary author edit can add a synthetic return to the standing
        // value. Neither this boundary nor the edit is manuscript evidence.
        var evidence = manuscript == null || ReferenceEquals(manuscript, track) ? null : manuscript.ToHashSet();
        var visible = track.Where(p => Time(p) >= start && Time(p) <= end &&
            (evidence == null || evidence.Contains(p))).ToArray();
        if (visible.Length <= limit) return visible;
        // Keep both ends visible even on long books. Zooming uses the full
        // underlying track again, as does the paginated evidence list.
        return Enumerable.Range(0, limit).Select(i => visible[(int)((long)i * (visible.Length - 1) / (limit - 1))]).ToArray();
    }

    internal static IEnumerable<(ProfilePoint From, ProfilePoint To)> TrendIntervals(IReadOnlyList<ProfilePoint> baseline)
    {
        if (baseline.Count < 2) yield break;
        var first = baseline[0];
        if (first.TargetId != null || ProfileCharacteristic.IsMomentary(first.Trait) ||
            ProfileCharacteristic.Find(first.Trait) is not { Layer: ProfileLayer.Personality or ProfileLayer.Physical })
            yield break;

        for (int i = 1; i < baseline.Count; i++)
        {
            var a = baseline[i - 1];
            var b = baseline[i];
            if (a.ThroughChapter != a.Chapter || a.ActorId != b.ActorId || a.TargetId != b.TargetId ||
                a.Trait != b.Trait || !Observed(a) || !Observed(b) || (b.Step && b.ThroughChapter != b.Chapter))
                continue;
            if (((long)a.Chapter + 1) * Span < Time(b)) yield return (a, b);
        }

        static bool Observed(ProfilePoint p) => p.IsObservation && p.SceneId == null && !p.SceneOnly &&
            p.EditRevision == null && p.Duration == ProfileDuration.UntilNextPoint;
    }

    // Only the manuscript can supply this visual guide. Never pass it to the
    // evaluator, edit form, comparison charts or reading state as a score.
    internal static string Trend(IReadOnlyList<ProfilePoint> baseline, long start, long end)
    {
        if (end <= start) return "";
        var path = new StringBuilder();
        foreach (var (a, b) in TrendIntervals(baseline))
        {
            // Each snapshot already has a solid segment to the end of its
            // chapter. Join only the missing interval with a zero-slope
            // Hermite segment (cubic Bezier form), flat at each endpoint.
            long left = ((long)a.Chapter + 1) * Span, right = Time(b);
            if (left < start || right > end || right <= left) continue;
            double x = 100d * (left - start) / (end - start);
            double width = 100d * (right - left) / (end - start);
            var y1 = 100 - a.Value;
            var y2 = 100 - b.Value;
            path.Append('M').Append(Number(x)).Append(' ').Append(y1)
                .Append('C').Append(Number(x + width / 3)).Append(' ').Append(y1)
                .Append(' ').Append(Number(x + width * 2 / 3)).Append(' ').Append(y2)
                .Append(' ').Append(Number(x + width)).Append(' ').Append(y2);
        }
        return path.ToString();
    }
}
