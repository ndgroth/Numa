using System.Globalization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Plan only from places and direct journeys already disclosed to this reader.
// Choosing a marker or comparison row has no access to the travel callback.
internal sealed class JourneyBrowser
{
    public enum VisitStatus { All, Visited, Unvisited }
    public enum Order { Time, Distance, Destination }

    private readonly ReadingMap map;
    private readonly ReadingMapPlace[] places;
    private readonly ReadingMapJourney[] routes;
    private readonly Dictionary<string, ReadingMapPlace> byId;

    public JourneyBrowser(ReadingMap map, bool travel)
    {
        this.map = map;
        Travel = travel;
        places = map.Places.OrderBy(p => p.Id != map.Here).ThenBy(p => p.Name).ToArray();
        byId = places.ToDictionary(p => p.Id, StringComparer.Ordinal);
        routes = travel ? map.Journeys.Where(j => j.PlaceId != map.Here && j.Minutes >= 0 && j.Metres >= 0 &&
            byId.GetValueOrDefault(j.PlaceId)?.Availability == "available").ToArray() : [];
        Modes = routes.Select(j => j.Mode).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Kinds = places.Select(p => p.Kind).Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        Filter();
    }

    public bool Travel { get; }
    public IReadOnlyList<ReadingMapJourney> Routes => routes;
    public bool CanPlan => routes.Length > 0;
    public string[] Modes { get; }
    public string[] Kinds { get; }
    public string Query { get; set; } = "";
    public VisitStatus Visits { get; set; }
    public string Kind { get; set; } = "";
    public bool Reachable { get; set; }
    public string Mode { get; set; } = "";
    public bool FastestOnly { get; set; }
    public Order Sort { get; set; }
    public string MinuteInput { get; set; } = "";
    public string DistanceInput { get; set; } = "";
    public int? Minutes
    {
        get => Limit(MinuteInput);
        set => MinuteInput = value?.ToString(CultureInfo.InvariantCulture) ?? "";
    }
    public int? Metres => Limit(DistanceInput);
    public bool InvalidLimit => Minutes < 0 || Metres < 0;
    public bool MoreFilters => Visits != VisitStatus.All || Kind.Length > 0 || Metres.HasValue || FastestOnly;
    private bool RequiresRoute => Reachable || Mode.Length > 0 || Minutes.HasValue || Metres.HasValue || FastestOnly;
    public bool Filtered => Query.Length > 0 || MoreFilters || RequiresRoute || Sort != Order.Time;
    public ReadingMapPlace[] Places { get; private set; } = [];
    public ReadingMapJourney[] Ranked { get; private set; } = [];
    public ReadingMapPlace? Destination { get; private set; }
    public ReadingMapJourney[] Options { get; private set; } = [];
    public ReadingMapJourney? Selected { get; private set; }
    public string Name(ReadingMapJourney trip) => byId[trip.PlaceId].Name;
    public string Name(string id) => byId[id].Name;
    public int Page { get; private set; }
    public int PageCount => Math.Max(1, (Ranked.Length + StoryEngine.MaximumSuggestions - 1) / StoryEngine.MaximumSuggestions);
    public IEnumerable<ReadingMapJourney> Comparison => Ranked.Skip(Page * StoryEngine.MaximumSuggestions)
        .Take(StoryEngine.MaximumSuggestions);
    public void Move(int page) => Page = Math.Clamp(page, 0, PageCount - 1);

    // Keep an invalid entry visible for correction. Only an empty field removes
    // a limit, and zero remains a valid budget.
    private static int? Limit(string? input) => string.IsNullOrEmpty(input) ? null :
        int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : -1;

    // Shared readings can refresh the reader markers without changing the map.
    public bool SameMap(ReadingMap next, bool travel) => travel == Travel && (ReferenceEquals(map, next) ||
        map.Here == next.Here && map.Places.SequenceEqual(next.Places) &&
        map.Journeys.SequenceEqual(next.Journeys) && map.UnknownPoints.SequenceEqual(next.UnknownPoints) &&
        map.Connections.SequenceEqual(next.Connections) && map.LastSeen.SequenceEqual(next.LastSeen) &&
        map.PeopleHere.SequenceEqual(next.PeopleHere));

    public void Filter()
    {
        Page = 0;
        var matches = places.Where(p => (Visits == VisitStatus.All || p.Visited == (Visits == VisitStatus.Visited)) &&
            (Kind.Length == 0 || p.Kind == Kind) && (ReaderDiscovery.Contains(p.Name, Query) ||
                p.Hierarchy.Any(name => ReaderDiscovery.Contains(name, Query)))).ToArray();
        var named = matches.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var minutes = Minutes;
        var metres = Metres;
        var eligible = routes.Where(j => named.Contains(j.PlaceId) && (Mode.Length == 0 || j.Mode == Mode) &&
            (minutes == null || j.Minutes <= minutes) && (metres == null || j.Metres <= metres));
        // Pick the fastest *matching* route before sorting the comparison. Ties
        // prefer shorter routes, then retain the edition's original order.
        if (FastestOnly)
            eligible = eligible.GroupBy(j => j.PlaceId).Select(g => g.MinBy(j => (j.Minutes, j.Metres))!);
        Ranked = (Sort switch
        {
            Order.Distance => eligible.OrderBy(j => j.Metres).ThenBy(j => j.Minutes).ThenBy(Name),
            Order.Destination => eligible.OrderBy(Name).ThenBy(j => j.Minutes).ThenBy(j => j.Metres),
            _ => eligible.OrderBy(j => j.Minutes).ThenBy(Name).ThenBy(j => j.Metres)
        }).ToArray();
        var reachable = Ranked.Select(j => j.PlaceId).ToHashSet(StringComparer.Ordinal);
        Places = RequiresRoute ? matches.Where(p => reachable.Contains(p.Id)).ToArray() : matches;
        SetDestination(Places.FirstOrDefault(p => p.Id == Destination?.Id) ?? Places.FirstOrDefault(), Selected);
    }

    public void Clear()
    {
        Query = Mode = Kind = MinuteInput = DistanceInput = "";
        Reachable = FastestOnly = false;
        Visits = VisitStatus.All;
        Sort = Order.Time;
        Destination = null;
        Selected = null;
        Filter();
    }

    public void ChoosePlace(string id, bool marker = false)
    {
        if (!byId.TryGetValue(id, out var place)) return;
        // All known markers stay clickable. A filtered-out marker is an
        // explicit request to leave the search, unlike a stale list event.
        if (!Places.Contains(place))
        {
            if (!marker) return;
            Clear();
        }
        SetDestination(place, Selected);
    }

    public void Preview(ReadingMapJourney trip)
    {
        if (Ranked.Any(j => ReferenceEquals(j, trip))) SetDestination(byId[trip.PlaceId], trip);
    }

    private void SetDestination(ReadingMapPlace? place, ReadingMapJourney? preferred)
    {
        Destination = place;
        Options = Ranked.Where(j => j.PlaceId == place?.Id).ToArray();
        Selected = Options.FirstOrDefault(j => ReferenceEquals(j, preferred)) ?? Options.FirstOrDefault();
    }
}
