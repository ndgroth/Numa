using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// The store always serves an ascending window. The journal can reverse its
// display and navigate sparse bookmarks using only the turn numbers.
internal sealed class JournalNavigation(ReadingView view)
{
    internal const int PageSize = 12;
    private Guid reading = view.Id;
    private int turns = view.History.Count;
    private IReadOnlyList<BookmarkCard> bookmarks = view.Bookmarks;
    private (int Turn, bool Saved, bool ReadingOrder)? origin;

    internal bool Saved { get; private set; }
    internal bool ReadingOrder { get; private set; }
    internal int Page { get; private set; }
    internal int Count => Saved ? bookmarks.Count : turns;
    internal int Pages => Count == 0 ? 1 : 1 + (Count - 1) / PageSize;
    private int Offset => Page * PageSize;
    internal int Length => Math.Min(PageSize, Count - Offset);
    internal int Start => ReadingOrder ? Offset : Count - Offset - Length;
    internal int? Expanded { get; private set; }
    internal int? ExpandedSlot => Expanded is int turn ? DisplayIndex(IndexOf(turn, Saved)) - Offset : null;
    internal bool CanReturn => origin.HasValue;

    internal void Refresh(ReadingView view)
    {
        turns = view.History.Count;
        bookmarks = view.Bookmarks;
        if (reading != view.Id)
        {
            reading = view.Id;
            ReadingOrder = false;
            Filter(false);
            return;
        }
        if (origin is { } point && IndexOf(point.Turn, point.Saved) < 0) origin = null;
        if (Expanded is int turn && Open(turn)) return;
        MovePage(Page);
    }

    internal void Filter(bool saved)
    {
        Saved = saved;
        origin = null;
        MovePage(0);
    }

    internal void MovePage(int page)
    {
        Page = Math.Clamp(page, 0, Pages - 1);
        Close();
    }

    internal int TurnAt(int slot)
    {
        if ((uint)slot >= Length) throw new ArgumentOutOfRangeException(nameof(slot));
        return TurnAtIndex(ReadingOrder ? Start + slot : Start + Length - 1 - slot);
    }

    internal void ChangeOrder(bool readingOrder)
    {
        if (ReadingOrder == readingOrder) return;
        var anchor = Expanded ?? (Length == 0 ? null : (int?)TurnAt(0));
        ReadingOrder = readingOrder;
        if (anchor is int turn) Page = DisplayIndex(IndexOf(turn, Saved)) / PageSize;
    }

    internal bool Open(int turn)
    {
        var index = IndexOf(turn, Saved);
        if (index < 0) return false;
        Expanded = turn;
        Page = DisplayIndex(index) / PageSize;
        return true;
    }

    internal void Close() => Expanded = null;

    internal int? Adjacent(int direction)
    {
        if (Expanded is not int turn || direction is not (-1 or 1)) return null;
        var index = IndexOf(turn, Saved) + direction;
        return (uint)index < Count ? TurnAtIndex(index) : null;
    }

    internal bool Revisit(int turn)
    {
        if ((uint)turn >= turns) return false;
        if (Expanded is int previous && (Saved || previous != turn))
            origin = (previous, Saved, ReadingOrder);
        Saved = false;
        return Open(turn);
    }

    internal bool Return()
    {
        if (origin is not { } point) return false;
        origin = null;
        if (IndexOf(point.Turn, point.Saved) < 0) return false;
        Saved = point.Saved;
        ReadingOrder = point.ReadingOrder;
        return Open(point.Turn);
    }

    private int DisplayIndex(int index) => ReadingOrder ? index : Count - 1 - index;
    private int TurnAtIndex(int index) => Saved ? bookmarks[index].Index : index;

    private int IndexOf(int turn, bool saved)
    {
        if ((uint)turn >= turns) return -1;
        if (!saved) return turn;
        int low = 0, high = bookmarks.Count - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var candidate = bookmarks[middle].Index;
            if (candidate == turn) return middle;
            if (candidate < turn) low = middle + 1;
            else high = middle - 1;
        }
        return -1;
    }
}
