using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class JournalNavigationChecks
{
    internal static void Run()
    {
        var marks = Enumerable.Range(0, 25).Select(i => new BookmarkCard(i * 7, $"Visit {i}")).ToArray();
        var view = new ReadingView(Guid.NewGuid(), 256, "survey", "Survey", "Landing", "Harbour", 8, 320, null,
            false, [], [], [], new CountOnly<HistoryCard>(257), marks, [])
        {
            Passages = new CountOnly<Lazy<IReadOnlyList<PassageBlock>>>(257)
        };
        var journal = new JournalNavigation(view);
        Check.That(journal is { Count: 257, Pages: 22, Page: 0, Start: 245, Length: 12, ExpandedSlot: null } &&
            journal.TurnAt(0) == 256 && journal.TurnAt(11) == 245 && journal.Adjacent(-1) is null,
            "the first display reverses the latest twelve timeline entries without reading the passages");
        Check.That(journal.Open(245) && journal.ExpandedSlot == 11 && journal.Adjacent(-1) == 244 &&
            journal.Open(244) && journal is { Page: 1, ExpandedSlot: 0 } && journal.Adjacent(1) == 245,
            "previous and next turn cross the descending page boundary");
        journal.ChangeOrder(true);
        Check.That(journal is { Page: 20, Start: 240, Expanded: 244, ExpandedSlot: 4 } && journal.TurnAt(4) == 244 &&
            journal.Adjacent(-1) == 243 && journal.Adjacent(1) == 245 && journal.Adjacent(0) is null,
            "sorting keeps the expanded turn visible and preserves chronological direction");
        journal.Close();
        journal.ChangeOrder(false);
        Check.That(journal is { Page: 1, Expanded: null } && journal.TurnAt(4) == 240,
            "changing order keeps the first visible turn on screen without expanding it");
        journal.MovePage(int.MaxValue);
        Check.That(journal is { Page: 21, Start: 0, Length: 5 } && journal.Open(0) &&
            journal.ExpandedSlot == 4 && journal.Adjacent(-1) is null && journal.Adjacent(1) == 1 &&
            !journal.Open(-1) && !journal.Revisit(257) && journal.Expanded == 0 && !journal.CanReturn,
            "the short final page includes the opening and invalid targets leave it selected");
        Check.Throws<ArgumentOutOfRangeException>(() => journal.TurnAt(5), "the short page has no sixth entry");
        journal.MovePage(-5);
        Check.That(journal.Page == 0 && journal.Open(256) && journal.Adjacent(1) is null,
            "the latest turn has no successor");

        journal.Filter(true);
        Check.That(journal is { Saved: true, Page: 0, Pages: 3, Count: 25, Start: 13, Length: 12, Expanded: null } &&
            journal.TurnAt(0) == 168 && journal.TurnAt(11) == 91 && !journal.Open(90) &&
            journal.Open(91) && journal.Adjacent(-1) == 84 && journal.Adjacent(1) == 98,
            "bookmark navigation uses only saved turns, including across page boundaries");
        Check.That(journal.Open(84) && journal is { Page: 1, ExpandedSlot: 0 } &&
            journal.Revisit(84) && !journal.Saved && journal.Adjacent(1) == 85 && journal.CanReturn,
            "showing a bookmark in the timeline enables adjacent unmarked turns");
        journal.ChangeOrder(true);
        Check.That(journal.Open(85) && journal.Return() &&
            journal is { Saved: true, ReadingOrder: false, Page: 1, Expanded: 84, ExpandedSlot: 0 } && !journal.Return(),
            "return restores the exact source list, order and turn once");
        journal.Refresh(view with { Bookmarks = marks[..^1] });
        Check.That(journal is { Page: 0, Pages: 2, Expanded: 84, ExpandedSlot: 11 },
            "removing another bookmark keeps the expanded turn visible even when its page changes");
        journal.Revisit(200);
        journal.Refresh(view with { Bookmarks = marks[..12] });
        Check.That(!journal.CanReturn && !journal.Return() && journal is { Saved: false, Expanded: 200 },
            "a removed return bookmark cannot replace the current timeline entry");
        Check.That(journal.Revisit(100) && journal.Revisit(50) && journal.Return() &&
            journal.Expanded == 100 && !journal.CanReturn, "a second link replaces the single return point");

        journal.Refresh(view);
        journal.Revisit(70);
        journal.Filter(true);
        Check.That(!journal.CanReturn && journal.Open(0) && journal is { Page: 2, Length: 1 },
            "filtering clears the return point and exposes the short final bookmarks page");
        journal.Refresh(view with { Bookmarks = marks[1..] });
        Check.That(journal is { Page: 1, Length: 12, Expanded: null } && journal.TurnAt(11) == 7,
            "removing the only entry on a page collapses it and clamps the page");
        journal.Refresh(view with { Bookmarks = [] });
        journal.ChangeOrder(true);
        Check.That(journal is { Page: 0, Pages: 1, Start: 0, Length: 0 } && !journal.Open(0),
            "an empty bookmarks list remains navigable");
        journal.Refresh(view);
        journal.Open(7);
        journal.Revisit(3);
        journal.Refresh(view with { Id = Guid.NewGuid() });
        Check.That(journal is { Saved: false, ReadingOrder: false, Expanded: null, CanReturn: false, Page: 0 },
            "a different reading starts at the latest page without a prior link");
        Console.WriteLine("Passed timeline order, sparse bookmark navigation, return links and changing pages.");
    }

    private sealed class CountOnly<T>(int count) : IReadOnlyList<T>
    {
        public int Count => count;
        public T this[int index] => throw new InvalidOperationException("Navigation must not load a passage or history row.");
        public IEnumerator<T> GetEnumerator() => throw new InvalidOperationException("Navigation must not enumerate the reading.");
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
