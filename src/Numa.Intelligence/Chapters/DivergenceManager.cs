using Numa.Core;

namespace Numa.Intelligence;

public sealed record DivergenceArea(string Area,int Turns,int LastTurn);

internal static class DivergenceManager
{
    // Do not infer the path the reader "should" have taken. Measure only
    // recorded changes observable to this role under the same identity.
    internal static IReadOnlyList<DivergenceArea> Assess(BookEdition book,Reading state,Scene here)
    {
        if (state.BookId!=book.Id || state.Edition!=book.Edition || state.SceneId!=here.Id ||
            state.Turns.Count!=state.Revision || book.FindScene(here.Id)!=here.Canonical) return [];
        var counts=new Dictionary<string,DivergenceArea>();
        var identity=book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter);
        foreach (var t in state.Turns.TakeLast(128))
        {
            if (t.Revision<=0 || t.Revision>state.Revision || t.Audit is not {} audit ||
                audit.Actor!=here.ViewpointId || book.FindScene(t.FromSceneId) is not {} origin ||
                origin.HistoryScope!=here.HistoryScope || origin.ViewpointId!=here.ViewpointId ||
                book.ProfileIdentities.At(origin.ViewpointId,null,origin.Chapter)!=identity) continue;
            foreach (var c in audit.Changes.Where(c=>c.KnownTo.Contains(here.ViewpointId)))
            {
                string? area=c.Kind switch
                {
                    "situation" or "item" or "condition" or "body" or "environment" or "fact"=>"Physical",
                    "memory" or "concept" or "belief" or "correction" or "discovery"=>"Knowledge",
                    "social" or "participation" or "interaction"=>"Relationships",
                    "trait" or "development"=>"Character",
                    "clock" or "event"=>"Chronology",
                    "branch"=>"Structure",
                    "arc"=>"Story arcs",
                    _=>null
                };
                if (area==null) continue;
                var previous=counts.GetValueOrDefault(area);
                if (previous?.LastTurn!=t.Revision)
                    counts[area]=new(area,(previous?.Turns ?? 0)+1,t.Revision);
            }
        }
        return counts.Values.OrderByDescending(c=>c.LastTurn).ThenBy(c=>c.Area,StringComparer.Ordinal).ToArray();
    }

    // Only order the existing bounded dependency set. Explicit consequences
    // precede thematic recurrences, with multi-area changes first among peers.
    internal static IReadOnlyList<ChapterDependency> Prioritize(IReadOnlyList<ChapterDependency> links,
        IReadOnlyList<DivergenceArea> changes)
    {
        var breadth=changes.ToLookup(c=>c.LastTurn);
        return links.OrderBy(l=>l.Kind=="recurrence")
            .ThenByDescending(l=>breadth[l.CauseRevision].Count()).ToArray();
    }
}
