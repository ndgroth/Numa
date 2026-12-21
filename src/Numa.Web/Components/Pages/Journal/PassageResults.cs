using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Keep one page and one lookahead match. Moving between occurrences never
// starts an unbounded search through the other batches of the reading.
internal sealed class PassageResults(PassageSearch search)
{
    internal const int TurnBatch = 32, PageSize = 12, QueryLimit = 160;
    private int[] turns = [];
    private PassageMatch[] hits = [];
    private int turnOffset, hitOffset;
    internal string Query { get; set; } = "";
    internal string Term { get; private set; } = "";
    internal string Viewpoint { get; set; } = "";
    internal int Chapter { get; set; }
    internal bool BookmarksOnly { get; set; }
    internal bool ReadingOrder { get; set; }
    internal bool WholeWords { get; set; }
    internal bool CanClear => Query.Length > 0 || Term.Length > 0 || Viewpoint.Length > 0 ||
        Chapter > 0 || BookmarksOnly || ReadingOrder || WholeWords;
    internal bool HasNextBatch => turns.Length > TurnBatch;
    internal bool HasPreviousBatch => turnOffset > 0;
    internal bool HasNextPage => hits.Length > PageSize;
    internal bool HasPreviousPage => hitOffset > 0;
    internal int? FirstTurn => turns.Length == 0 ? null : turns[0];
    internal int? LastTurn => turns.Length == 0 ? null : turns[Math.Min(turns.Length, TurnBatch) - 1];
    internal IReadOnlyList<PassageMatch> Visible => new ArraySegment<PassageMatch>(hits, 0, Math.Min(hits.Length, PageSize));

    internal void Start()
    {
        Term = Query.Length <= QueryLimit ? Query.Trim() : "";
        LoadBatch(0);
    }

    internal void Clear()
    {
        Query = Viewpoint = "";
        Chapter = 0;
        BookmarksOnly = ReadingOrder = WholeWords = false;
        Start();
    }

    private void LoadBatch(int offset)
    {
        turnOffset = offset;
        turns = Term.Length == 0 ? [] : search.Turns(Chapter, Viewpoint, BookmarksOnly, ReadingOrder)
            .Skip(turnOffset).Take(TurnBatch + 1).ToArray();
        LoadPage(0);
    }

    private void LoadPage(int offset)
    {
        hitOffset = offset;
        hits = turns.Length == 0 ? [] : search.Find(Term, Chapter, Viewpoint, turnOffset, TurnBatch,
            BookmarksOnly, ReadingOrder, WholeWords).Skip(hitOffset).Take(PageSize + 1).ToArray();
    }

    internal void MoveBatch(int direction)
    {
        if (direction == 1 && HasNextBatch || direction == -1 && HasPreviousBatch)
            LoadBatch(turnOffset + direction * TurnBatch);
    }

    internal void MovePage(int direction)
    {
        if (direction == 1 && HasNextPage || direction == -1 && HasPreviousPage)
            LoadPage(hitOffset + direction * PageSize);
    }

    internal int Slot(PassageMatch hit) => Array.IndexOf(hits, hit, 0, Math.Min(PageSize, hits.Length));

    internal bool CanStep(PassageMatch hit, int direction)
    {
        var index = Slot(hit);
        return index >= 0 && (direction == 1 && index + 1 < hits.Length ||
            direction == -1 && (index > 0 || HasPreviousPage));
    }

    internal PassageMatch? Step(PassageMatch hit, int direction)
    {
        if (!CanStep(hit, direction)) return null;
        var next = Slot(hit) + direction;
        if (next is >= 0 and < PageSize) return hits[next];
        MovePage(direction);
        return hits[direction > 0 ? 0 : PageSize - 1];
    }
}
