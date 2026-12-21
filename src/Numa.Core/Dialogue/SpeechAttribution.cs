using System.Text;
using System.Text.RegularExpressions;

namespace Numa.Core;

public sealed record SpokenSpan(int Start, int Length, string CharacterId)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Delivery { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Take { get; init; }
}
public sealed record SpeakerCandidate(string Id, string Name, IReadOnlyList<string> Aliases);

/// <summary>Finds attributed speech without rewriting source text. Offsets are UTF-16 indices.</summary>
public static partial class SpeechAttribution
{
    private const int ContextLength = 220;
    private const string Quoted = """“[^“”\r\n]+”|«[^«»\r\n]+»|‘(?:[^‘’\r\n]|’(?=\p{L}))+’|(?<!\p{L})'(?:[^'\r\n]|'(?=\p{L}))+'|"[^"\r\n]+"|„[^„“\r\n]+“|「[^「」\r\n]+」|『[^『』\r\n]+』""";

    public static bool IsQuotedLine(string quote) => !string.IsNullOrWhiteSpace(quote) &&
        Quotation().IsMatch(quote) && !string.IsNullOrWhiteSpace(quote[1..^1]);

    [GeneratedRegex(@"\A(?:" + Quoted + @")\z",RegexOptions.CultureInvariant)]
    private static partial Regex Quotation();

    public static IEnumerable<Range> QuotationRanges(string text)
    {
        foreach (Match match in AllQuotations().Matches(text))
            if (!string.IsNullOrWhiteSpace(match.Value[1..^1]))
                yield return match.Index..(match.Index + match.Length);
    }

    [GeneratedRegex(Quoted, RegexOptions.CultureInvariant)]
    private static partial Regex AllQuotations();
    public const string SpeechVerb = @"(?:said|says|asked|asks|answered|answers|whispered|whispers|replied|replies|called|calls|murmured|murmurs|cried|cries|repeated|remarked|exclaimed|declared|protested|explained|continued|added|adds|began|shouted|shouts|yelled|told|insisted|suggested|interrupted|agreed|admitted|observed|announced|responded|dit|demanda|répondit|reprit|ajouta|souffla|murmura|s'écria|s’écria|" +
        @"stammer(?:s|ed)|stutter(?:s|ed)|falter(?:s|ed)|gasp(?:s|ed)|rasp(?:s|ed)|wheez(?:es|ed)|chok(?:es|ed) out|scream(?:s|ed)|bellow(?:s|ed)|yells|cria|hurla|chuchota|bégaya|balbutia|haleta|interrompit)";

    // Reuse cast-wide ambiguity decisions across all the passages in an import.
    public sealed class SpeakerIndex(IReadOnlyList<SpeakerCandidate> candidates, IReadOnlySet<string>? literalOnly = null)
    {
        private readonly Dictionary<string,string?> names = NameIndex(candidates, literalOnly);
        public static bool IsTitle(string word) => Title().IsMatch(word) || word is "Mistress" or "Dame" or "Professor";
        public string? Identify(string name) => Resolve(names, name);
        public IReadOnlyList<SpokenSpan> Attributed(string text) => Find(text, names, allowAlternation: false, explicitOnly: true);
    }

    public static IReadOnlyList<SpokenSpan> Find(string text, IReadOnlyList<SpeakerCandidate> candidates) =>
        string.IsNullOrWhiteSpace(text) || candidates.Count == 0 ? [] :
            Find(text, NameIndex(candidates), candidates.Count == 2, explicitOnly: false);

    // Editorial extraction must not assign a new line on the strength of turn order or a gesture.
    public static IReadOnlyList<SpokenSpan> FindAttributed(string text, IReadOnlyList<SpeakerCandidate> candidates) =>
        new SpeakerIndex(candidates).Attributed(text);

