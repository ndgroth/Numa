using System.Text.RegularExpressions;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Web.Services;

internal sealed record ReviewInsight(string Category, string Heading, string Summary, ReviewEntry[] Evidence);
internal sealed record ReviewDevelopment(string Summary, int Records, int Chapters, int SetAside,
    int AuthorEdits, ReviewInsight[] Insights, ReviewTraitStudy[] Facets);

// This is an author's reading of the published text. It never writes a
// baseline or treats the route through a particular save as the manuscript.
internal sealed partial class ProfileReviewIndex
{
    private sealed record Observation(ReviewEntry Row, string Route, string? Audience, bool Speech, bool Inner, string Topic)
    {
        internal string Key => Row.Point!.CatalogTrait;
        internal int Chapter => Row.Chapter;
        internal int Minute => Row.Point!.Minute;
        internal int Value => Row.Point!.Value;
        internal int End => Row.Point!.ThroughChapter ?? Chapter;
        internal bool Text => Row.Located == true;
    }

    private ILookup<string, Observation> study = Array.Empty<Observation>().ToLookup(e => e.Row.Actor);
    private ILookup<string, ReviewEntry> byActor = Array.Empty<ReviewEntry>().ToLookup(e => e.Actor);
    private sealed record ExchangeLine(ReviewEntry Excerpt, int Words, bool Question);
    private ILookup<string, ExchangeLine> groupLines = Array.Empty<ExchangeLine>().ToLookup(e => e.Excerpt.Actor);
    internal string? MainSubject { get; private set; }

    private void IndexDevelopment(ProfileCast cast, Dictionary<int, Scene?> primary, CancellationToken token)
    {
        var accepted = new List<Observation>();
        byActor = Entries.ToLookup(e => e.Actor, StringComparer.Ordinal);
        // Speech spans are author attribution, not guesses from proximity.
        var voices = new Dictionary<string, ILookup<string, string>>(StringComparer.Ordinal);
        var exchanges = new List<ExchangeLine>();
        int spanBudget = ActionLimit;
        foreach (var scene in primary.Values.OfType<Scene>())
        {
            token.ThrowIfCancellationRequested();
            if (spanBudget <= 0) { Limited = true; break; }
            var quotes = new List<(string Speaker, string Words)>();
            var adjacent = new Queue<(int Start, string Actor)>();
            foreach (var line in scene.Speech)
            {
                if (--spanBudget < 0) { Limited = true; break; }
                if (line.Length is < 4 or > 420 || line.Start < 0 || line.Start > scene.Passage.Length - line.Length) continue;
                var text = scene.Passage.Substring(line.Start, line.Length);
                if (!SpeechAttribution.IsQuotedLine(text)) continue;
                string actor = cast.IdFor(line.CharacterId, scene.Chapter);
                quotes.Add((actor, text));
                if (!names.ContainsKey(actor) || installations.Contains(actor) ||
                    cast.ChapterIdentities.TryGetValue(line.CharacterId, out var dates) && !dates.ContainsKey(scene.Chapter))
                {
                    adjacent.Clear();
                    continue;
                }
                adjacent.Enqueue((line.Start, actor));
                if (adjacent.Count > 3) adjacent.Dequeue();
                if (adjacent.Count != 3 || adjacent.Select(t => t.Actor).Distinct().Count() != 3) continue;
                int start = adjacent.Peek().Start, end = line.Start + line.Length;
                if (start >= line.Start || end - start > 360 || exchanges.Count >= CheckLimit) continue;
                var context = scene.Passage[start..end];
                if (UncertainSetting().IsMatch(context) || ContextBreak().IsMatch(context)) continue;
                exchanges.Add(new(new(actor, null, scene.Chapter, "Three attributed voices", context),
                    ChoiceWindow.WordCount(text), text.IndexOfAny(['?', '？', '؟']) >= 0));
            }
            if (quotes.Count > 0) voices[scene.Id] = quotes.ToLookup(q => q.Speaker, q => q.Words, StringComparer.Ordinal);
        }

        foreach (var row in Entries)
        {
            token.ThrowIfCancellationRequested();
            if (row.Point is not { } p || row.Author || installations.Contains(row.Actor) ||
                row.Source is "Derived" or "Operational" || row.Confidence < 70 ||
                row.Located != true && row.Source != "Cast register" ||
                Quality(row) is { Classification: "Contradictory" or "Unverified" } ||
                Unresolved(row.Actor) || row.Target != null && Unresolved(row.Target)) continue;
            bool Unresolved(string role) => cast.ChapterIdentities.TryGetValue(role, out var dates) &&
                !dates.ContainsKey(row.Chapter);

            var scene = primary.GetValueOrDefault(row.Chapter);
            if (p.SceneId != null && p.SceneId != scene?.Id) continue;
            // Keep each standalone viewpoint apart. Alternative role scenes
            // remain visible individually under Evidence, never spliced in.
            var route = p.SceneId == null ? "" : scene!.ViewpointId;
            string? audience = null;
            bool speech = false, inner = false;
            if (row.Located == true && scene != null)
            {
                var citation = row.Citation;
                var narrative = citation;
                if (SpeechAttribution.QuotationRanges(citation).Any())
                {
                    if (voices.TryGetValue(scene.Id, out var speakers))
                        speech = speakers[row.Actor].Take(256).Any(q => citation.Contains(q, StringComparison.Ordinal));
                    // A character may mention a crowd or privacy in dialogue.
                    // Neither is evidence about the audience in this scene.
                    var chars = citation.ToCharArray();
                    foreach (var range in SpeechAttribution.QuotationRanges(citation)) chars.AsSpan(range).Fill(' ');
                    narrative = new string(chars);
                }
                bool shared = PublicCue().IsMatch(narrative), alone = PrivateCue().IsMatch(narrative);
                if (shared != alone && !UncertainSetting().IsMatch(narrative))
                    audience = shared ? "In company" : "In private";
                inner = InteriorCue().IsMatch(narrative);
            }
            accepted.Add(new(row, route, audience, speech, inner, row.Located == true ? Topic(row.Citation) : "Cast assessments"));
        }
        study = accepted.ToLookup(e => e.Row.Actor, StringComparer.Ordinal);
        groupLines = exchanges.ToLookup(e => e.Excerpt.Actor, StringComparer.Ordinal);
        MainSubject = study.OrderByDescending(g => g.Select(e => e.Chapter).Distinct().Count())
            .ThenByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
    }

