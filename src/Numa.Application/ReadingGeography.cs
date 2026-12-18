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
        if (published.Guide.Geography is not { } map || reading.Moments[^1].Detour != null ||
            state.Branch != null || ReadingWorld.Position(state) >= 0 || PovChoices.IsPicker(book, scene)) return null;

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var known = new HashSet<string>(StringComparer.Ordinal);
        var connections = map.JourneysFrom(scene.Id);
        var quotes = connections.SelectMany(c => c.Deadlines ?? []).Select(d => d.Evidence).Distinct().ToArray();
        var seen = new HashSet<(string Scene, int Minute, string Quote)>();
        foreach (var moment in reading.Moments)
        {
            if (moment.Detour != null || moment.WorldLocationIsLocal(book) ||
                book.FindScene(moment.SceneId)?.ViewpointId != scene.ViewpointId ||
                map.At(moment.SceneId) is not { } site) continue;
            visited.Add(site.PlaceId);
            known.UnionWith(site.KnownPlaces);
            foreach (var quote in quotes)
                if (moment.Text.Contains(quote, StringComparison.Ordinal))
                    seen.Add((moment.SceneId, moment.Minute, quote));
        }
        var here = map.At(scene.Id);
        if (here != null)
        {
            visited.Add(here.PlaceId);
            known.UnionWith(here.KnownPlaces);
        }
        known.UnionWith(visited);

        var journeys = new List<ReadingMapJourney>();
        var blocked = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (connections.Any())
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
        if (known.Count == 0) return null;

        // Named places and people follow the active viewpoint's disclosure.
        var herePeople = here == null ? [] : contacts.Where(contact => scene.People.Any(p =>
            p.Id == contact.Id && WorldRules.Watches(scene, p))).Select(p => p.Name).Distinct().ToArray();
        var reachable = journeys.Select(journey => journey.PlaceId).ToHashSet(StringComparer.Ordinal);
        var places = map.Places.Where(place => known.Contains(place.Id) &&
            PassageSafety.Allows(book, scene, state, place.Name)).Select(place =>
                new ReadingMapPlace(place.Id, place.Name, place.Kind, place.Point, visited.Contains(place.Id),
                    place.Id == here?.PlaceId ? "here" : reachable.Contains(place.Id) ? "available" :
                    blocked.ContainsKey(place.Id) ? "unavailable" : "no-route",
                    reachable.Contains(place.Id) ? null : blocked.GetValueOrDefault(place.Id))).ToArray();
        if (places.Length == 0) return null;
        var visible = places.Select(place => place.Id).ToHashSet(StringComparer.Ordinal);
        journeys.RemoveAll(j => !visible.Contains(j.PlaceId));
        var occupied = places.Select(place => place.Point).ToHashSet();
        var unknown = map.Places.Where(place => place.ShowWhenUnknown).Select(place => place.Point)
            .Distinct().Where(point => !occupied.Contains(point)).ToArray();
        return new(map.Credit, here?.PlaceId, viewpoint, herePeople, places, journeys, unknown);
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

    private static bool WorldLocationIsLocal(this Moment moment, BookEdition book) =>
        book.FindScene(moment.SceneId) is { } scene && moment.Location != scene.Location;
}
