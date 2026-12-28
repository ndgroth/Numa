namespace Numa.BookStudio;

internal static partial class LiteraryDirection
{
    // At most sixteen moments per role enter a comparison. Keep opening and
    // ending, a spread of intervening chapters, and high-priority events.
    private sealed record Comparison(DirectionRole Role,string Name,RouteMoment First,RouteMoment Last,
        int Gaps,int Pivots,int Pressures,int Distance);

    private static IReadOnlyList<DirectionTarget> ChooseComparisons(IReadOnlyList<DirectionRole> roles,
        ILookup<string,RouteMoment> routes,IReadOnlySet<int> observed,IReadOnlySet<string> pivotal,
        IReadOnlySet<string> pressures,CancellationToken token,IReadOnlyList<string> priorities,
        IReadOnlySet<(string,int)> choices)
    {
        int Interest(RouteMoment m) => (observed.Contains(m.Chapter) ? 0 : 1) +
            (pivotal.Contains(m.Evidence.ParagraphId) ? 2 : 0)+(pressures.Contains(m.Evidence.ParagraphId) ? 2 : 0);
        var candidates=new List<Comparison>();
        foreach (var role in roles.Where(r=>r.Appearances>1))
        {
            token.ThrowIfCancellationRequested();
            var chapters=routes[role.ActorId].GroupBy(m=>m.Chapter)
                .Select(g=>g.OrderByDescending(Interest).ThenBy(m=>m.Order).First())
                .OrderBy(m=>m.Chapter).ToArray();
            var sample=StudioSource.Sample(chapters,10).Concat(chapters.OrderByDescending(Interest))
                .DistinctBy(m=>m.Chapter).Take(16).OrderBy(m=>m.Chapter).ToArray();
            for (int i=0;i<sample.Length-1;i++)
            for (int j=i+1;j<sample.Length;j++)
            {
                var first=sample[i];
                var last=sample[j];
                if (CommonLabel(first,last) is not {} label) continue;
                int Count(IReadOnlySet<string> set) => (set.Contains(first.Evidence.ParagraphId) ? 1 : 0)+
                    (set.Contains(last.Evidence.ParagraphId) ? 1 : 0);
                candidates.Add(new(role,label,first,last,
                    (observed.Contains(first.Chapter) ? 0 : 1)+(observed.Contains(last.Chapter) ? 0 : 1),
                    Count(pivotal),Count(pressures),4*(j-i)/(sample.Length-1)));
            }
        }

        string[] areas=["character","narrative","consistency"];
        // Change which already eligible questions receive attention. Never
        // send a reference title, counts or private profile to the reviewer.
        areas=priorities.Select(p=>p switch
        {
            "Character depth" or "Character autonomy" or "Relationship intelligence"=>"character",
            "Psychological credibility" or "Literary fidelity"=>"consistency",
            "Narrative understanding" or "Reader agency" or "Continuity" or "Manuscript comprehension" or "Causal understanding"=>"narrative",
            _=>""
        }).Where(a=>a.Length!=0).Concat(areas).Distinct().ToArray();
        var chosen=new List<DirectionTarget>();
        var subjects=new HashSet<string>();
        var used=new HashSet<(string,string)>();
        var chaptersUsed=new HashSet<int>();
        // Prioritize a different role and new sections each time, while
        // allowing a long single-viewpoint story to use the whole budget.
        int Score(Comparison item,string area)
        {
            int breadth=(subjects.Contains(item.Role.ActorId) ? 0 : 16)+
                (chaptersUsed.Contains(item.First.Chapter) ? 0 : 6)+
                (chaptersUsed.Contains(item.Last.Chapter) ? 0 : 6);
            int practical=choices.Contains((item.Role.ActorId,item.First.Order)) &&
                item.Last.Order>item.First.Order && area!="consistency" ? 14 : 0;
            return breadth+practical+item.Distance+(area switch
            {
                "character"=>item.Role.Missing.Count+2*item.Pressures,
                "narrative"=>3*item.Gaps+2*item.Pivots,
                _=>4*item.Pressures+item.Pivots
            });
        }
        while (chosen.Count<ScanTargetLimit)
        {
            int before=chosen.Count;
            foreach (var area in areas)
            {
                token.ThrowIfCancellationRequested();
                var pair=candidates.Where(c=>(area!="character" || c.Role.Missing.Count>0) &&
                    !used.Contains((c.First.Key,c.Last.Key))).MaxBy(c=>Score(c,area));
                if (pair==null) continue;
                used.Add((pair.First.Key,pair.Last.Key));
                subjects.Add(pair.Role.ActorId);
                chaptersUsed.Add(pair.First.Chapter);
                chaptersUsed.Add(pair.Last.Chapter);
                chosen.Add(new(pair.Role.ActorId,pair.Name,area,pair.Last.Chapter,pair.Last.Order,pair.Last.Evidence,
                    pair.First.Chapter,pair.First.Order,pair.First.Evidence));
                if (chosen.Count==ScanTargetLimit) break;
            }
            if (chosen.Count==before) break;
        }
        return chosen;
    }
}
