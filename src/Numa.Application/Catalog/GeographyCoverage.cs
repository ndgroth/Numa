using Numa.Core;

namespace Numa.Web.Services;

public sealed record GeographyCoverage(int Places, int Positions, int Scenes, int Chapters,
    int TotalChapters, int Connections, int Journeys, int ReturnWalks)
{
    public static GeographyCoverage Measure(BookEdition book, StoryGeography? map)
    {
        var chapters=book.Scenes.Where(s=>s.ViewpointId=="source-narrator" && !s.Ending)
            .Select(s=>s.Chapter).Distinct().Count();
        return new(map?.Places.Count ?? 0,map?.Places.DistinctBy(p=>p.Point).Count() ?? 0,
            map?.Scenes.Count ?? 0,map?.Scenes.Select(a=>book.FindScene(a.SceneId)!)
                .Where(s=>s.ViewpointId=="source-narrator" && !s.Ending).Select(s=>s.Chapter).Distinct().Count() ?? 0,
            chapters,map?.Connections.Count ?? 0,map?.Journeys.Count ?? 0,
            map?.Scenes.Sum(a=>a.WalkDestinations.Count) ?? 0);
    }

    // A replacement may move a citation, but must not silently lose a
    // destination or discard previously reviewed route coverage.
    public static void RequireRetention(StoryGeography? previous, StoryGeography? next, bool sameEdition=true)
    {
        if (previous == null) return;
        if (next == null || next.Scenes.Count < previous.Scenes.Count ||
            next.Places.DistinctBy(p=>p.Point).Count()<previous.Places.DistinctBy(p=>p.Point).Count() ||
            next.Journeys.Count < previous.Journeys.Count || next.Connections.Count < previous.Connections.Count ||
            next.Scenes.Sum(s=>s.WalkDestinations.Count) < previous.Scenes.Sum(s=>s.WalkDestinations.Count))
            throw new BookValidationException("Map coverage declined. Review the missing scenes and journeys before publication.");
        var ids=next.Places.Select(p=>p.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var place in previous.Places)
            if (!ids.Contains(place.Id))
                throw new BookValidationException($"Missing previously mapped place '{place.Id}'.");
        if (!sameEdition) return;
        var scenes=next.Scenes.ToDictionary(s=>s.SceneId);
        var links=next.Connections.Select(c=>(c.From,c.To,c.Mode)).ToHashSet();
        var legs=next.Journeys.Select(j=>(j.SceneId,j.ActionId)).ToHashSet();
        if (previous.Scenes.Any(s=>!scenes.TryGetValue(s.SceneId,out var now) ||
            s.WalkDestinations.Count!=0 && s.PlaceId!=now.PlaceId ||
            s.WalkDestinations.Except(now.WalkDestinations).Any()) ||
            previous.Connections.Any(c=>!links.Contains((c.From,c.To,c.Mode))) ||
            previous.Journeys.Any(j=>!legs.Contains((j.SceneId,j.ActionId))))
            throw new BookValidationException("A map update would remove a saved scene anchor or route.");
    }
}
