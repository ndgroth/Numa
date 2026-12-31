namespace Numa.Core;

public sealed record MapPoint(double Latitude, double Longitude)
{
    internal bool IsValid => double.IsFinite(Latitude) && double.IsFinite(Longitude) &&
        Latitude is >= -85 and <= 85 && Longitude is >= -180 and <= 180;

    // Surface distance in metres. A route may be longer than this.
    public double DistanceTo(MapPoint other)
    {
        const double radians = Math.PI / 180;
        var y = Math.Sin((Latitude - other.Latitude) * radians / 2);
        var x = Math.Sin((Longitude - other.Longitude) * radians / 2);
        var h = y*y + Math.Cos(Latitude*radians) * Math.Cos(other.Latitude*radians) * x*x;
        return 12_742_000 * Math.Asin(Math.Sqrt(Math.Clamp(h,0,1)));
    }
}

public sealed record MapPlace(string Id, string Name, string Kind, MapPoint Point)
{
    public bool ShowWhenUnknown { get; init; }
    public string? Precision { get; init; }
    public IReadOnlyList<string> Hierarchy { get; init; } = [];
}

public sealed record MapScene(string SceneId, string PlaceId)
{
    public IReadOnlyList<string> KnownPlaces { get; init; } = [];
    public int AfterOffset { get; init; }
    public int EvidenceLength { get; init; }
    public string? PassageSha256 { get; init; }
    public IReadOnlyList<string> WalkDestinations { get; init; } = [];

    public static MapScene Cited(Scene scene,string placeId,string quote)
    {
        var index=scene.Passage.IndexOf(quote,StringComparison.Ordinal);
        if (string.IsNullOrWhiteSpace(quote) || index<0 || index!=scene.Passage.LastIndexOf(quote,StringComparison.Ordinal))
            throw new InvalidDataException($"Map evidence is missing or ambiguous in scene '{scene.Id}'.");
        return new(scene.Id,placeId) {AfterOffset=index+quote.Length,EvidenceLength=quote.Length,
            PassageSha256=StoryGeography.PassageHash(scene)};
    }
}

// Reference information only. Travel needs an independently eligible action.
public sealed record MapConnection(string From, string To, string Mode, int Metres, int Minutes)
{
    public IReadOnlyList<MapPoint> Path { get; init; } = [];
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
    public IReadOnlyList<MapConnection> Connections { get; init; } = [];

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
        if (Version is not (1 or 2 or 3) || !Short(Credit, 240) || Places is not { Count: > 0 and <= 1024 } ||
            Scenes is not { Count: <= 16384 } || Journeys is not { Count: <= 4096 } ||
            Connections is not { Count: <= 4096 } || Version < 3 && Connections.Count != 0)
            throw new BookValidationException("Invalid story geography version, credit or size.");

        var points = new Dictionary<string, MapPlace>(StringComparer.Ordinal);
        foreach (var place in Places)
            if (place is null || !Short(place.Id, 120) || !Short(place.Name, 120) || !Short(place.Kind, 40) ||
                place.Point is not { IsValid: true } || !points.TryAdd(place.Id, place) ||
                place.Precision is not (null or "verified" or "approximate" or "fictional") ||
                place.Hierarchy is not { Count: <= 8 } || place.Hierarchy.Any(level => !Short(level,120)))
                throw new BookValidationException("Map places need unique IDs, names, categories and valid coordinates.");

        var connections = new HashSet<(string From,string To,string Mode)>();
        foreach (var link in Connections)
            if (link == null || !Short(link.From,120) || !Short(link.To,120) || link.From == link.To ||
                !points.ContainsKey(link.From) || !points.ContainsKey(link.To) ||
                link.Mode is not ("walk" or "car" or "bus" or "rail" or "ship" or "boat" or "horse" or "carriage") ||
                !connections.Add((link.From, link.To, link.Mode)) || link.Metres is <= 0 or > 40_100_000 ||
                link.Minutes is <= 0 or > 525_600 || link.Path is not { Count: <= 512 } ||
                link.Path.Count == 1 || link.Path.Any(point => point is not { IsValid: true }))
                throw new BookValidationException("Invalid or duplicate geographic connection.");

        var anchors = new Dictionary<string, MapScene>(StringComparer.Ordinal);
        foreach (var anchor in Scenes)
        {
            if (anchor is null || !Short(anchor.SceneId, 200) || book.FindScene(anchor.SceneId) is not { } scene ||
                !Short(anchor.PlaceId, 120) || !points.ContainsKey(anchor.PlaceId) ||
                anchor.KnownPlaces is not { Count: <= 64 } ||
                anchor.KnownPlaces.Any(id => !Short(id, 120) || !points.ContainsKey(id)) ||
                anchor.WalkDestinations is not { Count: <= 8 } ||
                !anchors.TryAdd(anchor.SceneId, anchor))
                throw new BookValidationException("Map scene anchors must reference existing scenes and places.");
            if (anchor.AfterOffset < 0 || anchor.AfterOffset > scene.Passage.Length ||
                anchor.EvidenceLength < 0 || anchor.EvidenceLength > anchor.AfterOffset ||
                (anchor.AfterOffset == 0) != (anchor.EvidenceLength == 0) ||
                anchor.AfterOffset > 0 && (char.IsHighSurrogate(scene.Passage[anchor.AfterOffset-1]) ||
                    char.IsLowSurrogate(scene.Passage[anchor.AfterOffset-anchor.EvidenceLength])) ||
                Version < 3 && (anchor.AfterOffset != 0 || anchor.PassageSha256 != null || anchor.WalkDestinations.Count > 0) ||
                Version == 3 && (scene.Ending || PovChoices.IsPicker(book,scene) ||
                    !string.Equals(anchor.PassageSha256, PassageHash(scene), StringComparison.OrdinalIgnoreCase)))
                throw new BookValidationException($"Invalid or outdated map evidence for scene '{scene.Id}'.");
            foreach (var target in anchor.WalkDestinations)
                if (scene.ViewpointId == "source-narrator" || !anchor.KnownPlaces.Contains(target) ||
                    !connections.Contains((anchor.PlaceId,target,"walk")) ||
                    points[target].Kind is not ("beach" or "landmark" or "vista" or "waterfront" or "town"))
                    throw new BookValidationException($"A voluntary walk at '{scene.Id}' requires a known public destination.");
        }

        var targets = new Dictionary<(string Scene, string Action), string>();
        var shared = book.Rules.ToDictionary(rule => rule.Action.Id, StringComparer.Ordinal);
        foreach (var journey in Journeys)
        {
            if (journey is null || !Short(journey.SceneId, 200) || !Short(journey.ActionId, 200) ||
                journey.Mode is not ("walk" or "car" or "bus" or "rail") &&
                    (Version<3 || journey.Mode is not ("ship" or "boat" or "horse" or "carriage")) ||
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

    public static string PassageHash(Scene scene) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(scene.Passage)));
}
