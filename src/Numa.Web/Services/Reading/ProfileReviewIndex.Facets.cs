using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

internal sealed record ReviewFacet(string Name, string? Related, int Count, int Low, int High, ReviewEntry[] Examples);
internal sealed record ReviewTraitStudy(ProfileCharacteristic Trait, string? Target, int DirectCount, ReviewFacet[] Aspects);

internal sealed partial class ProfileReviewIndex
{
    // Related measurements provide questions to ask about a broader trait.
    // They keep their own labels and values. None are averaged into a new score.
    private static (string Name, string Key)[] Related(string parent) => parent switch
    {
        "intelligence" => [("Analytical reasoning", "deduction"), ("Practical problem solving", "resourcefulness"),
            ("Noticing detail", "attention"), ("Creative thought", "imagination"), ("Questioning assumptions", "skepticism")],
        "wisdom" => [("Weighing evidence", "skepticism"), ("Considering danger", "recklessness"), ("Restraint", "selfControl")],
        "courage" => [("Perceived threat", "fear"), ("Persistence", "determination"), ("Risk taking", "recklessness")],
        "determination" => [("Responding to setbacks", "resilience"), ("Waiting", "patience")],
        "selfControl" => [("Provocation", "anger"), ("Tolerance of delay", "patience"), ("Impulse", "quickTemper")],
        "anger" => [("Readiness to react", "quickTemper"), ("Restraint", "selfControl")],
        "confidence" => [("Facing risk", "courage"), ("Self-image", "pride")],
        "greed" => [("Pursuit of status", "ambition"), ("Risk taking", "recklessness"), ("Restraint", "selfControl")],
        "recklessness" => [("Perception of danger", "fear"), ("Judgment", "wisdom"), ("Restraint", "selfControl")],
        "beauty" => [("Confidence", "confidence"), ("Presentation", "charisma")],
        "ambition" => [("Pursuit of goals", "determination"), ("Recognition", "vanity")],
        "strength" => [("Sustained effort", "endurance"), ("Movement", "mobility")],
        "trust" => [("Reliance", "dependence"), ("Doubt", "suspicion"), ("Commitment", "loyalty")],
        "kindness" => [("Concern", "compassion"), ("Protection", "protectiveness"), ("Repair", "forgiveness")],
        "affection" => [("Esteem", "respect"), ("Commitment", "loyalty"), ("Reliance", "dependence")],
        "respect" => [("Confidence in the other person", "trust"), ("Brushing aside concerns", "dismissiveness")],
        "authority" => [("Leverage", "leverage"), ("Pressure", "coerciveness"), ("Indirect influence", "manipulation")],
        "domination" => [("Practical power", "authority"), ("Pressure", "coerciveness"), ("Ignoring wishes", "disregard"),
            ("Indirect control", "manipulation"), ("Response to resistance", "dismissiveness")],
        "cruelty" => [("Indifference to distress", "lackOfCompassion"), ("Pressure", "coerciveness"), ("Degradation", "humiliation")],
        "contempt" => [("Outward superiority", "haughtiness"), ("Response to concerns", "dismissiveness"), ("Degradation", "humiliation")],
        "loyalty" => [("Reliance on another", "trust"), ("Protective conduct", "protectiveness")],
        "suspicion" => [("Distrust and reliance", "trust"), ("Earlier grievances", "resentment")],
        _ => []
    };

