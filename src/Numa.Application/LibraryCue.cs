using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

public sealed record LibraryCue(string Query, string Layer)
{
    // Only these generic physical descriptors leave Numa. Model text, character names, passage
    // excerpts, full URLs and search syntax can never become arbitrary library queries.
    private static readonly FrozenSet<string> Objects = Words("clock watch bell chime chain latch hinge key lock wheel cart carriage wagon sail rope mast rigging flag canvas shutter window floorboard board stair plank pottery ceramic porcelain bottle spoon fork kettle pan teapot pot pestle mortar needle loom shuttle spindle cloth silk wool leather fabric buckle button zipper brush quill pen pencil chalk slate typewriter keyboard printer switch relay motor fan pump piston gear gears ratchet pulley press telegraph radio valve gauge engine wheelbarrow elevator lift tram train locomotive railway tracks bicycle spokes boat oar paddle buoy anchor dock hull ice snow gravel sand pebbles stone cave drops tap faucet drain fountain pond reeds marsh frogs crickets cicadas bees insects owl raven crow seagull dove pigeon dog cat sheep cattle cricket grass shells shell shells coins coin compass glasses lens metronome scissors sewing machine windmill mill waterwheel branches blinds bamboo ticking");
    private static readonly FrozenSet<string> Sounds = Words("ticking ticks tolling ringing chime chiming creak creaking clicking click clacking rattling rustling fluttering flapping swishing brushing scraping scratching squeaking rubbing tapping pattering pinging dripping splashing sloshing humming whirring buzzing hissing steaming bubbling boiling clinking grinding rolling crunching padding rumbling crackling snapping plopping croaking chirping cooing hooting howling barking purring bleating lapping knocking thudding clattering rippling");
    private static readonly FrozenSet<string> Modifiers = Words("soft quiet distant gentle wooden wood metal iron brass copper stone ceramic glass cloth mechanical small old slow light hollow steady single hand");
    private static FrozenSet<string> Words(string text) => text.Split(' ').ToFrozenSet(StringComparer.Ordinal);

    public static LibraryCue? Parse(string? query, string? layer)
    {
        if (layer is not ("ambient" or "effect") || query is not {Length:>=4 and <=54} ||
            !Regex.IsMatch(query, @"^[a-z]+(?: [a-z]+){1,3}$",RegexOptions.CultureInvariant)) return null;
        var terms=query.Split(' ');
        if (!terms.Any(t=>Objects.Contains(t) && !Sounds.Contains(t)) || !terms.Any(Sounds.Contains) ||
            terms.Any(t=>!Objects.Contains(t) && !Sounds.Contains(t) && !Modifiers.Contains(t))) return null;
        return new(query,layer);
    }

    internal static LibraryCue? FromAudibleClause(string clause,string layer)
    {
        // Derive only an object and action already stated in the audible clause.
        // The same private-name filter applies as for a model-suggested search.
        var terms=Regex.Matches(clause.ToLowerInvariant(),"[a-z]+").Select(match=>match.Value).ToArray();
        var words=terms.Select((term,index)=>(term,index)).ToArray();
        var pair=(from source in words where Objects.Contains(source.term) && !Sounds.Contains(source.term)
                  from action in words where Sounds.Contains(action.term) && Related(source.index,action.index)
                  orderby Math.Abs(source.index-action.index)
                  select (source.term,action:action.term)).FirstOrDefault();
        return pair.term is null ? null : Parse($"{pair.term} {pair.action}",layer);

        bool Related(int source,int action)
        {
            var distance=Math.Abs(source-action);
            if (distance is 0 or >4) return false;
            var between=terms[(Math.Min(source,action)+1)..Math.Max(source,action)];
            return source<action
                ? between.All(word=>word is "was" or "were" or "is" or "kept" or "still" or "began" or "to" || Modifiers.Contains(word))
                : between.FirstOrDefault()=="of" && between.Skip(1).All(word=>word is "a" or "the" or "dry" || Modifiers.Contains(word));
        }
    }
}
