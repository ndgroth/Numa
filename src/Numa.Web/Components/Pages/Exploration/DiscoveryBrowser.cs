using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

internal sealed class DiscoveryBrowser
{
    private const int VisitBatch = 64;
    private readonly DiscoveryHistory history;
    private readonly Dictionary<int, bool> available = [];
    private readonly List<Discovery> matches = [];
    private Discovery[] candidates = [];
    private int next;

    public DiscoveryBrowser(ReadingView view, int segment, int seenThrough)
    {
        history = new(view, segment, seenThrough);
        var disclosed = history.Search("").ToArray();
        Chapters = disclosed.Select(e => e.Visit?.Chapter ?? 0).Where(c => c > 0).Distinct().Order().ToArray();
        Locations = Options(disclosed.Select(e => e.Visit?.Location));
        Topics = Options(disclosed.Select(e => e.Topic));
        HasVisits = disclosed.Any(e => e.Visit != null);
        Filter();
    }

    public IReadOnlyList<int> Chapters { get; }
    public IReadOnlyList<string> Locations { get; }
    public IReadOnlyList<string> Topics { get; }
    public bool HasVisits { get; }
    public string Query { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Chapter { get; set; }
    public string Location { get; set; } = "";
    public string Topic { get; set; } = "";
    public bool WithPassage { get; set; }
    public bool OldestFirst { get; set; }
    public bool Filtered => Query.Length > 0 || Kind.Length > 0 || Chapter != 0 ||
        Location.Length > 0 || Topic.Length > 0 || WithPassage || OldestFirst;
    public IReadOnlyList<Discovery> Matches => matches;
    public bool HasMore => next < candidates.Length;

    private static string[] Options(IEnumerable<string?> labels) => labels.OfType<string>()
        .Where(label => !string.IsNullOrWhiteSpace(label)).Distinct(StringComparer.Ordinal)
        .Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    public void Filter()
    {
        var rows = history.Search(Query, Enum.TryParse<DiscoveryKind>(Kind, out var kind) ? kind : null,
            conflicts: Kind == "conflict", stale: Kind == "stale")
            .Where(e => (Chapter == 0 || e.Visit?.Chapter == Chapter) &&
                (Location.Length == 0 || e.Visit?.Location == Location) &&
                (Topic.Length == 0 || e.Topic == Topic) && (!WithPassage || e.Visit != null));
        // A return to chapter one can be the latest event. Sort by visit,
        // keeping ties in their recorded order and undated notes at the end.
        if (OldestFirst) rows = rows.OrderBy(e => e.Visit?.Turn ?? int.MaxValue);
        candidates = rows.ToArray();
        next = 0;
        matches.Clear();
        LoadMore();
    }

    public void LoadMore()
    {
        // Checking a passage may decode a visit. Only do that on request,
        // after narrowing by metadata, at most once per turn and screen cutoff.
        var budget = VisitBatch;
        while (next < candidates.Length)
        {
            var entry = candidates[next];
            if (WithPassage && entry.Visit is { } visit)
            {
                if (!available.TryGetValue(visit.Turn, out var readable))
                {
                    if (budget == 0) break;
                    budget--;
                    available[visit.Turn] = readable = history.Passage(entry).Any(b => !string.IsNullOrWhiteSpace(b.Text));
                }
                if (readable) matches.Add(entry);
            }
            else matches.Add(entry);
            next++;
        }
    }

    public IReadOnlyList<PassageBlock> Passage(Discovery entry) => history.Passage(entry);

    public void Clear()
    {
        Query = Kind = Location = Topic = "";
        Chapter = 0;
        WithPassage = OldestFirst = false;
        Filter();
    }
}
