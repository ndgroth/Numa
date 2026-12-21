using System.Text.RegularExpressions;

namespace Numa.Foley;

public sealed record SoundSearchTerm(string Word, IReadOnlyList<string> Alternatives, bool Excluded);

public static partial class SoundSearch
{
    internal static SoundVocabulary Vocabulary { get; } = new(SoundData.Read<VocabularyDocument>("vocabulary"));
    public static IReadOnlyDictionary<string,string> WordRoots => Vocabulary.PhysicalRoots;
    public static string PostgresExclusions => Vocabulary.ExclusionPattern;

    public static bool IsRecordingId(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    [GeneratedRegex(@"[\p{L}\p{Nd}]+|[.,;!?\n\r]")]
    private static partial Regex Words();

    public static IReadOnlyList<SoundSearchTerm> Terms(string search) => Parse(search, Vocabulary, null);

    internal static IReadOnlyList<SoundSearchTerm> Parse(string search, SoundVocabulary vocabulary,
        List<List<SoundSearchTerm>>? clauses)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(search.Length, 1250);
        var terms = new List<SoundSearchTerm>();
        var seen = new HashSet<(string,bool)>();
        var excluded = false;
        List<SoundSearchTerm>? clause = null;
        var text = search.ToLowerInvariant();
        var matches = Words().Matches(text);
        for (var index = 0; index < matches.Count; index++)
        {
            var match = matches[index];
            var word = match.Value;
            if (vocabulary.Exclusions.Contains(word)) { excluded = true; continue; }
            if (word is "." or ";" or "!" or "?" or "\n" or "\r" || vocabulary.Resets.Contains(word))
            {
                clause = null;
                excluded = false;
                continue;
            }
            // A comma or conjunction starts a layer, but never cancels a negative list.
            if (word == "," || vocabulary.Conjunctions.Contains(word)) { clause = null; continue; }
            if (vocabulary.Stopwords.Contains(word)) continue;
            if (vocabulary.PairedModifiers.TryGetValue(word, out var following) && index + 1 < matches.Count &&
                following.Contains(matches[index+1].Value) &&
                text[(match.Index + match.Length)..matches[index+1].Index].All(c => c == '-' || char.IsWhiteSpace(c)))
                continue;
            var term = new SoundSearchTerm(word,
                vocabulary.Alternatives.TryGetValue(word, out var variants) ? variants : [word], excluded);
            if (seen.Add((word, excluded))) terms.Add(term);
            if (clauses is null) continue;
            if (clause is null) clauses.Add(clause = []);
            clause.Add(term);
        }
        return terms;
    }
}