    internal ReviewDevelopment Development(string actor, string? target = null, bool personal = false,
        string? selected = null, int? through = null)
    {
        bool InScope(ReviewEntry e) => (!through.HasValue || e.Chapter <= through) &&
            (personal ? e.Target == null : target == null || e.Target == target);
        bool Filter(ReviewEntry e) => InScope(e) && (selected == null || e.Trait == selected);
        var all = study[actor].Where(o => InScope(o.Row)).ToArray();
        var rows = all.Where(o => Filter(o.Row)).ToArray();
        var recorded = byActor[actor].Where(Filter).ToArray();
        int edits = recorded.Count(r => r.Author);
        var chapters = rows.Select(r => r.Chapter).Distinct().Order().ToArray();
        var findings = new List<(int Weight, ReviewInsight Item)>();
        var label = Names.GetValueOrDefault(actor) ?? "This character";
        void Add(int weight, string category, string heading, string summary, params Observation[] points)
        {
            var citations = points.Select(p => p.Row).Distinct().ToArray();
            findings.Add((weight, new(category, heading, summary, citations)));
        }

        foreach (var group in rows.GroupBy(r => (r.Route, r.Row.Target, r.Key)))
        {
            var trait = traits[group.Key.Key];
            var to = group.Key.Target;
            string heading = trait.Label + (to == null ? "" : " toward " + names[to]);
            // Compare like sources. A register period counts once even
            // if it spans years. An editor's assessment is not a new event.
            foreach (var layer in group.GroupBy(s => s.Text))
            {
                var timeline = layer.GroupBy(r => (r.Chapter, r.Minute))
                    .Select(g => g.OrderByDescending(r => r.Row.Source == "Stated")
                        .ThenByDescending(r => r.Row.Source == "Editorial").First()).ToArray();
                var first = timeline[0];
                var last = timeline[^1];
                var peak = timeline.MaxBy(o => o.Value)!;
                int count = timeline.Length;
                var shared = layer.LastOrDefault(r => r.Audience == "In company");
                var alone = layer.LastOrDefault(r => r.Audience == "In private");
                if (shared != null && alone != null)
                    Add(70, "Audience", heading,
                        $"The latest passage in company is rated {shared.Value}%. The latest private one is rated {alone.Value}%. " +
                        "The circumstances may also differ.", shared, alone);
                if (trait.Group == "Motives" && peak.Value >= 50 && layer.Key)
                    Add(peak.Value + Math.Min(15, count), "Motives", heading,
                        $"{trait.Description} The highest recorded intensity is {peak.Value}% in Ch. {peak.Chapter}. " +
                        "Check whether the passage supports this motive or another explanation.", first, peak);
                if (count < 2)
                {
                    if (layer.Key)
                        Add(1, to == null ? "Personal" : "Relationships", heading,
                            "Only one dated observation is available. The direction of change is unknown.", first);
                    continue;
                }
                int delta = last.Value - first.Value;
                string trend = delta == 0 ? $"starts and ends at {first.Value}%" :
                    $"{(delta > 0 ? "rises" : "falls")} from {first.Value}% to {last.Value}%";
                string basis = layer.Key ? "observations" : "cast assessments";
                var adjacent = timeline.Zip(timeline.Skip(1), (a, b) => (From: a, To: b, Delta: b.Value - a.Value))
                    .MaxBy(x => Math.Abs(x.Delta));
                string summary = $"Across {count} {basis}, the rating {trend} " +
                    $"({When(first)} to {When(last)}).";
                int magnitude = Math.Abs(adjacent.Delta);
                int weight = Math.Abs(delta) + Math.Min(10, count) + (layer.Key ? 10 : 0);
                Add(weight, to == null ? "Personal" : "Relationships", heading, summary, first, last);
                if (magnitude >= 20)
                {
                    var next = timeline.SkipWhile(o => o != adjacent.To).Skip(1).FirstOrDefault();
                    string follow = next == null ? "No later comparable rating is recorded." : next.Value == adjacent.To.Value
                        ? $"The rating holds at {next.Value}% in {When(next)}."
                        : Math.Sign(next.Value - adjacent.To.Value) != Math.Sign(adjacent.Delta)
                            ? $"The next observation reverses direction to {next.Value}% in {When(next)}."
                            : $"The trend continues to {next.Value}% in {When(next)}.";
                    Add(100 + magnitude, "Turning points", heading,
                        $"The largest recorded {(adjacent.Delta > 0 ? "rise" : "fall")} is {magnitude} points " +
                        $"between {When(adjacent.From)} and {When(adjacent.To)}. {follow}",
                        adjacent.From, adjacent.To, next ?? adjacent.To);
                }
            }
        }
        foreach (var set in rows.Where(r => r.Audience != null).GroupBy(r => r.Audience))
        {
            var example = set.Last();
            Add(5, "Audience", set.Key!, $"{set.Select(r => r.Row.Citation).Distinct().Count()} distinct excerpts explicitly signal this setting. " +
                "The setting alone cannot establish what anyone knew.", set.First(), example);
        }
        var internalReferences = rows.Where(r => r.Inner).DistinctBy(r => r.Row.Citation).ToArray();
        if (internalReferences.Length > 0)
            Add(40, "Audience", "Thoughts and wishes in narration",
                $"{internalReferences.Length} cited passages mention inner experience. Check who could know it before attributing it to a listener.",
                internalReferences[0], internalReferences[^1]);
        if (selected == null && target == null && !personal)
        {
            var audible = groupLines[actor].Where(e => InScope(e.Excerpt)).ToArray();
            if (audible.Length > 0)
            {
                var examples = new[] { audible[0].Excerpt, audible[^1].Excerpt }.Distinct().ToArray();
                string description = $"{label} speaks after two other attributed voices in {audible.Length} short passages. " +
                    $"The lines total {audible.Sum(e => e.Words)} words. Lines containing questions · {audible.Count(e => e.Question)}. " +
                    "Proximity in the text does not prove who heard them.";
                findings.Add((42, new("Audience", "Speech in group exchanges", description, examples)));
            }
        }
        foreach (var pair in Contrasts(all))
        {
            if (selected != null && selected != pair.A.Key && selected != pair.B.Key) continue;
            var a = traits[pair.A.Key];
            var b = traits[pair.B.Key];
            string toward = pair.A.Row.Target is { } partner ? " toward " + names[partner] : "";
            Add(85, "Tensions", $"{a.Label} and {b.Label}{toward}",
                $"Both ratings reach 60% or more in Ch. {Math.Max(pair.A.Chapter, pair.B.Chapter)}. {pair.Question}",
                pair.A, pair.B);
        }
        foreach (var issue in Findings.Where(f => f.Category == "Conflict" && f.Current.Actor == actor &&
            Filter(f.Current) && f.Other != null))
            findings.Add((90, new("Conflicting evidence", traits[issue.Current.Trait!].Label,
                issue.Reason, [issue.Other!, issue.Current])));

        var sorted = findings.OrderByDescending(f => f.Weight).ThenBy(f => f.Item.Heading, StringComparer.Ordinal)
            .Select(f => f.Item).ToArray();
        var strongest = sorted.FirstOrDefault(x => x.Category == "Turning points");
        string overview = rows.Length == 0 ? $"No comparable ratings for {label} in this selection." :
            $"{label} · {rows.Length} ratings across {chapters.Length} chapter{(chapters.Length == 1 ? "" : "s")}.";
        if (strongest is { Evidence: [var shiftFrom, var shiftTo, ..] })
            overview += $" Largest recorded shift · {strongest.Heading} moved from {shiftFrom.Point!.Value}% in Ch. {shiftFrom.Chapter} to {shiftTo.Point!.Value}% in Ch. {shiftTo.Chapter}.";
        return new(overview, rows.Length, chapters.Length, recorded.Length - rows.Length - edits, edits,
            sorted, Facets(all, selected));
    }

