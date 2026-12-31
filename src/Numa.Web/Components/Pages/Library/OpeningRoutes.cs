using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Search and compare the public picker cards only. Neither operation starts a reading.
internal sealed class OpeningRoutes(ReadingView view)
{
    internal enum Order { Impact, Authored, FirstChapter, Coverage }
    internal const int MenuLimit = 400;
    internal const int PageSize = 12;
    private readonly List<PersonaCard> selected = [];
    public IReadOnlyList<PersonaCard> Selected => selected;
    public IReadOnlyList<PersonaCard> Matches { get; private set; } = view.Personas;
    public string Query { get; set; } = "";
    public string Chapter { get; set; } = "";
    public string Depth { get; set; } = "";
    public bool FirstOnly { get; set; }
    public Order Sort { get; set; }
    public int Limit { get; private set; } = PageSize;
    public bool Filtered => Query.Length > 0 || Chapter.Length > 0 || Depth.Length>0 || FirstOnly || Sort != Order.Impact;

    public void Filter()
    {
        Limit = PageSize;
        var term = Query.Trim();
        var chapter = Chapter.Trim();
        var number = chapter.Length == 0 ? 0 : ChapterNumber(chapter);
        var found = view.Personas.Where(p => (!FirstOnly || p.StartingChapter == 1) &&
            (Depth.Length==0 || p.Depth==Depth) &&
            (number == 0 || p.Coverage.Runs.Any(run => run.First <= number && number <= run.Last)) &&
            (term.Length == 0 || ReaderDiscovery.Matches(p, term)));
        // The full roster arrives in impact order, before filtering or paging.
        Matches = (Sort switch
        {
            Order.Authored => found.OrderBy(p => p.BookOrder),
            Order.FirstChapter => found.OrderBy(p => p.StartingChapter > 0 ? p.StartingChapter : int.MaxValue).ThenBy(p => p.BookOrder),
            Order.Coverage => found.OrderByDescending(p => view.TotalChapters > 0 ? p.Coverage.Count : p.Scenes).ThenBy(p => p.BookOrder),
            _ => found
        }).ToArray();
    }

    private int ChapterNumber(string label)
    {
        if (view.ChapterLabels == null)
            return int.TryParse(label, out var n) && n > 0 && n <= view.TotalChapters ? n : -1;
        for (var i = 1; i <= view.TotalChapters; i++)
            if (string.Equals(label, view.ChapterLabel(i), StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    public void Clear()
    {
        Query = Chapter = Depth = "";
        FirstOnly = false;
        Sort = Order.Impact;
        Matches = view.Personas;
        Limit = PageSize;
    }

    public void More() => Limit += PageSize;
    public void ClearComparison() => selected.Clear();
    public void Toggle(PersonaCard person)
    {
        if (!selected.Remove(person) && selected.Count < 2 && Matches.Contains(person))
            selected.Add(person);
    }

    // Intersect consecutive chapter ranges without expanding a long book into individual chapters.
    public (int Count, string Labels) Overlap()
    {
        if (selected.Count != 2) return (0, "");
        var left = selected[0].Coverage.Runs;
        var right = selected[1].Coverage.Runs;
        int i = 0, j = 0, count = 0;
        var labels = new List<string>();
        while (i < left.Count && j < right.Count)
        {
            var start = Math.Max(left[i].First, right[j].First);
            var end = Math.Min(left[i].Last, right[j].Last);
            if (start <= end)
            {
                count += end - start + 1;
                if (labels.Count < 6)
                    labels.Add(start == end ? view.ChapterLabel(start) : $"{view.ChapterLabel(start)}–{view.ChapterLabel(end)}");
                else if (labels.Count == 6) labels.Add("…");
            }
            if (left[i].Last < right[j].Last) i++;
            else j++;
        }
        return (count, string.Join(", ", labels));
    }
}
