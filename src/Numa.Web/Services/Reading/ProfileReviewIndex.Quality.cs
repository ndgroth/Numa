using Numa.Core;

namespace Numa.Web.Services;

internal sealed record EvidenceQuality(string Classification, int DistinctCitations, int OpposingRatings,
    int Chapters, int? Low, int? High)
{
    // An editable tolerance is an editorial convention. No model's
    // confidence is interpreted as a measured error distribution.
    internal (int Low, int High)? Band(int margin)
    {
        if (Low == null || High == null || Classification is "Author decision" or "Unverified") return null;
        int pad = Classification switch
        {
            "Explicit" or "Observed activity" => 0,
            "Strongly inferred" => Math.Clamp(margin, 0, 25) / 2,
            _ => Math.Clamp(margin, 0, 25)
        };
        return (Math.Max(0, Low.Value - pad), Math.Min(100, High.Value + pad));
    }
}

internal sealed partial class ProfileReviewIndex
{
    private readonly HashSet<string> installations = new(StringComparer.Ordinal);
    private readonly Dictionary<ReviewEntry, EvidenceQuality> evidence = new(ReferenceEqualityComparer.Instance);
    internal bool AppliesTo(string actor, string trait) =>
        actor.Length == 0 || !installations.Contains(actor) || !ProfileCharacteristic.Defaults.Any(t => t.Key == trait);
    internal EvidenceQuality? Quality(ReviewEntry entry) => evidence.GetValueOrDefault(entry);

    // Measure agreement only within one directed relationship and route.
    // Repeated excerpts and surrounding quotations count once. The band
    // is the range of observations at this instant, never a confidence interval.
    private void EvaluateEvidence(CancellationToken token)
    {
        foreach (var group in entries.Where(e => e.Point != null)
            .GroupBy(e => (e.Actor, e.Target, e.Trait, e.Point!.SceneId)))
        {
            token.ThrowIfCancellationRequested();
            var records = group.Where(e => !e.Author).ToArray();
            int chapters = records.Select(e => e.Chapter).Distinct().Count();
            bool variable = records.Select(e => (e.Chapter, e.Point!.Minute)).Distinct().Skip(1).Any() &&
                records.Max(e => e.Point!.Value) - records.Min(e => e.Point!.Value) >= 20;
            foreach (var moment in group.GroupBy(e => (e.Chapter, e.Point!.Minute)))
            {
                var observations = moment.Where(e => !e.Author).ToArray();
                var citations = new List<string>();
                foreach (var row in observations.Where(e => e.Located == true).OrderByDescending(e => e.Citation.Length))
                {
                    if (citations.Count == 16) break;
                    if (!citations.Any(s => s.Contains(row.Citation, StringComparison.Ordinal))) citations.Add(row.Citation);
                }
                var byScore = observations.CountBy(o => o.Point!.Value).ToArray();
                int? low = observations.Min(e => e.Point?.Value), high = observations.Max(e => e.Point?.Value);
                foreach (var row in moment)
                {
                    int opposing = byScore.Where(p => Math.Abs(p.Key - row.Point!.Value) >= 20).Sum(p => p.Value);
                    string kind = row switch
                    {
                        { Author: true } => "Author decision",
                        _ when opposing > 0 => "Contradictory",
                        { Source: "Stated", Located: true } => "Explicit",
                        { Located: false } or { Source: "Unclassified" } => "Unverified",
                        { Source: "Operational" } => "Observed activity",
                        _ when variable => "Context-dependent",
                        _ when citations.Count >= 2 && row.Located == true && row.Confidence is not < 70 => "Strongly inferred",
                        _ => "Provisionally inferred"
                    };
                    evidence[row] = new(kind, citations.Count, opposing, chapters, low, high);
                }
            }
        }
    }
}