    private static IReadOnlyList<SpokenSpan> Find(string text, Dictionary<string,string?> names, bool allowAlternation, bool explicitOnly)
    {
        if (string.IsNullOrWhiteSpace(text) || names.Count == 0) return [];
        var result = new List<SpokenSpan>();
        string? preceding = null;
        string? other = null;
        var exchanges = 0;
        int previousEnd = 0;

        foreach (Match line in SpeechLines().Matches(text))
        {
            var start = line.Index;
            var end = start + line.Length;
            var contextStart = Math.Max(previousEnd, start - ContextLength);
            if (char.IsLowSurrogate(text[contextStart])) contextStart++;
            var before = text[contextStart..start];
            var after = text[end..Math.Min(text.Length, end + ContextLength)];
            var explicitTag = TagAfter().Match(after);
            var followingTag = explicitTag.Success && IntroducesNext().IsMatch(after[explicitTag.Length..]) &&
                line.Length >= 2 && ".?!…".Contains(text[end-2]);
            var speaker = explicitTag.Success && !followingTag ? Named(explicitTag, names) : null;
            var script = line.Groups["script"];
            if (script.Success)
            {
                speaker = Resolve(names, script.Value);
                if (speaker is null) continue;
                start = line.Groups["speech"].Index;
            }
            else if (!explicitTag.Success || followingTag)
            {
                speaker = Intro(before, names, explicitOnly);
                // In one paragraph, an intervening attribution can introduce
                // the next phrase of the same speaker's interrupted sentence.
                if (!explicitOnly && speaker is null && preceding is not null && !before.Contains('\n') &&
                    TagAfter().Match(before) is { Success: true } bridge && Named(bridge,names) == preceding &&
                    Continuation().IsMatch(before[bridge.Length..]))
                    speaker = preceding;
            }

            var adjacent = string.IsNullOrWhiteSpace(before) && before.Length < ContextLength;
            if (speaker is not null)
            {
                // Alternation requires two different, named turns in immediate
                // succession. A change of scene or intervening prose resets it.
                var announced = !explicitTag.Success && before.Length < ContextLength &&
                    (TagBefore().IsMatch(before.Trim().TrimEnd(':',',')) || JoinedVerb().IsMatch(before.Trim().TrimEnd(':',',')));
                other = (adjacent || announced) && preceding != speaker ? preceding : null;
                exchanges = 0;
            }
            else if (allowAlternation && adjacent && !explicitTag.Success && other is not null && exchanges < 4)
            {
                speaker = other;
                other = preceding;
                exchanges++;
            }
            else other = null;
            if (speaker is not null) result.Add(new(start,end-start,speaker));
            preceding = speaker;
            previousEnd = end;
        }
        return result;
    }

    private static string? Intro(string before, Dictionary<string,string?> names, bool explicitOnly)
    {
        var trimmed = before.TrimEnd();
        if (trimmed.Length == 0) return null;
        var cue = trimmed[^1];
        var clause = trimmed.TrimEnd(',',':','—','-','.', '!', '?').Trim();
        if (cue is ':' or ',' or '—' or '-')
        {
            if (cue == ':' && Resolve(names, clause) is { } scriptName) return scriptName;
            var intro = TagBefore().Match(clause);
            if (intro.Success)
            {
                var name = Named(intro, names);
                if (name is not null) return name;
                // A short action and a following speech verb may share a subject.
                var combined = JoinedVerb().Match(clause);
                if (combined.Success) return Named(combined, names);
            }
        }
        if (!explicitOnly && cue == '.' && !before[trimmed.Length..].Contains('\n'))
        {
            var beat = Gesture().Match(clause);
            if (beat.Success) return Named(beat, names);
        }
        return null;
    }

    private static string? Named(Match match, Dictionary<string,string?> names)
    {
        var name = match.Groups["name"].Value;
        var id = Resolve(names, name);
        var first = name.IndexOf(' ');
        if (id is null && first > 0 &&
            name[..first] is "Then" or "And" or "But" or "Finally" or "Now" or "So" or "Here" or "Presently")
            return Resolve(names, name[(first + 1)..]);
        return id;
    }

    private static string? Resolve(Dictionary<string,string?> names, string name) =>
        names.GetValueOrDefault(name.TrimEnd('.').Normalize(NormalizationForm.FormC));

