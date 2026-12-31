using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PassageResultsChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        var cards = Enumerable.Range(0, 36).Select(i => new HistoryCard(i, "Railway", "", i, 1, "Jan")).ToArray();
        var repeated = string.Join("  ", Enumerable.Repeat("steam", 25));
        var view = new ReadingView(Guid.NewGuid(), 35, "rail", "Railway", "Platform", "Town", 1, 35, null,
            false, [], [], [], cards, [new(0, "Opening")], [], "Jan")
        {
            Passages = cards.Select(card => new Lazy<IReadOnlyList<PassageBlock>>(
                () => [new(card.Index == 0 ? repeated + " steamer" : "station", 0)])).ToArray()
        };
        var results = new PassageResults(new(view, 0, int.MaxValue, true))
        {
            Query = " steam ", BookmarksOnly = true, WholeWords = true, Chapter = 1, Viewpoint = "Jan"
        };
        results.Start();
        var twelfth = results.Visible[^1];
        Check.That(results.Visible.Count == 12 && results.HasNextPage && !results.HasNextBatch &&
            !results.CanStep(results.Visible[0], -1) && twelfth is { Turn: 0, Start: 11, Character: 77 },
            "search can jump directly to a bookmarked opening and keep the original word and character positions");
        var thirteenth = results.Step(twelfth, 1)!;
        Check.That(thirteenth.Start == 12 && results.Slot(thirteenth) == 0 && results.HasPreviousPage &&
            results.Step(thirteenth, -1) == twelfth && results.Slot(twelfth) == 11,
            "next and previous occurrences cross result pages without losing repeated words");
        results.MovePage(1);
        var last = results.Step(results.Visible[^1], 1)!;
        Check.That(results.Visible.Count == 1 && last.Start == 24 && results.Step(last, 1) == null &&
            results.Step(twelfth, 1) == null && !view.Passages[12].IsValueCreated,
            "end of whole-word results and superseded selections stay within the marked material");
        results.Clear();
        Check.That(!results.CanClear && results.Visible.Count == 0 && !results.HasPreviousPage &&
            !results.HasNextBatch && results.FirstTurn is null, "clear retires active matches, pages and all filters");
        results.ReadingOrder = true;
        results.Query = "station";
        results.Start();
        Check.That(results.FirstTurn == 0 && results.LastTurn == 31 && results.HasNextBatch,
            "reading order starts at the beginning of the path");
        results.MoveBatch(1);
        Check.That(results.Visible.Select(m => m.Turn).SequenceEqual([32, 33, 34, 35]) &&
            results.HasPreviousBatch && !results.HasNextBatch, "the short final batch follows the selected order");

        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var library = new ReaderLibrary(catalog, store, await store.BookOwnerAsync("finder", Program.NikaId), writer, menus);
        var opening = await library.StartAsync(Program.NikaId, "as-source-narrator");
        var marked = await library.SetBookmarkAsync(opening.Id, opening.Revision, 0, 0, true);
        var excerpt = AnnotationText.Read(marked, 0, 0, int.MaxValue).First(e => e.Text.Length > 0);
        var query = excerpt.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
        var search = new PassageResults(new(marked, 0, excerpt.End, true))
            { Query = query, WholeWords = true, BookmarksOnly = true };
        search.Start();
        Check.That(search.Visible.Any(m => m.Start == excerpt.Start && m.Words == query) &&
            search.Visible.All(m => m.End <= excerpt.End) && (await library.GetAsync(marked.Id)).Revision == marked.Revision &&
            provider.Calls == 0, "the bookmarked manuscript opening stops at the last seen word");
        Console.WriteLine("Passed bounded match navigation, reading order, clearing filters and the Nika opening.");
    }
}
