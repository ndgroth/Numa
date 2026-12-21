namespace Numa.Web.Services;

// A map of this viewpoint's notebook, independent of the edition's travel rules.
// Only consecutive disclosed turns can establish a connection in either direction.
public sealed class VisitHistory
{
    public enum Order { Recent, Name, MostVisits }
    public sealed record Stay(RecordedVisit First, RecordedVisit Last);

    public sealed class Place
    {
        internal Place(string name)
        {
            Name = name;
            SearchName = PassageSearch.Fold(name, out _);
        }

        public string Name { get; }
        internal string SearchName { get; }
        internal HashSet<int> Chapters { get; } = [];
        internal List<Stay> Visits { get; } = [];
        internal List<ReadingNote> Notes { get; } = [];
        internal Dictionary<Place, Link> Neighbors { get; } = [];
        public IReadOnlyList<Stay> Stays => Visits;
        public IReadOnlyList<ReadingNote> Observations => Notes;
        public RecordedVisit First => Visits[0].First;
        public RecordedVisit Last => Visits[^1].Last;

        internal void Connect(Place other, int turn, bool outgoing)
        {
            if (!Neighbors.TryGetValue(other, out var link)) Neighbors[other] = link = new Link(other);
            link.LastTurn = turn;
            if (outgoing) link.Outgoing = true;
            else link.Incoming = true;
        }
    }

    public sealed class Link
    {
        internal Link(Place place) => Place = place;
        public Place Place { get; }
        public int LastTurn { get; internal set; }
        public bool Outgoing { get; internal set; }
        public bool Incoming { get; internal set; }
    }

    private readonly Dictionary<string, Place> places = new(StringComparer.Ordinal);
    private readonly List<Place> back = [];
    private readonly SortedSet<int> chapters = [];
    private Dictionary<Place, Place>? predecessors;
    public int Count => places.Count;
    public IReadOnlyCollection<int> Chapters => chapters;
    public Place? Here { get; }
    public Place? Selected { get; private set; }
    public Place? Previous => back.Count == 0 ? null : back[^1];
    public IReadOnlyList<Link> Connections { get; private set; } = [];
    public IReadOnlyList<Place> Route { get; private set; } = [];

    public VisitHistory(ReadingView view, int segment, string? initial = null)
    {
        if (view.Personas.Count != 0 || segment < 0 || segment >= Math.Max(1, view.SourceSegments.Count) ||
            view.SourceSegments.ElementAtOrDefault(segment)?.AfterParagraph != null ||
            view.Notes?.Value is not { } notes) return;

        var observed = notes.Discoveries.Concat(notes.Placements).Distinct().ToLookup(note => note.Turn);
        Place? previous = null;
        foreach (var visit in notes.Visits)
        {
            if (string.IsNullOrWhiteSpace(visit.Location) || (uint)visit.Turn >= (uint)view.History.Count)
            {
                previous = null;
                continue;
            }
            var name = visit.Location.Trim();
            if (!places.TryGetValue(name, out var place)) places.Add(name, place = new Place(name));
            if (visit.Chapter > 0 && place.Chapters.Add(visit.Chapter)) chapters.Add(visit.Chapter);
            var adjacent = previous != null && previous.Last.Turn + 1 == visit.Turn;
            if (adjacent && previous == place)
                place.Visits[^1] = place.Visits[^1] with { Last = visit };
            else
            {
                place.Visits.Add(new(visit, visit));
                if (adjacent && previous != null)
                {
                    previous.Connect(place, visit.Turn, true);
                    place.Connect(previous, visit.Turn, false);
                }
            }
            place.Notes.AddRange(observed[visit.Turn]);
            previous = place;
        }
        if (previous != null && previous.Last.Turn == view.History.Count - 1 && previous.Name == view.Location.Trim())
            Here = previous;
        if ((places.GetValueOrDefault(initial?.Trim() ?? "") ?? Here ?? places.Values.MaxBy(p => p.Last.Turn)) is { } start)
            Show(start);
    }

    public IEnumerable<Place> Search(string query, int chapter = 0, Order order = Order.Recent)
    {
        var term = PassageSearch.Fold(query.Trim(), out _);
        var matches = places.Values.Where(place => (chapter == 0 || place.Chapters.Contains(chapter)) &&
            (term.Length == 0 || place.SearchName.Contains(term, StringComparison.OrdinalIgnoreCase)));
        return order switch
        {
            Order.Name => matches.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase),
            Order.MostVisits => matches.OrderByDescending(p => p.Stays.Count).ThenByDescending(p => p.Last.Turn),
            _ => matches.OrderByDescending(p => p.Last.Turn)
        };
    }

    public void Select(Place place)
    {
        if (Selected == null || Selected == place || places.GetValueOrDefault(place.Name) != place) return;
        if (back.Count == 32) back.RemoveAt(0);
        back.Add(Selected);
        Show(place);
    }

    public void Back()
    {
        if (Previous is not { } place) return;
        back.RemoveAt(back.Count - 1);
        Show(place);
    }

    private void Show(Place place)
    {
        Selected = place;
        Connections = place.Neighbors.Values.OrderByDescending(link => link.LastTurn).ToArray();
        Route = Here == null || Here == place ? [] : RouteFrom(Here, place);
    }

    private IReadOnlyList<Place> RouteFrom(Place origin, Place destination)
    {
        // The origin is fixed for this notebook. Build its shortest paths once,
        // on first exploration, visiting each place at most once even in a cycle.
        if (predecessors == null)
        {
            predecessors = new() { [origin] = origin };
            var queue = new Queue<Place>();
            queue.Enqueue(origin);
            while (queue.TryDequeue(out var from))
                foreach (var link in from.Neighbors.Values)
                    if (link.Outgoing && predecessors.TryAdd(link.Place, from))
                        queue.Enqueue(link.Place);
        }
        if (!predecessors.ContainsKey(destination)) return [];
        var route = new List<Place> { destination };
        while (route[^1] != origin) route.Add(predecessors[route[^1]]);
        route.Reverse();
        return route;
    }
}
