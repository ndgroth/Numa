using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace Numa.Web.Services;

public sealed partial record LibraryCue
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record DiscoveryDocument
    {
        public required int Version { get; init; }
        public string[] Objects { get; init; } = [];
        public string[] Sounds { get; init; } = [];
        public string[] Modifiers { get; init; } = [];
        public string[] Materials { get; init; } = [];
        public Pair[] Pairs { get; init; } = [];
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record Pair
    {
        public required string Query { get; init; }
        public string? Clip { get; init; }
        public string? Description { get; init; }
        public int MaxDurationMs { get; init; } = 10000;
        public string[] Aliases { get; init; } = [];
        public string[] Variants { get; init; } = [];
        public string[] Require { get; init; } = [];
        public string[] OneOf { get; init; } = [];
        public string[] Exclude { get; init; } = [];
    }

    // Each alternative is a group of required words. For example, a hard
    // floor can be described as "stone" or by both "hard" and "floor".
    private sealed record SearchRule(int MaxDurationMs, string[] Variants,
        string[] Required, string[][] Alternatives, string[] Excluded)
    {
        internal bool Matches(IReadOnlySet<string> metadata) =>
            Required.All(metadata.Contains) && !Excluded.Any(metadata.Contains) &&
            (Alternatives.Length == 0 || Alternatives.Any(words => words.All(metadata.Contains)));
    }

    private sealed class Discovery
    {
        internal FrozenSet<string> Objects { get; }
        internal FrozenSet<string> Sounds { get; }
        internal FrozenSet<string> Modifiers { get; }
        internal FrozenSet<string> Materials { get; }
        internal FrozenDictionary<string, string> Searches { get; }
        internal FrozenDictionary<string, string> SpecificSearches { get; }
        internal FrozenDictionary<string, string> Canonical { get; }
        internal FrozenDictionary<string, SearchRule> Pairs { get; }

        internal Discovery(IReadOnlyList<DiscoveryDocument> documents)
        {
            if (documents.Count == 0 || documents.Any(d => d.Version != 1 || d.Pairs is null))
                throw new InvalidDataException("Expected version 1 sound discovery data.");
            FrozenSet<string> Words(Func<DiscoveryDocument,string[]> field)
            {
                var words = documents.SelectMany(d => field(d) ??
                    throw new InvalidDataException("Missing sound discovery vocabulary.")).ToFrozenSet(StringComparer.Ordinal);
                if (words.Count is 0 or > 2048 || !words.All(Word))
                    throw new InvalidDataException("Invalid sound discovery vocabulary.");
                return words;
            }

            Objects = Words(d => d.Objects);
            Sounds = Words(d => d.Sounds);
            Modifiers = Words(d => d.Modifiers);
            Materials = Words(d => d.Materials);
            var clips = new Dictionary<string,string>(StringComparer.Ordinal);
            var descriptions = new Dictionary<string,string>(StringComparer.Ordinal);
            var aliases = new Dictionary<string,string>(StringComparer.Ordinal);
            var rules = new Dictionary<string,SearchRule>(StringComparer.Ordinal);
            foreach (var pair in documents.SelectMany(d => d.Pairs))
            {
                if (pair is null || rules.Count >= 2048 || !QueryText(pair.Query) || pair.MaxDurationMs is < 300 or > 10000 ||
                    pair.Aliases is not { Length: <= 16 } || pair.Aliases.Any(a => !QueryText(a) || !aliases.TryAdd(a,pair.Query)) ||
                    pair.Variants is not { Length: <= 5 } || !pair.Variants.All(Phrase) ||
                    pair.Require is not { Length: <= 12 } || !pair.Require.All(Word) ||
                    pair.OneOf is not { Length: <= 8 } || !pair.OneOf.All(Phrase) ||
                    pair.Exclude is not { Length: <= 16 } || !pair.Exclude.All(Word) ||
                    pair.Clip is { } clip && (!Word(clip) || !clips.TryAdd(clip,pair.Query)) ||
                    pair.Description is { } name && (!Phrase(name) || !descriptions.TryAdd(name,pair.Query)))
                    throw new InvalidDataException("Invalid or conflicting sound discovery pair.");

                var required = (pair.Require.Length > 0 ? pair.Require :
                    pair.Query.Split(' ').Where(term => term is not ("single" or "on"))).Select(Root).ToArray();
                var excluded = pair.Exclude.Select(Root).ToArray();
                var alternatives = pair.OneOf.Select(group => group.Split(' ').Select(Root).ToArray()).ToArray();
                if (required.Length == 0 || required.Intersect(excluded).Any() ||
                    !rules.TryAdd(pair.Query,new(pair.MaxDurationMs,pair.Variants,required,alternatives,excluded)))
                    throw new InvalidDataException("Ambiguous sound discovery query.");
            }
            if (rules.Count == 0 || aliases.Keys.Any(rules.ContainsKey))
                throw new InvalidDataException("Missing discovery queries or overlapping aliases.");
            Searches = clips.ToFrozenDictionary(StringComparer.Ordinal);
            SpecificSearches = descriptions.ToFrozenDictionary(StringComparer.Ordinal);
            Canonical = aliases.ToFrozenDictionary(StringComparer.Ordinal);
            Pairs = rules.ToFrozenDictionary(StringComparer.Ordinal);
        }

        // Every expansion goes to a provider. Keep the same alphabet, phrase
        // length and word limit even for administrator-installed extensions.
        private static bool Word(string word) => word is { Length: > 0 and <= 48 } && word.All(char.IsAsciiLetterLower);
        private static bool Phrase(string value) => value is { Length: > 0 and <= 54 } &&
            value.Split(' ') is { Length: <= 7 } words && words.All(Word);
        private static bool QueryText(string value) => Phrase(value) && value.Length >= 4 && value.Contains(' ');
    }

    private static IReadOnlyDictionary<string,string> WordRoots => Numa.Foley.SoundSearch.WordRoots;

    internal IEnumerable<string> SearchTerms()
    {
        if (Layer == "atmosphere") return [Query,Atmosphere.Queries[Query].Retry];
        if (Data.Pairs.TryGetValue(Query,out var rule) && rule.Variants.Length > 0)
            return rule.Variants.Distinct(StringComparer.Ordinal);
        var shorter = Query.Split(' ').Where(t => !Data.Modifiers.Contains(t) || Data.Materials.Contains(t)).ToArray();
        var basic = string.Join(' ',shorter.Select(t => WordRoots.GetValueOrDefault(t,t)));
        return new[] { Query, basic, string.Join(' ',shorter.Reverse()) }.Distinct(StringComparer.Ordinal);
    }
}
