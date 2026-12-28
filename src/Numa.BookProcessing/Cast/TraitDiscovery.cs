using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record TraitClue(string ActorId, string Actor, string? TargetId, string? Target, string SceneId,
    int Chapter, int Minute, int Start, string Text, bool Situational)
{
    public TraitOccurrence Cite(int value) => new(ActorId, TargetId, SceneId, Start, Text.Length, Minute, Situational, value);
}

public sealed record TraitProposal(string Label, string Method, IReadOnlyList<TraitClue> Evidence);
public sealed record DiscoveryScan(IReadOnlyList<TraitClue> Sample, IReadOnlyList<TraitProposal> Proposals,
    int Chapters, int Events, bool Limited);

public static partial class TraitDiscovery
{
    // Discover in the published chapter route only. A side scene or an
    // unchosen outcome cannot corroborate an otherwise isolated behavior.
    public static DiscoveryScan Scan(BookEdition book, ProfileCast cast, string actor, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var resolve = ProfileAnalysis.ConductNames(book, cast);
        var excluded = cast.People.Where(c => c.Kind != "person").Select(c => c.Id).ToHashSet();
        excluded.Add(FullBookCompiler.BaselineId);
        var clues = new List<TraitClue>();
        var themes = new Dictionary<string, List<TraitClue>>(StringComparer.OrdinalIgnoreCase);
        var distinct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const int sceneLimit = 32_768;
        var chapters = book.Scenes.Take(sceneLimit).Where(s => !s.Ending && s.HistoryScope == null && s.ReplyReturn == null &&
            !PovChoices.IsPicker(book, s)).GroupBy(s => s.Chapter).OrderBy(g => g.Key);
        int remaining = 12_000_000, scanned = 0;
        bool limited = book.Scenes.Count > sceneLimit;
        foreach (var group in chapters)
        {
            token.ThrowIfCancellationRequested();
            var scene = group.FirstOrDefault(s => s.ViewpointId == FullBookCompiler.BaselineId) ??
                (group.Count() == 1 ? group.First() : null);
            if (scene == null) { limited = true; continue; }
            if ((remaining -= scene.Passage.Length) < 0 || clues.Count >= 4096) { limited = true; break; }
            int chapter = scene.Chapter, minute = 0;
            if (excluded.Contains(actor) || cast.ChapterIdentities.ContainsKey(actor) || cast.IdFor(actor, chapter) != actor) continue;
            string? Person(string name) => resolve(name, chapter) is { } role &&
                cast.IdFor(role, chapter) is { } id && !excluded.Contains(id) ? id : null;
            scanned++;
            foreach (var range in scene.Passage.AsSpan().Split('\n'))
            {
                token.ThrowIfCancellationRequested();
                if (clues.Count >= 4096) { limited = true; break; }
                var paragraph = scene.Passage[range];
                if (paragraph.Length is < 8 or > 16_384 || paragraph.TrimStart().StartsWith('>')) continue;
                int cursor = 0;
                var narration = SceneEvidenceIndex.Narration(paragraph, 0, paragraph.Length);
                foreach (var sentence in FullBookCompiler.Sentences(narration))
                {
                    var quote = sentence.Trim();
                    if (quote.Length is < 8 or > 320 || quote.Any(char.IsControl)) continue;
                    int at = narration.IndexOf(quote, cursor, StringComparison.Ordinal);
                    if (at < 0) continue;
                    cursor = at + quote.Length;
                    if (!paragraph.AsSpan(at, quote.Length).SequenceEqual(quote) || quote.EndsWith('?')) continue;
                    var text = ProfileAnalysis.ConductTime(quote, ref minute);
                    if (minute >= ProfileTimeline.MinutesPerChapter ||
                        Exclude().IsMatch(text) || Subject().Match(text) is not { Success: true } match) continue;
                    var name = match.Groups["actor"].Value;
                    if (Person(name) != actor) continue;
                    var act = match.Groups["act"].Value.TrimEnd('.', '!');
                    if (Uncertain().IsMatch(act) || !distinct.Add(quote)) continue;
                    var recipients = Recipient().Matches(act).Select(m => m.Groups["target"].Value.TrimEnd('.'))
                        .Select(label => (Label: label, Id: Person(label)))
                        .Where(x => x.Id != null && x.Id != actor).DistinctBy(x => x.Id).Take(2).ToArray();
                    var recipient = recipients.Length == 1 ? recipients[0] : default;
                    bool local = match.Groups["setting"].Success || Setting().IsMatch(act);
                    var clue = new TraitClue(actor, name, recipient.Id, recipient.Label, scene.Id, chapter,
                        minute, range.Start.Value + at, quote, local);
                    clues.Add(clue);
                    foreach (var (label, directed) in Themes(act).Distinct())
                    {
                        if (directed && recipient.Id == null || !ProfilePointValidator.ValidTraitLabel(label) ||
                            ProfileCharacteristic.Find(label) is { } known && known.Directed != directed) continue;
                        if (!themes.TryGetValue(label, out var examples))
                        {
                            if (themes.Count >= 256) { limited = true; continue; }
                            themes[label] = examples = [];
                        }
                        examples.Add(directed ? clue : clue with { TargetId = null, Target = null });
                    }
                    if (clues.Count >= 4096) { limited = true; break; }
                }
            }
        }
        var proposals = themes.Where(p => p.Value.Count >= 2).OrderByDescending(p => p.Value.Count)
            .ThenBy(p => p.Key, StringComparer.Ordinal).Take(12)
            .Select(p => new TraitProposal(p.Key, "Repeated wording", Spread(p.Value, 10))).ToArray();
        return new(SampleForReview(clues), proposals, scanned, clues.Count, limited);
    }

