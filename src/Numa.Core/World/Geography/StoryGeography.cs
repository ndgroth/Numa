namespace Numa.Core;

public sealed record MapPoint(double Latitude, double Longitude)
{
    internal bool IsValid => double.IsFinite(Latitude) && double.IsFinite(Longitude) &&
        Latitude is >= -85 and <= 85 && Longitude is >= -180 and <= 180;
}

public sealed record MapPlace(string Id, string Name, string Kind, MapPoint Point)
{
    public bool ShowWhenUnknown { get; init; }
}

public sealed record MapScene(string SceneId, string PlaceId)
{
    public IReadOnlyList<string> KnownPlaces { get; init; } = [];
}

public sealed record MapJourney(string SceneId, string ActionId, string Mode, int Metres)
{
    public IReadOnlyList<MapPoint> Path { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<MapDeadline>? Deadlines { get; init; }
}

// A public timetable, never an actor's private calendar. Evidence must occur in the
// passage reached by the action that started the clock.
public sealed record MapDeadline(string EventId, string Evidence, string? ReturnActionId = null, string? TaskActionId = null);

public sealed partial class StoryGeography
{
    public int Version { get; init; }
    public string Credit { get; init; } = "";
    public IReadOnlyList<MapPlace> Places { get; init; } = [];
    public IReadOnlyList<MapScene> Scenes { get; init; } = [];
    public IReadOnlyList<MapJourney> Journeys { get; init; } = [];

    private IReadOnlyDictionary<string, MapPlace> places = new Dictionary<string, MapPlace>();
    private IReadOnlyDictionary<string, MapScene> scenes = new Dictionary<string, MapScene>();
    private ILookup<string, MapJourney> journeys = Array.Empty<MapJourney>().ToLookup(j => j.SceneId);
    private IReadOnlyDictionary<(string Scene, string Action), string> destinations =
        new Dictionary<(string Scene, string Action), string>();

    public MapPlace? Place(string id) => places.GetValueOrDefault(id);
    public MapScene? At(string sceneId) => scenes.GetValueOrDefault(sceneId);
    public IEnumerable<MapJourney> JourneysFrom(string sceneId) => journeys[sceneId];
    public string? Destination(string sceneId, string actionId) => destinations.GetValueOrDefault((sceneId, actionId));

    internal void Validate(BookEdition book)
    {
        if (Version is not (1 or 2) || !Short(Credit, 240) || Places is not { Count: > 0 and <= 1024 } ||
            Scenes is not { Count: <= 16384 } || Journeys is not { Count: <= 4096 })
            throw new BookValidationException("Invalid story geography version, credit or size.");

        var points = new Dictionary<string, MapPlace>(StringComparer.Ordinal);
        foreach (var place in Places)
            if (place is null || !Short(place.Id, 120) || !Short(place.Name, 120) || !Short(place.Kind, 40) ||
                place.Point is not { IsValid: true } || !points.TryAdd(place.Id, place))
                throw new BookValidationException("Map places need unique IDs, names, categories and valid coordinates.");

        var anchors = new Dictionary<string, MapScene>(StringComparer.Ordinal);
        foreach (var anchor in Scenes)
            if (anchor is null || !Short(anchor.SceneId, 200) || book.FindScene(anchor.SceneId) is null ||
                !Short(anchor.PlaceId, 120) || !points.ContainsKey(anchor.PlaceId) ||
                anchor.KnownPlaces is not { Count: <= 64 } ||
                anchor.KnownPlaces.Any(id => !Short(id, 120) || !points.ContainsKey(id)) ||
                !anchors.TryAdd(anchor.SceneId, anchor))
                throw new BookValidationException("Map scene anchors must reference existing scenes and places.");

        var targets = new Dictionary<(string Scene, string Action), string>();
        var shared = book.Rules.ToDictionary(rule => rule.Action.Id, StringComparer.Ordinal);
        foreach (var journey in Journeys)
        {
            if (journey is null || !Short(journey.SceneId, 200) || !Short(journey.ActionId, 200) ||
                journey.Mode is not ("walk" or "car" or "bus" or "rail") ||
                journey.Metres is <= 0 or > 2000000 || journey.Path is not { Count: <= 512 } ||
                (journey.Path.Count == 1 || journey.Path.Any(point => point is not { IsValid: true })) ||
                !anchors.TryGetValue(journey.SceneId, out var from))
                throw new BookValidationException("Map journeys need valid, unique scene actions and route data.");
            var origin = book.FindScene(journey.SceneId)!;
            var action = origin.Actions.Find(a => a.Id == journey.ActionId) ??
                (shared.TryGetValue(journey.ActionId, out var rule) && rule.AppliesTo(origin) ? rule.Action : null);
            if (action?.To is not { } target || !anchors.TryGetValue(target, out var to) ||
                to.PlaceId == from.PlaceId || book.FindScene(target)?.ViewpointId != origin.ViewpointId ||
                WorldRules.Duration(origin, action) <= 0)
                throw new BookValidationException($"Map journey '{journey.ActionId}' must travel to a mapped scene for the same viewpoint.");
            if (!targets.TryAdd((journey.SceneId, journey.ActionId), to.PlaceId))
                throw new BookValidationException($"Duplicate map journey '{journey.ActionId}' at '{journey.SceneId}'.");
        }

        places = points;
        scenes = anchors;
        journeys = Journeys.ToLookup(journey => journey.SceneId, StringComparer.Ordinal);
        destinations = targets;
        ValidateDeadlines(book);
        IndexFootpaths(book, shared);
    }

    private static bool Short(string? text, int length) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= length && text == text.Trim() && !text.Any(char.IsControl);
}
