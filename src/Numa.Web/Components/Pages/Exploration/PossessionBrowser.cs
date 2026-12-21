using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// A placement is a memory of leaving an item. Only a separate sighting
// in the current scene can establish that the item is still there.
internal sealed class PossessionBrowser
{
    internal enum Group { All, Carried, Visible, Left }
    internal sealed record Entry(Group Kind, string Text, RecordedVisit? Visit = null);
    private const int PageSize = 12;
    private readonly ReadingView view;
    private readonly int segment, seenThrough;
    private readonly Entry[] entries = [];

    public string Query { get; set; } = "";
    public Group Kind { get; set; }
    public string Location { get; set; } = "";
    public string[] Locations { get; } = [];
    public bool CanChooseLocation => Locations.Length > 0 && Kind is Group.All or Group.Left;
    public bool Filtered => Query.Length > 0 || Kind != Group.All || Location.Length > 0;
    public int Page { get; private set; }
    public Entry[] Matches { get; private set; } = [];
    public int PageCount => Math.Max(1, (Matches.Length + PageSize - 1) / PageSize);
    public IEnumerable<Entry> Rows => Matches.Skip(Page * PageSize).Take(PageSize);
    public Entry? Expanded { get; private set; }
    public IReadOnlyList<PassageBlock> Passage { get; private set; } = [];

    public PossessionBrowser(ReadingView view, int segment, int seenThrough, string initialItem = "")
    {
        this.view = view;
        this.segment = segment;
        this.seenThrough = seenThrough;
        if (view.Personas.Count != 0 || segment < 0 || segment >= Math.Max(1, view.SourceSegments.Count) ||
            view.SourceSegments.ElementAtOrDefault(segment)?.AfterParagraph != null ||
            view.Notes?.Value is not { } notes) return;

        var placements = notes.Placements.ToLookup(p => p.Turn);
        var left = notes.Visits.Reverse()
            .Where(v => (uint)v.Turn < (uint)view.History.Count)
            .SelectMany(v => placements[v.Turn].Select(note => new Entry(Group.Left, note.Text, v)));
        entries = [..view.Inventory.Distinct().Select(item => new Entry(Group.Carried, item)),
            ..notes.Nearby.Distinct().Select(item => new Entry(Group.Visible, item)), ..left];
        Locations = entries.Select(e => e.Visit?.Location).OfType<string>()
            .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (initialItem.Length is > 0 and <= 100 && view.Inventory.Contains(initialItem)) Query = initialItem;
        Filter();
    }

    public void Filter()
    {
        if (!CanChooseLocation) Location = "";
        var term = Query.Trim();
        Matches = entries.Where(item => (Kind == Group.All || Kind == item.Kind) &&
            (Location.Length == 0 || item.Visit?.Location == Location) &&
            (ReaderDiscovery.Contains(item.Text, term) || ReaderDiscovery.Contains(item.Visit?.Location, term))).ToArray();
        Move(0);
    }

    public void Clear()
    {
        Query = Location = "";
        Kind = Group.All;
        Filter();
    }

    public void Move(int page)
    {
        Page = Math.Clamp(page, 0, PageCount - 1);
        Expanded = null;
        Passage = [];
    }

    public void Toggle(Entry item)
    {
        if (item.Visit == null || !Rows.Any(row => ReferenceEquals(row, item))) return;
        Expanded = ReferenceEquals(item, Expanded) ? null : item;
        Passage = Expanded == null ? [] : ReadingPaths.SeenPassage(view, item.Visit.Turn, segment, seenThrough);
    }
}