    // Reserve room for the whole arc and for repetitions. Sampling at
    // equal intervals alone often gives a reviewer eighteen unrelated
    // sentences. Matching words select evidence, never a trait or a score.
    private static TraitClue[] SampleForReview(List<TraitClue> clues)
    {
        if (clues.Count <= 18) return clues.ToArray();
        var chosen = Spread(clues, 6).ToHashSet();
        var clusters = new Dictionary<(string Verb, string Context), List<TraitClue>>();
        foreach (var clue in clues)
        {
            var match = Subject().Match(clue.Text);
            if (!match.Success) continue;
            var terms = match.Groups["act"].Value.ToLowerInvariant()
                .Split([' ', '.', ',', '!', '’', '\''], StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length < 2 || terms[0] is "was" or "had" or "has" or "is" or "did" or "est" or "était" or "avait")
                continue;
            foreach (var token in terms.Skip(1).Where(t => t.Length >= 5 && t.All(char.IsLetter))
                .Distinct().Take(5))
            {
                var key = (terms[0], token);
                if (!clusters.TryGetValue(key, out var group)) clusters.Add(key, group = []);
                group.Add(clue);
            }
        }
        foreach (var cluster in clusters.Values.Where(g => g.Count >= 2 && g[0].Chapter != g[^1].Chapter)
            .OrderByDescending(g => g.Select(e => e.Chapter).Distinct().Count()).ThenByDescending(g => g.Count))
        {
            if (chosen.Count >= 17) break;
            chosen.Add(cluster[0]);
            chosen.Add(cluster[^1]);
        }
        foreach (var clue in Spread(clues, 18))
        {
            if (chosen.Count == 18) break;
            chosen.Add(clue);
        }
        return chosen.OrderBy(e => e.Chapter).ThenBy(e => e.Start).ToArray();
    }

    private static TraitClue[] Spread(List<TraitClue> clues, int limit) =>
        clues.Count <= limit ? clues.ToArray() :
            Enumerable.Range(0, limit).Select(i => clues[i * (clues.Count - 1) / (limit - 1)]).ToArray();

    // Recurring explicit descriptions provide open vocabulary even without
    // a local model. Individual verbs and isolated adjectives are insufficient.
    private static IEnumerable<(string Label, bool Directed)> Themes(string act)
    {
        var named = Named().Match(act);
        if (named.Success)
        {
            var phrase = named.Groups["term"].Value;
            if (!Generic().IsMatch(phrase))
                yield return (char.ToUpperInvariant(phrase[0]) + phrase[1..], named.Groups["to"].Success);
        }
        var explicitMotive = Motive().Match(act);
        if (explicitMotive.Success)
        {
            var phrase = explicitMotive.Groups["term"].Value;
            if (!Generic().IsMatch(explicitMotive.Groups["object"].Value))
                yield return (char.ToUpperInvariant(phrase[0]) + phrase[1..], false);
        }
        foreach (Match cue in Motif().Matches(act))
        {
            if (cue.Index > 0 && !PersonalPrefix().IsMatch(act[..cue.Index])) continue;
            if (cue.Groups["faith"].Success) yield return ("Religious devotion", false);
            else if (cue.Groups["rank"].Success) yield return ("Class consciousness", false);
            else if (cue.Groups["integrity"].Success) yield return ("Professional integrity", false);
            else if (cue.Groups["praise"].Success) yield return ("Need for recognition", false);
            else if (cue.Groups["loss"].Success) yield return ("Fear of abandonment", false);
            else if (cue.Groups["revenge"].Success) yield return ("Desire for revenge", true);
            else if (cue.Groups["approval"].Success) yield return ("Need for approval", true);
            else if (cue.Groups["records"].Success) yield return ("Record keeping", false);
            else if (cue.Groups["precision"].Success) yield return ("Repeated checking", false);
        }
    }

