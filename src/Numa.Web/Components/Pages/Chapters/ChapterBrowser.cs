using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Keep checkpoint navigation independent of the journal's timeline page.
// Only an explicit visit to a checkpoint needs a journal read.
internal sealed class ChapterBrowser
{
    public const int PageSize = 8;
    public enum Order { Newest, Reading }

    private readonly ReadingView view;
    private readonly ChapterCheckpoint[] visits;
    private ChapterCheckpoint[] matches;

    public ChapterBrowser(ReadingView view)
    {
        this.view = view;
        visits = view.Personas.Count == 0 && view.Context != null
            ? view.Context.Checkpoints.Value.Where(c => (uint)c.Turn < (uint)view.History.Count).ToArray() : [];
        matches = visits;
        Current = visits.FirstOrDefault() is { } latest && latest.Chapter == view.Chapter ? latest : null;
        Viewpoints = visits.Select(c => c.Viewpoint).OfType<string>().Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        HasBookmarks = visits.Any(c => c.Bookmarked);
    }

    public ChapterCheckpoint? Current { get; }
    public IReadOnlyList<string> Viewpoints { get; }
    public bool HasBookmarks { get; }
    public int Total => visits.Length;
    public int Count => matches.Length;
    public int Page { get; private set; }
    public int Pages => Math.Max(1, (Count + PageSize - 1) / PageSize);
    public IEnumerable<ChapterCheckpoint> Entries => matches.Skip(Page * PageSize).Take(PageSize);
    public string Query { get; set; } = "";
    public string Viewpoint { get; set; } = "";
    public bool BookmarksOnly { get; set; }
    public Order Sort { get; set; }
    public bool Filtered => Query.Length > 0 || Viewpoint.Length > 0 || BookmarksOnly;

    public void Filter()
    {
        var term = Query.Trim();
        matches = !Filtered ? visits : visits.Where(c =>
            (!BookmarksOnly || c.Bookmarked) && (Viewpoint.Length == 0 || c.Viewpoint == Viewpoint) &&
            (term.Length == 0 || PassageSearch.MatchSpans($"Chapter {view.ChapterLabel(c.Chapter)}", term).Any())).ToArray();
        if (Sort == Order.Reading) matches = Enumerable.Reverse(matches).ToArray();
        Page = 0;
    }

    public void Clear()
    {
        Query = Viewpoint = "";
        BookmarksOnly = false;
        Filter();
    }

    public void Move(int page) => Page = Math.Clamp(page, 0, Pages - 1);

    public void ShowCurrent()
    {
        if (Current == null) return;
        // The current visit is always the newest one, even on a return to
        // the same chapter number. Keep compatible filters and the sort.
        if (Count == 0 || (Sort == Order.Newest ? matches[0] : matches[^1]) != Current) Clear();
        Move(Sort == Order.Newest ? 0 : Pages - 1);
    }
}