    private static string When(Observation point) => point.Minute == 0 ? $"Ch. {point.Chapter}" :
        $"Ch. {point.Chapter} +{point.Minute} min";

    private const RegexOptions StudyOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    [GeneratedRegex(@"\*{3,}|\b(?:meanwhile|later|earlier|remembered|telephone|phone|the next day|message|recording|recorded|imagined|overheard)\b", StudyOptions)]
    private static partial Regex ContextBreak();
    [GeneratedRegex(@"\b(?:in public|publicly|in company|in front of (?:everyone|everybody|the others|the guests|the class|the crowd|the family|them all)|in full view of|before (?:the crowd|the audience)|loud enough for (?:everyone|everybody)|devant tout le monde|en public)\b", StudyOptions)]
    private static partial Regex PublicCue();
    [GeneratedRegex(@"\b(?:in private|privately|out of earshot|(?:when|once|while) (?:they|we) were alone|alone together|between the two of them|so (?:that )?nobody (?:could|would) hear|en privé|à huis clos)\b", StudyOptions)]
    private static partial Regex PrivateCue();
    [GeneratedRegex(@"\b(?:if|might|would|imagined|pretended|never|not|unless|supposedly|reportedly)\b", StudyOptions)]
    private static partial Regex UncertainSetting();
    [GeneratedRegex(@"\b(?:thought|wanted|wished|feared|hoped|wondered|remembered|knew|decided|regretted|se demandait|pensait|espérait)\b", StudyOptions)]
    private static partial Regex InteriorCue();