    private const RegexOptions Options = RegexOptions.CultureInvariant;
    private const string Name = @"\p{Lu}[\p{L}.’'\-]*(?: \p{Lu}[\p{L}.’'\-]*){0,3}";
    [GeneratedRegex(@"^(?:(?<setting>During|At|On|Under|In|While|Pendant|Dans|Sous|Au|En|Lorsque) [^,.;]{2,60}, )?(?<actor>" + Name + @") (?<act>\p{Ll}.+)$", Options)]
    private static partial Regex Subject();
    [GeneratedRegex(@"\b(?:towards?|for|with|from|against|on|to|of|losing|concerning|envers|pour|avec|devant|contre|à|de) (?<target>" + Name + @")", Options)]
    private static partial Regex Recipient();
    [GeneratedRegex(@"\b(?:if|unless|allegedly|reportedly|supposedly|pretended|imagined|dreamt|rumou?red|would|might|could|not|never|jamais|pas|sans|prétendait|aurait|pourrait|si|didn['’]t)\b", Options | RegexOptions.IgnoreCase)]
    private static partial Regex Exclude();
    [GeneratedRegex(@"^(?:was|is|had been) [^,.;]*\bby\b|\b(?:said|claimed|heard|told|believed|watched|saw|reported|thought|assumed|asked|knew|learned|remembered|wished|disait|raconta|avait entendu|pensait|imaginait|prétendit|croyait|vit|entendit)\b", Options)]
    private static partial Regex Uncertain();
    [GeneratedRegex(@"\b(?:during|when|whenever|while|under pressure|in public|in private|at work|on duty|off duty|in company|pendant|durant|chaque fois|lorsque|quand|en public|en privé|au travail|sous pression)\b", Options)]
    private static partial Regex Setting();
    [GeneratedRegex(@"^(?:showed|displayed|demonstrated|revealed|exhibited|fit preuve de|faisait preuve de|a fait preuve de|montra|manifestait|démontra) (?:great |remarkable |unusual |considerable |une grande |une |un |du |de la )?(?<term>\p{Ll}[\p{Ll}\-]*(?: \p{Ll}[\p{Ll}\-]*){0,2})(?:(?<to> (?:towards?|envers)) \p{Lu}[\p{L} .’'\-]*| (?:during|while|when|at|in|pendant|quand|lorsque|au|en) .+)?$", Options)]
    private static partial Regex Named();
    [GeneratedRegex(@"^(?:felt|feared|expressed|revealed|admitted|showed|displayed|exhibited|had) (?:a |an |the |her |his |their )?(?:strong |deep |persistent |constant )?(?<term>(?:fear of|need for|desire for|devotion to|sense of|longing for|obsession with|dependence on|commitment to|respect for|dedication to) (?<object>\p{Ll}[\p{Ll}\-]*(?: \p{Ll}[\p{Ll}\-]*)?))$", Options)]
    private static partial Regex Motive();
    [GeneratedRegex(@"^(?:(?:still|again|quietly|openly|silently|secretly|often|always|usually|sometimes|deliberately|" +
        @"regularly|repeatedly|had|was|felt|showed|displayed|demonstrated|revealed|exhibited|wanted|sought|planned|" +
        @"swore|vowed|a|an|the|of|her|his|their|great|deep|strong|unusual|cared about|worried about|paid attention to|judged others by) ){1,4}$", Options)]
    private static partial Regex PersonalPrefix();
    [GeneratedRegex(@"^(?:a|an|the|her|his|their|some|no|them|us|him|me|it)\b|\b(?:in|at|toward|towards|with|from|during|while|for|to|and|but)\b", Options)]
    private static partial Regex Generic();
    [GeneratedRegex(@"\b(?:(?<faith>prayed|worshipped|worshiped|attended mass|religious devotion|kept the sabbath)|" +
        @"(?<rank>social (?:class|rank|standing)|class distinction|class consciousness|beneath (?:his|her|their) station)|" +
        @"(?<integrity>professional integrity|refused to falsify|upheld (?:her|his|their) professional oath|reported misconduct)|" +
        @"(?<praise>sought recognition|wanted recognition|wanted credit|sought praise|needed praise|wanted to be admired)|" +
        @"(?<loss>fear of abandonment|afraid of being abandoned|feared being left|feared abandonment)|" +
        @"(?<revenge>revenge (?:on|against)|vengeance (?:on|against))|(?<approval>sought approval from|wanted approval from)|" +
        @"(?<records>wrote (?:it|that|the date|the time|both) down|wrote in (?:his|her|their) journal|recorded the time|kept a record)|" +
        @"(?<precision>double-checked|checked .{1,40} (?:again|twice)))\b", Options)]
    private static partial Regex Motif();
}
