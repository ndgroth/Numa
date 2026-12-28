using System.Collections.ObjectModel;

namespace Numa.Core;

public static partial class ProfileTimeline
{
    // An estimate is subordinate to every explicit track, including a zero.
    // Read the underlying curves at the requested instant. A later receipt
    // must not change the slope before it or survive a change of identity.
    private sealed class RelationshipTrack(ProfilePoint[] visible, IReadOnlyList<ProfilePoint> direct,
        RelationshipInputs inputs) : ReadOnlyCollection<ProfilePoint>(visible)
    {
        internal double? At(int chapter, int minute) =>
            EvaluateCurve(direct, chapter, minute) ?? inputs.Estimate(chapter, minute)?.Value;

        internal ProfilePoint? Source(int chapter, int minute) =>
            EvaluateCurve(direct, chapter, minute) != null ? SourcePoint(direct, chapter, minute) :
            inputs.Estimate(chapter, minute);
    }

    private static IReadOnlyList<string> InputsFor(string trait) => trait switch
    {
        "emotionalDependence" => ["dependence", "affection", "loyalty"],
        "powerImbalance" => ["authority", "submissiveness"],
        "perceivedAuthority" => ["respect", "trust"],
        "leverage" => ["authority"],
        "vulnerability" => ["dependence", "trust"],
        "emotionalInvestment" => ["loyalty", "affection", "protectiveness"],
        "intimidation" => ["submissiveness"],
        "idealization" => ["trust", "affection"],
        "emotionalSafety" => ["trust", "respect"],
        _ => []
    };

    private sealed class RelationshipInputs
    {
        private readonly Track key;
        private readonly ProfileIdentityIndex owners;
        private readonly long now;
        private readonly Dictionary<string, IReadOnlyList<ProfilePoint>> traits = [];
        private readonly EncounterSample[] contacts;
        private readonly Dictionary<int, ProfileExpectation> predictions;
        private readonly TraitObservation[] heard, stated;
        private readonly bool enabled;

        internal RelationshipInputs(BookEdition book, Reading state, Scene here, Evolution history, Track key)
        {
            this.key = key;
            owners = book.ProfileIdentities;
            enabled = UsesBaseline(state, key.Actor, key.Target);
            now = Position(here.Chapter, history.Elapsed);
            foreach (var name in InputsFor(key.Trait))
                traits[name] = ResolveDirect(book, here, history, key with { Trait = name });
            history.Encounters.TryGetValue((key.Actor, key.Target!), out var pair);
            contacts = pair?.Contacts.TakeLast(256).ToArray() ?? [];
            predictions = pair?.Predictions.TakeLast(256).ToDictionary(p => p.Revision) ?? [];
            heard = pair?.Displays.Count > 0 && key.Trait is "perceivedAuthority" or "leverage" or "idealization"
                ? ObservationHistory(book, state, key.Actor, key.Target!).ToArray() : [];
            stated = [];
            if (key.Trait == "dependencyAwareness" && history.Encounters.TryGetValue((key.Target!, key.Actor), out var reverse) &&
                reverse.Displays.Count > 0)
            {
                var delivered = history.BehaviorLines.Where(l => l.Actor == key.Actor && l.Target == key.Target)
                    .Select(l => (l.Revision, l.Words)).ToHashSet();
                stated = ObservationHistory(book, state, key.Target!, key.Actor)
                    .Where(e => e.Trait is "dependence" or "emotionalDependence" && e.Source == "dialogue" &&
                        e.Confidence >= 60 && delivered.Contains((e.Revision, e.Evidence))).ToArray();
            }
        }

        internal IReadOnlyList<ProfilePoint> Combine(IReadOnlyList<ProfilePoint> direct)
        {
            if (!enabled) return direct;
            var points = direct.ToDictionary(Position);
            var anchors = traits.Values.SelectMany(t => t).Select(Position).Concat(contacts.Select(c => c.Time))
                .Concat(heard.Concat(stated).Select(c => Position(c.Chapter, c.Minute))).Append(now)
                .Distinct().OrderDescending().Take(512);
            foreach (var pos in anchors)
            {
                int chapter = (int)(pos / MinutesPerChapter), minute = (int)(pos % MinutesPerChapter);
                if (pos > now || EvaluateCurve(direct, chapter, minute) != null ||
                    Estimate(chapter, minute) is not { } point) continue;
                points[pos] = point;
            }
            return points.Count == direct.Count ? direct :
                new RelationshipTrack(points.Values.OrderBy(Position).ToArray(), direct, this);
        }