    private static readonly (string First, string Second, string Question)[] Oppositions =
    [
        ("courage", "fear", "What did the character risk despite being afraid?"),
        ("hope", "anxiety", "What outcome is hoped for, and what might prevent it?"),
        ("anger", "selfControl", "Does the action reflect the anger or the effort to contain it?"),
        ("honesty", "secrecy", "What can the character say truthfully while keeping something back?"),
        ("duty", "ambition", "Do the obligation and the personal goal point in different directions?"),
        ("trust", "suspicion", "Is trust limited to a particular promise or task?"),
        ("affection", "contempt", "Which side of the relationship is expressed in each passage?"),
        ("affection", "cruelty", "Does the character show warmth and cause harm under different circumstances?"),
        ("respect", "dismissiveness", "What does this character value, and what do they dismiss?"),
        ("loyalty", "deception", "Could loyalty coexist with withholding the truth?"),
        ("kindness", "cruelty", "Does the treatment change with the situation?"),
        ("compassion", "lackOfCompassion", "Do the two accounts refer to the same need?"),
        ("gratitude", "resentment", "What does the character appreciate, and what do they resent?"),
        ("protectiveness", "disregard", "Do attempts to protect the other person respect their wishes?")
    ];

    private static IEnumerable<(Observation A, Observation B, string Question)> Contrasts(Observation[] rows)
    {
        foreach (var group in rows.Where(o => o.Value >= 60).GroupBy(o => (o.Route, o.Row.Target)))
        {
            var byKey = group.ToLookup(r => r.Key);
            foreach (var (first, second, question) in Oppositions)
            {
                if (!byKey.Contains(first) || !byKey.Contains(second)) continue;
                // Both series are chronological. Compare overlapping dates
                // only, without expanding periods or inferring missing values.
                var left = byKey[first].ToArray();
                var right = byKey[second].ToArray();
                int a = 0, b = 0;
                while (a < left.Length && b < right.Length)
                {
                    if (left[a].End < right[b].Chapter) a++;
                    else if (right[b].End < left[a].Chapter) b++;
                    else
                    {
                        yield return (left[a], right[b], question);
                        break;
                    }
                }
            }
        }
    }
}
