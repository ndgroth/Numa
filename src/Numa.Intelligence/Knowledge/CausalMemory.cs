namespace Numa.Intelligence;

// Committed edges only. Subject IDs, forecasts and unpublished text never
// leave the evidence builder. Reversals are resolved before an edge is added.
public sealed record CausalLink(int FromTurn,int ToTurn,int FromChapter,int ToChapter,string Reason)
{
    internal bool OpeningOnly { get; init; }
}

internal sealed class CausalMemory
{
    internal static readonly CausalMemory Empty = new([]);
    private readonly ILookup<int,CausalLink> incoming, outgoing;
    private readonly Dictionary<int,int> distance=[];
    internal IReadOnlyList<CausalLink> Recent { get; }

    internal CausalMemory(IEnumerable<CausalLink> links)
    {
        var edges=links.Where(e=>e.FromTurn>0 && e.FromTurn<e.ToTurn)
            .DistinctBy(e=>(e.FromTurn,e.ToTurn)).OrderByDescending(e=>e.ToTurn).Take(2048).ToArray();
        incoming=edges.ToLookup(e=>e.ToTurn);
        outgoing=edges.ToLookup(e=>e.FromTurn);
        Recent=edges.Take(32).ToArray();
        foreach (var link in edges)
            distance[link.FromTurn]=Math.Max(distance.GetValueOrDefault(link.FromTurn),
                link.OpeningOnly ? 1 : Math.Min(16,1+distance.GetValueOrDefault(link.ToTurn)));
    }

    // Long chains can break ties between already relevant, authorized memories.
    // They never establish that a scene happened or reveal evidence on their own.
    internal int Weight(int turn)=>distance.GetValueOrDefault(turn);
    internal IReadOnlyList<int> CausesOf(int turn)=>Follow(turn,true);
    internal IReadOnlyList<int> ConsequencesOf(int turn)=>Follow(turn,false);

    private int[] Follow(int turn,bool backwards)
    {
        var visited=new HashSet<int> { turn };
        var work=new Queue<int>();
        work.Enqueue(turn);
        while (work.TryDequeue(out var here))
        {
            foreach (var edge in (backwards ? incoming : outgoing)[here])
            {
                if (backwards && here!=turn && edge.OpeningOnly) continue;
                var next=backwards ? edge.FromTurn : edge.ToTurn;
                if (visited.Add(next) && (backwards || !edge.OpeningOnly)) work.Enqueue(next);
                if (visited.Count==33) break;
            }
            if (visited.Count==33) break;
        }
        visited.Remove(turn);
        return visited.Order().ToArray();
    }
}