        internal ProfilePoint? Estimate(int chapter, int minute)
        {
            long time = Position(chapter, minute);
            if (!enabled || time > now || owners.At(key.Actor, key.Target, chapter) != key.Owners) return null;
            int? Score(string name) => Evaluate(traits[name], chapter, minute);
            int? Perceived(string name) => heard.FirstOrDefault(e => e.Trait == name &&
                Position(e.Chapter, e.Minute) <= time && e.Confidence >= 35)?.Perceived;
            ProfilePoint Derived(double value, string reason) => new(key.Actor, key.Target, key.Trait, chapter, minute,
                (int)Math.Clamp(Math.Round(value), 0, 100), true, "Relationship estimate · " + reason, ThroughChapter: chapter);
            switch (key.Trait)
            {
                case "emotionalDependence" when Score("dependence") is int need &&
                    (Score("affection") ?? Score("loyalty")) is int bond:
                    return Derived(Math.Sqrt(need * bond), "Reliance accompanied by attachment.");
                case "powerImbalance" when Score("authority") is int authority && Score("submissiveness") is int yielding:
                    return Derived(50d + (authority - yielding) * .5, "Relative authority and deference. 50% is balanced.");
                case "perceivedAuthority" when Perceived("authority") is int asserted &&
                    (Score("respect") ?? Score("trust")) is int credit:
                    return Derived((asserted + credit) / 2d, "Observed authority weighed against respect or trust.");
                case "leverage" when Score("authority") is int influence && Perceived("dependence") is int reliance:
                    return Derived(Math.Min(influence, reliance), "Authority supported by reliance the other person showed.");
                case "vulnerability" when Score("dependence") is int dependent && Score("trust") is int trust:
                    return Derived(dependent * (1 - trust / 100d), "Reliance in the absence of corresponding trust.");
                case "emotionalInvestment":
                    var bonds = traits.Keys.Select(Score).OfType<int>().ToArray();
                    return bonds.Length >= 2 ? Derived(bonds.Average(), "Combined evidence of attachment, loyalty or protection.") : null;
                case "idealization" when (Score("affection") ?? Score("trust")) is int attachment:
                    var discounts = heard.Where(e => e.Trait is "contempt" or "dismissiveness" or "coerciveness" &&
                        e.Expressed > 50 && Position(e.Chapter, e.Minute) <= time)
                        .DistinctBy(e => e.Revision).Take(8).Select(e => Math.Max(0, e.Expressed - e.Perceived)).ToArray();
                    return discounts.Length >= 2 ? Derived(Math.Min(attachment, discounts.Average() * 4),
                        "Repeated discounting of outward hostility.") : null;
                case "dependencyAwareness":
                    return stated.FirstOrDefault(e => Position(e.Chapter, e.Minute) <= time) is { } admission
                        ? Derived(admission.Expressed, "The character expressed reliance directly.") : null;
            }

            var recent = contacts.Where(c => c.Time <= time).ToArray();
            if (recent.Length == 0) return null;
            int through = recent[^1].Revision;
            switch (key.Trait)
            {
                case "familiarity":
                    int visits = recent.Select(c => c.Chapter).Distinct().Count();
                    return Derived(100 * (1 - Math.Exp(-(recent.Length + visits) / 12d)),
                        $"{recent.Length} observed contacts across {visits} chapters.");
                case "predictability":
                    var checks = recent.Select(c => predictions.GetValueOrDefault(c.Revision))
                        .OfType<ProfileExpectation>().TakeLast(16).ToArray();
                    if (checks.Length < 2) return null;
                    return Derived(100d * checks.Count(c => c.Actual == c.Expected) / checks.Length,
                        $"Agreement with {checks.Length} earlier predictions.");
                case "intimidation" when Score("submissiveness") is int deference:
                    var incidents = recent.Where(c => c.Outcome == "Pressure" &&
                        (c.ResolvedAt == null || c.ResolvedAt > through)).TakeLast(4).ToArray();
                    if (incidents.Length < 2) return null;
                    return Derived(Math.Min(deference, incidents.Average(c => c.Strength)),
                        "Repeated unresolved pressure accompanied by deference.");
                case "emotionalSafety" when Score("trust") is int confidence && Score("respect") is int respect:
                    var events = recent.Where(c => c.Outcome is "Pressure" or "Breach" or "Support" or "Repair" &&
                        (c.ResolvedAt == null || c.ResolvedAt > through)).TakeLast(8).ToArray();
                    if (events.Length == 0) return null;
                    double balance = events.Average(c => c.Outcome is "Support" or "Repair" ? c.Strength : -c.Strength);
                    return Derived((confidence + respect) * .5 + balance / 4,
                        "Trust and respect adjusted for experienced pressure, support and repair.");
            }
            return null;
        }
    }
}
