using Numa.Core;

namespace Numa.Web.Services;

public sealed record ReadingMapPlace(string Id, string Name, string Kind, MapPoint Point, bool Visited,
    string Availability, string? Timing);
public sealed record ReadingMapJourney(string ActionId, string PlaceId, string Label, string Mode,
    int Metres, int Minutes, IReadOnlyList<MapPoint> Path)
{
    public IReadOnlyList<string> Timing { get; init; } = [];
}
public sealed record ReadingMapReader(string PlaceId, string Character, string? Username, bool IsYou);
public sealed record ReadingMap(string Credit, string? Here, string? Viewpoint, IReadOnlyList<string> PeopleHere,
    IReadOnlyList<ReadingMapPlace> Places, IReadOnlyList<ReadingMapJourney> Journeys,
    IReadOnlyList<MapPoint> UnknownPoints)
{
    public IReadOnlyList<ReadingMapReader> Readers { get; init; } = [];
}

internal static class ReadingGeography
{
    internal static ReadingMap? For(PublishedBook published, SavedRun reading, Scene scene,
        string? viewpoint, IReadOnlyList<DialoguePartner> contacts)
    {
        var book = published.Book;
        var state = reading.State;
        var current = reading.Moments[^1];
        var position = ReadingWorld.Position(state);
        var walk = position >= 0 && current.Detour?.Visiting == true
            ? state.Additions[position].Detail.Route?.MapWalk : null;
        if (published.Guide.Geography is not { } map || state.Branch != null || PovChoices.IsPicker(book, scene) ||
            walk is null && (current.Detour != null || position >= 0)) return null;

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var known = new HashSet<string>(StringComparer.Ordinal);
        var connections = walk is null ? map.JourneysFrom(scene.Id) : [];
        var quotes = connections.SelectMany(c => c.Deadlines ?? []).Select(d => d.Evidence).Distinct().ToArray();
        var seen = new HashSet<(string Scene, int Minute, string Quote)>();
        foreach (var moment in reading.Moments)
        {
            if (moment.Detour != null || book.FindScene(moment.SceneId) is not { } role ||
                role.ViewpointId != scene.ViewpointId || Site(map, book, role, moment) is not { } site) continue;
            visited.Add(site.PlaceId);
            if (role.Id == site.SceneId || moment.Narration?.SceneId == site.SceneId)
                known.UnionWith(site.KnownPlaces);
            foreach (var quote in quotes)
                if (moment.Text.Contains(quote, StringComparison.Ordinal))
                    seen.Add((moment.SceneId, moment.Minute, quote));
        }
        foreach (var addition in state.Additions)
            if (addition.ViewpointId == scene.ViewpointId && addition.Revision <= state.Revision &&
                addition.Detail.Route?.MapWalk is { } visit) visited.Add(visit.Destination);
        var here = Site(map, book, scene, current);
        var hereId = walk?.Destination ?? here?.PlaceId;
        if (here != null)
        {
            visited.Add(here.PlaceId);
            if (scene.Id == here.SceneId || current.Narration?.SceneId == here.SceneId)
                known.UnionWith(here.KnownPlaces);
        }
        known.UnionWith(visited);

        var journeys = new List<ReadingMapJourney>();
        var blocked = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (walk is not null)
        {
            var back = ReadingWorld.Available(book,scene,state).FirstOrDefault(a => a.WorldAction?.Kind == "back");
            if (back is not null)
                journeys.Add(new(back.Id, walk.Origin, back.Label, "walk", walk.Metres, back.Minutes, []));
        }
        else if (connections.Any())
        {
            var available = StoryEngine.Available(book, state).ToDictionary(action => action.Id, StringComparer.Ordinal);
            foreach (var journey in connections)
            {
                var placeId = map.Destination(scene.Id, journey.ActionId)!;
                var timings = map.Timings(book, state, journey.ActionId,
                    (id, minute, quote) => seen.Contains((id, minute, quote))).ToArray();
                if (!available.TryGetValue(journey.ActionId, out var action))
                {
                    var late = timings.FirstOrDefault(t => !t.RoundTrip && t.WorkMinutes == 0 && t.Margin <= 0);
                    var timing = late != null ? Describe(late) : OpportunityWindows.Status(scene, state, journey.ActionId) switch
                    {
                        OpportunityStatus.Expired => "The departure window has closed.",
                        OpportunityStatus.Withdrawn => "This opportunity needs to be checked again.",
                        _ => null
                    };
                    if (timing is not null || !blocked.ContainsKey(placeId)) blocked[placeId] = timing;
                    continue;
                }
                if (!PassageSafety.Allows(book, scene, state, action.Label)) continue;
                known.Add(placeId);
                journeys.Add(new(action.Id, placeId, action.Label, journey.Mode, journey.Metres,
                    WorldRules.Duration(scene, action), journey.Path) { Timing = timings.Select(Describe).ToArray() });
            }
        }
        else if (here is not null)
        {
            foreach (var path in map.WalksFrom(book, state, here))
            {
                known.Add(path.PlaceId);
                journeys.Add(new(path.ActionId, path.PlaceId, path.Label, "walk", path.Metres, path.Minutes, path.Path));
            }
        }
        if (known.Count == 0) return null;

        // Named places and people follow the active viewpoint's disclosure.
        var herePeople = here == null || walk != null ? [] : contacts.Where(contact => scene.People.Any(p =>
            p.Id == contact.Id && WorldRules.Watches(scene, p))).Select(p => p.Name).Distinct().ToArray();
        var reachable = journeys.Select(journey => journey.PlaceId).ToHashSet(StringComparer.Ordinal);
        var places = map.Places.Where(place => known.Contains(place.Id) &&
            PassageSafety.Allows(book, scene, state, place.Name)).Select(place =>
                new ReadingMapPlace(place.Id, place.Name, place.Kind, place.Point, visited.Contains(place.Id),
                    place.Id == hereId ? "here" : reachable.Contains(place.Id) ? "available" :
                    blocked.ContainsKey(place.Id) ? "unavailable" : "no-route",
                    reachable.Contains(place.Id) ? null : blocked.GetValueOrDefault(place.Id))).ToArray();
        if (places.Length == 0) return null;
        var visible = places.Select(place => place.Id).ToHashSet(StringComparer.Ordinal);
        journeys.RemoveAll(j => !visible.Contains(j.PlaceId));
        var occupied = places.Select(place => place.Point).ToHashSet();
        var unknown = map.Places.Where(place => place.ShowWhenUnknown).Select(place => place.Point)
            .Distinct().Where(point => !occupied.Contains(point)).ToArray();
        return new(map.Credit, hereId, viewpoint, herePeople, places, journeys, unknown);
    }

