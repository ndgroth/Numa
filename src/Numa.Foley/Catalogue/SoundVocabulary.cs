using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace Numa.Foley;

// Synonym groups begin with the canonical token. Physical aliases also drive
// external source matching. Catalogue-only aliases never broaden that boundary.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record VocabularyDocument
{
    public required int Version { get; init; }
    public string[] PhysicalTerms { get; init; } = [];
    public string[] CatalogueTerms { get; init; } = [];
    public Dictionary<string, string> Sources { get; init; } = [];
    public string[] Settings { get; init; } = [];
    public string[] Constraints { get; init; } = [];
    public string[] PreferredLoops { get; init; } = [];
    public string[] Exclusions { get; init; } = [];
    public string[] Resets { get; init; } = [];
    public string[] Stopwords { get; init; } = [];
    public string[] Conjunctions { get; init; } = [];
    public string[] Modifiers { get; init; } = [];
    public Dictionary<string, string[]> PairedModifiers { get; init; } = [];
    public Dictionary<string, string[]> Supersedes { get; init; } = [];
}

internal sealed class SoundVocabulary
{
    internal FrozenDictionary<string, string> PhysicalRoots { get; }
    internal FrozenDictionary<string, IReadOnlyList<string>> Alternatives { get; }
    internal FrozenDictionary<string, string> Sources { get; }
    internal FrozenSet<string> Settings { get; }
    internal FrozenSet<string> Constraints { get; }
    internal FrozenSet<string> PreferredLoops { get; }
    internal FrozenSet<string> Exclusions { get; }
    internal FrozenSet<string> Resets { get; }
    internal FrozenSet<string> Stopwords { get; }
    internal FrozenSet<string> Conjunctions { get; }
    internal FrozenSet<string> Modifiers { get; }
    internal FrozenDictionary<string, FrozenSet<string>> PairedModifiers { get; }
    internal FrozenDictionary<string, FrozenSet<string>> Supersedes { get; }
    internal string ExclusionPattern { get; }

    internal SoundVocabulary(IReadOnlyList<VocabularyDocument> documents)
    {
        if (documents.Count == 0 || documents.Any(d => d.Version != 1))
            throw new InvalidDataException("Expected version 1 sound vocabulary.");
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        void Merge(IEnumerable<string> groups)
        {
            foreach (var group in groups)
            {
                if (group is not { Length: > 0 and <= 4096 }) throw new InvalidDataException("Invalid synonym group.");
                var words = group.Split(' ');
                foreach (var word in words)
                {
                    if (!aliases.TryAdd(Token(word), words[0]) && aliases[word] != words[0])
                        throw new InvalidDataException($"Ambiguous sound synonym '{word}'.");
                    if (aliases.Count > 8192) throw new InvalidDataException("Too many sound synonyms.");
                }
            }
        }
        Merge(documents.SelectMany(d => Required(d.PhysicalTerms)));
        PhysicalRoots = aliases.ToFrozenDictionary(StringComparer.Ordinal);
        Merge(documents.SelectMany(d => Required(d.CatalogueTerms)));
        var groups = aliases.GroupBy(pair => pair.Value, pair => pair.Key)
            .ToDictionary(g => g.Key, g => Array.AsReadOnly(g.Prepend(g.Key).Distinct().ToArray()));
        if (groups.Any(g => g.Value.Count > 64)) throw new InvalidDataException("Too many synonyms in one sound group.");
        Alternatives = aliases.ToFrozenDictionary(pair => pair.Key,
            pair => (IReadOnlyList<string>)groups[pair.Value], StringComparer.Ordinal);

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (word, label) in documents.SelectMany(d => Required(d.Sources)))
        {
            if (label is not { Length: > 0 and <= 64 } || string.IsNullOrWhiteSpace(label) || label.Any(char.IsControl) ||
                !names.TryAdd(Token(word), label) && names[word] != label ||
                aliases.TryGetValue(word, out var root) && root != word)
                throw new InvalidDataException($"Invalid or conflicting sound source '{word}'.");
        }
        if (names.Count is 0 or > 2048) throw new InvalidDataException("Invalid number of sound sources.");
        Sources = names.ToFrozenDictionary(StringComparer.Ordinal);
        FrozenSet<string> Set(Func<VocabularyDocument, string[]> field) =>
            Tokens(documents.SelectMany(d => Required(field(d))));
        Settings = Set(d => d.Settings);
        Constraints = Set(d => d.Constraints);
        PreferredLoops = Set(d => d.PreferredLoops);
        Exclusions = Set(d => d.Exclusions);
        Resets = Set(d => d.Resets);
        Conjunctions = Set(d => d.Conjunctions);
        Stopwords = Set(d => d.Stopwords);
        Modifiers = Set(d => d.Modifiers);
        PairedModifiers = Relations(documents.SelectMany(d => Required(d.PairedModifiers)));
        Supersedes = Relations(documents.SelectMany(d => Required(d.Supersedes)));
        if (!Settings.IsSubsetOf(Sources.Keys) || !PreferredLoops.IsSubsetOf(Sources.Keys) ||
            Supersedes.Any(p => !Sources.ContainsKey(p.Key) || !p.Value.IsSubsetOf(Sources.Keys) || p.Value.Contains(p.Key)))
            throw new InvalidDataException("Unknown or conflicting source in sound vocabulary.");
        if (Exclusions.Count is 0 or > 32 || Resets.Count is 0 or > 32 || Exclusions.Overlaps(Resets) ||
            Exclusions.Concat(Resets).Any(w => Stopwords.Contains(w) || Conjunctions.Contains(w) || Sources.ContainsKey(w)))
            throw new InvalidDataException("Missing or conflicting sound exclusion words.");
        ExclusionPattern = $@"\m({string.Join('|', Exclusions.Order(StringComparer.Ordinal))})\M(?:(?!\m({string.Join('|', Resets.Order(StringComparer.Ordinal))})\M)[^.;!?\n\r])*";
    }

    private static T Required<T>(T? value) where T : class =>
        value ?? throw new InvalidDataException("Sound vocabulary lists cannot be null.");

    // Keep SQL tsquery, PostgreSQL expression and ordinary user terms in the same alphabet.
    private static string Token(string word) =>
        word is { Length: > 0 and <= 48 } && word.All(char.IsLetterOrDigit) && word == word.ToLowerInvariant()
            ? word : throw new InvalidDataException("Use lowercase words or digits in sound vocabulary.");

    private static FrozenSet<string> Tokens(IEnumerable<string> values)
    {
        var result = values.Select(Token).ToFrozenSet(StringComparer.Ordinal);
        if (result.Count > 1024) throw new InvalidDataException("Too many sound vocabulary terms.");
        return result;
    }

    private static FrozenDictionary<string, FrozenSet<string>> Relations(IEnumerable<KeyValuePair<string,string[]>> entries)
    {
        var result = entries.GroupBy(p => Token(p.Key)).ToFrozenDictionary(g => g.Key,
            g => Tokens(g.SelectMany(p => Required(p.Value))), StringComparer.Ordinal);
        if (result.Count > 512 || result.Any(p => p.Value.Count is 0 or > 64))
            throw new InvalidDataException("Invalid sound vocabulary relationships.");
        return result;
    }
}
