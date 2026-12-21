using System.Text.RegularExpressions;

namespace Numa.Web.Services;

public sealed partial record LibraryCue(string Query, string Layer)
{
    // Only the installation's validated physical descriptors can reach remote search.
    // No book, model suggestion or local recording metadata supplies new vocabulary.
    private static readonly Discovery Data = new(Numa.Foley.SoundData.Read<DiscoveryDocument>("discovery"));

    internal static LibraryCue? ForDesign(string description, string mode, string? search)
    {
        var layer = mode=="continuous" ? "ambient" : "effect";
        if (Parse(search,layer) is { } explicitCue) return explicitCue;
        if (Data.SpecificSearches.TryGetValue(description,out var specific)) return new(specific,layer);
        if (SoundDirector.ObjectClip(description) is { } clip && Data.Searches.TryGetValue(clip,out var query))
            return new(query,layer);
        // Never put prose or a model's unrecognized phrase on the wire.
        return Parse(description,layer);
    }

    internal int MinimumDuration => Layer switch { "atmosphere"=>60000, "ambient"=>2500, _=>300 };
    internal int MaximumDuration => Layer switch
    {
        "atmosphere" => 180000,
        "ambient" => 30000,
        _ => Data.Pairs.GetValueOrDefault(Query)?.MaxDurationMs ?? 10000
    };

    public static LibraryCue? Parse(string? query, string? layer)
    {
        if (layer=="atmosphere") return query is not null && Atmosphere.Queries.ContainsKey(query) ? new(query,layer) : null;
        if (layer is not ("ambient" or "effect") || query is not {Length:>=4 and <=54} ||
            !Regex.IsMatch(query, @"\A[a-zA-Z]+(?:[ -]+[a-zA-Z]+){1,6}\z",RegexOptions.CultureInvariant)) return null;
        query=string.Join(' ',query.ToLowerInvariant().Split([' ','-'],StringSplitOptions.RemoveEmptyEntries));
        query=Data.Canonical.GetValueOrDefault(query,query);
        if (Data.Pairs.ContainsKey(query)) return new(query,layer);
        var terms=query.Split(' ');
        if (terms.Length>4 || !terms.Any(t=>Data.Objects.Contains(t) && !Data.Sounds.Contains(t)) || !terms.Any(Data.Sounds.Contains) ||
            terms.Any(t=>!Data.Objects.Contains(t) && !Data.Sounds.Contains(t) && !Data.Modifiers.Contains(t))) return null;
        return new(query,layer);
    }

    // In a general query, require an actual object and a sound independently.
    // "wooden hinge creaking" needs both the hinge and the creak.
    internal bool Matches(IReadOnlySet<string> metadata)
    {
        if (Layer=="atmosphere") return Atmosphere.Queries[Query].Accepts(metadata);
        if (Data.Pairs.TryGetValue(Query,out var pair)) return pair.Matches(metadata);
        var terms=Query.Split(' ');
        bool Has(string term) => metadata.Contains(Root(term));
        return terms.Where(t=>Data.Objects.Contains(t) && !Data.Sounds.Contains(t)).All(Has) &&
            terms.Where(Data.Sounds.Contains).All(Has) && terms.Where(Data.Materials.Contains).All(Has);
    }

    internal static string Root(string word)
    {
        if (WordRoots.TryGetValue(word,out var root)) return root;
        if (word.Length>5 && word.EndsWith("ing",StringComparison.Ordinal)) word=word[..^3];
        if (word.Length>3 && !word.EndsWith("ss",StringComparison.Ordinal) && word.EndsWith('s')) word=word[..^1];
        return word.TrimEnd('e');
    }

    internal static LibraryCue? FromAudibleClause(string clause,string layer)
    {
        // Derive only an object and action already stated in the audible clause.
        // The same private-name filter applies as for a model-suggested search.
        var terms=Regex.Matches(clause.ToLowerInvariant(),"[a-z]+").Select(match=>match.Value).ToArray();
        var words=terms.Select((term,index)=>(term,index)).ToArray();
        var pair=(from source in words where Data.Objects.Contains(source.term) && !Data.Sounds.Contains(source.term)
                  from action in words where Data.Sounds.Contains(action.term) && Related(source.index,action.index)
                  orderby Math.Abs(source.index-action.index)
                  select (source.term,action:action.term)).FirstOrDefault();
        return pair.term is null ? null : Parse($"{pair.term} {pair.action}",layer);

        bool Related(int source,int action)
        {
            var distance=Math.Abs(source-action);
            if (distance is 0 or >4) return false;
            var between=terms[(Math.Min(source,action)+1)..Math.Max(source,action)];
            return source<action
                ? between.All(word=>word is "was" or "were" or "is" or "kept" or "still" or "began" or "to" || Data.Modifiers.Contains(word))
                : between.FirstOrDefault()=="of" && between.Skip(1).All(word=>word is "a" or "the" or "dry" || Data.Modifiers.Contains(word));
        }
    }
}