    private ReviewTraitStudy[] Facets(Observation[] observations, string? selected)
    {
        var groups = new List<ReviewTraitStudy>();
        foreach (var scope in observations.GroupBy(r => (r.Route, r.Row.Target)))
        {
            var byKey = scope.ToLookup(r => r.Key);
            IEnumerable<string> keys = selected == null ? byKey.Select(g => g.Key) : [selected];
            foreach (var key in keys)
            {
                if (!traits.TryGetValue(key, out var trait) || trait.Directed != (scope.Key.Target != null)) continue;
                var direct = byKey[key].ToArray();
                var aspects = new List<ReviewFacet>();
                void Add(string name, string? related, IEnumerable<Observation> rows)
                {
                    var items = rows.DistinctBy(e => (e.Chapter, e.Minute, e.Row.Citation)).ToArray();
                    if (items.Length == 0) return;
                    ReviewEntry[] examples = items.Length == 1 ? [items[0].Row] : [items[0].Row, items[^1].Row];
                    aspects.Add(new(name, related, items.Length, items.Min(x => x.Value), items.Max(x => x.Value), examples));
                }
                // A citation may support more than one view, e.g. something
                // said aloud while the speaker is in company. Counts overlap.
                Add("Attributed speech", null, direct.Where(r => r.Speech));
                Add("Thoughts or wishes mentioned", null, direct.Where(r => r.Inner));
                Add("In company", null, direct.Where(r => r.Audience == "In company"));
                Add("In private", null, direct.Where(r => r.Audience == "In private"));
                foreach (var topical in direct.GroupBy(r => r.Topic))
                    Add(topical.Key, null, topical);
                foreach (var (name, source) in Related(key))
                    Add(name, source, byKey[source]);
                // Compute comparisons only for the trait under inspection.
                // Imported traits need no predetermined list of companions.
                if (selected != null && direct.Length >= 3)
                    foreach (var (name, source, samples) in ParallelChanges(direct, byKey))
                        Add(name, source, samples);
                if (aspects.Count > 0) groups.Add(new(trait, scope.Key.Target, direct.Length, aspects.ToArray()));
            }
        }
        return groups.OrderByDescending(g => g.DirectCount).ThenBy(g => g.Trait.Label, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Target, StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<(string Name, string Source, Observation[] Samples)> ParallelChanges(
        Observation[] direct, ILookup<string, Observation> byKey)
    {
        // Match like sources on an exact chapter and minute. Do not count
        // repeated extracts, interpolation or overlapping ranges as changes.
        static IEnumerable<Observation> Unambiguous(IEnumerable<Observation> entries) =>
            entries.GroupBy(r => (r.Chapter, r.Minute, r.Text))
                .Where(g => g.All(o => o.Value == g.First().Value)).Select(g => g.First());
        var reference = Unambiguous(direct).ToDictionary(o => (o.Chapter, o.Minute, o.Text), o => o.Value);
        var results = new List<(string Name, string Source, Observation[] Samples)>();
        foreach (var group in byKey)
        {
            if (group.Key == direct[0].Key) continue;
            foreach (var layer in Unambiguous(group).GroupBy(o => o.Text))
            {
                var joint = layer.Where(o => reference.ContainsKey((o.Chapter, o.Minute, o.Text)))
                    .OrderBy(o => o.Chapter).ThenBy(o => o.Minute).ToArray();
                if (joint.Length < 3) continue;
                int Value(Observation o) => reference[(o.Chapter, o.Minute, o.Text)];
                int? direction = null;
                int movements = 0;
                foreach (var (before, after) in joint.Zip(joint.Skip(1)))
                {
                    int dx = Value(after) - Value(before), dy = after.Value - before.Value;
                    if (Math.Abs(dx) < 10 || Math.Abs(dy) < 10) continue;
                    int sign = Math.Sign(dx * dy);
                    if (direction != null && sign != direction) { movements = 0; break; }
                    direction = sign;
                    movements++;
                }
                if (movements >= 2)
                    results.Add((direction == 1 ? "Moved together" : "Moved in opposite directions", group.Key, joint));
            }
        }
        return results.OrderByDescending(r => r.Samples.Length).ThenBy(r => r.Source, StringComparer.Ordinal).Take(3);
    }

    // These describe the subject of cited language. They do not infer who
    // consented, how someone looks, or why one person acted toward another.
    private static string Topic(string text)
    {
        var match = Dimension().Match(text);
        if (!match.Success) return "Other cited passages";
        if (match.Groups["calculation"].Success) return "Numbers and calculation";
        if (match.Groups["documents"].Success) return "Writing and records";
        if (match.Groups["resources"].Success) return "Money and resources";
        if (match.Groups["risk"].Success) return "Threats and risk";
        if (match.Groups["reasoning"].Success) return "Evidence and reasoning";
        if (match.Groups["control"].Success) return "Instructions and permission";
        if (match.Groups["time"].Success) return "Time and obligations";
        if (match.Groups["physical"].Success) return "Movement and physical effort";
        if (match.Groups["expression"].Success) return "Expression and gesture";
        return "Decisions and alternatives";
    }

    [GeneratedRegex(@"\b(?:(?<calculation>calculat(?:ed|ion|ing)|counted|sum|total|equation|arithmetic|multiplied|divided|calcul|somme)|" +
        @"(?<documents>journal|letter|receipt|record(?:s|ed)?|ledger|report|wrote|signed|notebook|dossier|lettre)|" +
        @"(?<resources>money|gold|fee|salary|wages|paid|payment|loan|debt|price|cost|argent|salaire)|" +
        @"(?<risk>risk|danger|threat(?:s|ened)?|unsafe|frightened|afraid|peur|menace)|" +
        @"(?<reasoning>proof|evidence|clue|deduced|realised|realized|noticed|compared|conclusion|preuve)|" +
        @"(?<control>order(?:s|ed)?|must|obey|refused|permission|allowed|forbade|interdit|ordre)|" +
        @"(?<time>hours?|minutes?|schedule|appointment|deadline|wait(?:ed|ing)?|heures?|attendait)|" +
        @"(?<physical>walked|standing|lifted|carried|carrying|steps|stairs|grip|breath|marchait)|" +
        @"(?<expression>smile[ds]?|nod(?:ded)?|gestured|frowned|shrugged|looked away|sourit)|" +
        @"chose|choice|decided|instead|alternative|preferred|choisi|choix)\b", StudyOptions)]
    private static partial Regex Dimension();
}