    private static string Describe(JourneyTiming timing)
    {
        var leg = timing.RoundTrip ? "the round trip" : "travel";
        var work = timing.WorkMinutes > 0 ? $" and {timing.WorkMinutes} min for the task" : "";
        var result = timing.Margin switch
        {
            > 0 => $"That leaves {timing.Margin} min to spare.",
            0 => "That takes you right to the deadline. You need to finish earlier.",
            _ => $"That would be {-timing.Margin} min too late."
        };
        return $"{timing.Evidence} Allow {timing.TravelMinutes} min for {leg}{work}. {result}";
    }

    // A linked reading can borrow its displayed chapter's public map at
    // the same location. A chapter number alone is never location evidence.
    private static MapScene? Site(StoryGeography map, BookEdition book, Scene role, Moment moment)
    {
        if (moment.Detour != null || moment.Location != role.Location) return null;
        if (map.At(role.Id) is { } direct) return direct;
        if (moment.Narration is not { } link || map.At(link.SceneId) is not { } site ||
            !CharacterReading.CanLinkChapter(moment) ||
            PovChoices.ChapterOpening(book, role) is not { } entry || entry.Chapter.Id != link.SceneId ||
            entry.Chapter.Location != role.Location || moment.SourceOffset != entry.Start ||
            link.PrefixLength < 0 || link.PrefixLength > moment.Text.Length ||
            !moment.Text.AsSpan(link.PrefixLength).SequenceEqual(entry.Chapter.Passage.AsSpan(entry.Start, entry.End - entry.Start)))
            return map.EarlierSite(book, role);
        return site;
    }

    internal static Reading? TryWalk(PublishedBook published, SavedRun reading, Scene scene, string actionId)
    {
        if (!actionId.StartsWith("map-walk-", StringComparison.Ordinal) ||
            published.Guide.Geography is not { } map || SourceReading.CurrentCut(reading) != null ||
            Site(map, published.Book, scene, reading.Moments[^1]) is not { } site ||
            For(published, reading, scene, null, [])?.Journeys.Any(j => j.ActionId == actionId) != true) return null;
        return map.Walk(published.Book, reading.State, site, actionId);
    }
}