    private static Dictionary<string,string?> NameIndex(IReadOnlyList<SpeakerCandidate> people, IReadOnlySet<string>? literalOnly = null)
    {
        var names = new Dictionary<string,string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var person in people)
        foreach (var raw in person.Aliases.Append(person.Name))
        {
            var name = raw.Trim().Normalize(NormalizationForm.FormC);
            if (name.Length == 0) continue;
            Add(name, person.Id);
            if (literalOnly?.Contains(person.Id) == true) continue;
            var parts = name.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            foreach (var part in new[] {parts[0],parts[^1]})
                if (char.IsUpper(part[0]) && !Title().IsMatch(part)) Add(part, person.Id);
        }
        return names;

        // A shared short name must never default to whichever face came first.
        void Add(string name, string id)
        {
            if (!names.TryAdd(name,id) && names[name]!=id) names[name]=null;
        }
    }

    private const string Name = @"(?<name>(?:(?:the|The|le|la|Le|La)\s+)?(?:(?:(?:Mrs?|Ms|Dr|Prof|St|Mme|M|Ml?le)\.\s+)?\p{Lu}[\p{L}\p{M}’'-]*(?:[ \t]+\p{Lu}[\p{L}\p{M}’'-]*){0,3}|\p{Ll}[\p{L}\p{M}’'-]*))";

    [GeneratedRegex("""(?m)^[\t ]*(?<script>\p{Lu}[\p{L}\p{M}’'.-]*(?:[ \t]+\p{Lu}[\p{L}\p{M}’'.-]*){0,3})[ \t]*:[ \t]+(?<speech>(?![\t '])[^"“‘«„「『\r\n]+)(?=\r?$)|""" +
        Quoted + @"|^[\t ]*[—–][ \t]+[^\r\n]+?(?=,?[ \t]+" + SpeechVerb + @"\s+\p{Lu})", RegexOptions.CultureInvariant)]
    private static partial Regex SpeechLines();

    [GeneratedRegex(@"^[ \t,;:—-]*(?:(?i:" + SpeechVerb + @")\s+" + Name + "|" + Name + @"\s+(?i:" + SpeechVerb + @")\b)", RegexOptions.CultureInvariant)]
    private static partial Regex TagAfter();

    [GeneratedRegex("""^[ \t]*[:,—]\s*["“‘«'„「『]""", RegexOptions.CultureInvariant)]
    private static partial Regex IntroducesNext();

    [GeneratedRegex(@"\b(?:" + Name + @"\s+(?i:" + SpeechVerb + @")|(?i:" + SpeechVerb + @")\s+" + Name + @")(?:\s+\p{Ll}+ly)?$", RegexOptions.CultureInvariant)]
    private static partial Regex TagBefore();

    [GeneratedRegex(@"(?:^|[.!?\n]\s+)" + Name + @"\s+[^.!?\r\n]{1,120}\band\s+(?:then\s+)?" + SpeechVerb + @"(?:\s+\p{Ll}+ly)?$",RegexOptions.CultureInvariant)]
    private static partial Regex JoinedVerb();

    [GeneratedRegex(@"(?:^|[.!?\n]\s+)" + Name + @"\s+(?:looked|nodded|smiled|shrugged|brushed|put|leaned|turned|paused|frowned|sighed|grinned|shook|raised|glanced)\b[^.!?\r\n]{0,135}$",RegexOptions.CultureInvariant)]
    private static partial Regex Gesture();

    [GeneratedRegex(@"^[\t ,.;:!?—-]*(?:\p{Ll}+ly[.,!?:]?\s*)?$",RegexOptions.CultureInvariant)]
    private static partial Regex Continuation();

    [GeneratedRegex(@"^(?:Dr\.?|Mrs?\.?|Miss|Master|Ms\.?|Sir|Lady|Lord|Prince|Princess|Duke|Duchess|Count|Countess|King|Queen|Aunt|Uncle|Father|Mother|Captain|Colonel|Doctor|General|The|Monsieur|Madame|Mademoiselle)$", RegexOptions.CultureInvariant)]
    private static partial Regex Title();
}
