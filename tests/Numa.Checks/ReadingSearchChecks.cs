using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingSearchChecks
{
    internal static async Task LongReading(BookCatalog catalog)
    {
        var book = catalog.Latest.Single();
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("reader-a", registered: true), writer, menus);
        var opening = await reader.StartAsync(book.Book.Id, "as-source-narrator");
        var anchor = AnnotationText.Read(opening, 0, 0, int.MaxValue).First(e => e.End - e.Start >= 4);
        var phrase = string.Join("  ", anchor.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(4));
        var run = opening;
        for (int i = 0; i < 34; i++)
        {
            var next = run.ContinueReading ?? throw new InvalidOperationException("Supply an edition with 35 continuous chapters.");
            run = await reader.ChooseAsync(run.Id, run.Revision, next.Id, run.SubmissionId);
        }
        var resumed = await reader.GetAsync(run.Id);
        Check.That(!reader.ReviewDecisions(resumed).Search("").Any(),
            "turning through the source chapters does not create story decisions");
        var search = new PassageSearch(resumed, 0, int.MaxValue, true);
        var source = search.Find(phrase, opening.Chapter, "", 0, 32).First();
        Check.That(search.Chapters.Count >= 35 && source.Turn == 0 && source.Start == anchor.Start &&
            search.Find(phrase, 0, "", 32, 32).Contains(source) &&
            new PassagePreview(resumed, 0, 0, int.MaxValue, source.Start).Page.Contains(anchor) &&
            (await reader.GetAsync(run.Id)).Revision == run.Revision && provider.Calls == 0,
            "an early chapter remains searchable after a long reading and reload, with no change to the live reading");
        Console.WriteLine($"Passed {book.Book.Title} {book.Book.Edition} search across {search.Chapters.Count} chapters and reload.");
    }

    internal static Task RunAsync()
    {
        const int current = 36;
        var turns = Enumerable.Range(0, current + 1);
        var cards = turns.Select(t => new HistoryCard(t, "Ferry", "Unshown receipt", t,
            t <= 1 ? 1 : t == 2 ? 2 : 3, t <= 2 ? "Rae" : "Kit")).ToArray();
        const string words = "A “deck‑hand’s”\t  lamp—dim. A “deck-hand’s” lamp–dim.";
        var passages = turns.Select(t => new Lazy<IReadOnlyList<PassageBlock>>(() => t switch
        {
            0 => [new(words, 0)],
            1 => [new("Old quay", 0), new("New quay", 2) { BeginsArrival = true }],
            2 => [new("Kit at the quay", 7)],
            current => throw new InvalidOperationException("Decoded an uncut passage."),
            _ => []
        })).ToArray();
        var view = new ReadingView(Guid.NewGuid(), current, "tide", "Tide", "Ferry", "Bay", 4, 50, null, false,
            [], [], [], cards, [], [], "Lin")
        {
            Passages = passages,
            SourceSegments = [new(Enumerable.Range(0, 10).Select(i => new PassageBlock($"Bell {i}", i * 2)).ToArray(), 10, []),
                new([new("Hidden coda", 20)], null, [])]
        };
        var search = new PassageSearch(view, 0, 19, true);
        Check.That(search.Chapters.SequenceEqual([1, 2, 3, 4]) && search.Viewpoints.SequenceEqual(["Kit", "Lin", "Rae"]) &&
            !search.Find("quay", 0, "", 0, 32).Any() && !passages[1].IsValueCreated &&
            !search.Find("receipt", 0, "", 0, 32).Any() && !passages[current].IsValueCreated,
            "search batches keep earlier chapters lazy and use displayed passages, never the uncut receipts");

        const string query = "\"DECK-HAND'S\" lamp-dim";
        var matched = search.Find(query, 1, "Rae", 0, 32).ToArray();
        Check.That(matched is [{ Turn: 0, Start: 1, End: 3, Words: "“deck‑hand’s”\t  lamp—dim" },
                               { Turn: 0, Start: 4, End: 6, Words: "“deck-hand’s” lamp–dim" }] &&
            matched.All(m => words.AsSpan(m.Character).StartsWith(m.Words, StringComparison.Ordinal)) &&
            !passages[2].IsValueCreated && AnnotationText.Search(view, 0, 19, query, 0, 1).Single().Text == words,
            "typography and irregular spacing retain original characters, multiple occurrences and exact jump words");
        Check.That(search.Find("quay", 1, "Rae", 0, 32).Single().Before == "Old " &&
            search.Find("quay", 2, "Rae", 0, 32).Single().Before == "New " &&
            search.Find("quay", 0, "Kit", 32, 32).Single() is { Start: 10, End: 11, Source.Chapter: 3 } &&
            search.Find("quay", 0, "", 32, 32).Select(m => m.Turn).SequenceEqual([2, 1, 1]) &&
            !search.Find("Kit", 3, "Rae", 0, 32).Any(),
            "label each side of a chapter boundary and use the actual arriving role after a switch");
        Check.That(search.Find("bell", 4, "Lin", 0, 32).Count() == 10 &&
            !search.Find("Bell 9", 0, "", 0, 1).Any() &&
            !new PassageSearch(view, 0, int.MaxValue, true).Find("coda", 0, "", 0, 1).Any() &&
            !new PassageSearch(view, 0, 1, false).Viewpoints.Contains("Lin"),
            "current page, source segment and undisclosed arrival limit both labels and results");

        var preview = new PassagePreview(view, current, 0, 19, 10);
        Check.That(preview.Page.Count == 4 && preview.Page[1].Text == "Bell 5" && preview.HasPrevious && preview.HasNext,
            "open context around the selected occurrence");
        preview.Previous();
        Check.That(!preview.HasPrevious && preview.Page[0].Text == "Bell 0", "read the preceding paragraphs");
        preview.ReturnToMatch();
        preview.Next();
        Check.That(!preview.HasNext && !preview.AtMatch && preview.Page.Count == 2 && preview.Page[^1].Text == "Bell",
            "context stops at the last seen word");
        preview.ReturnToMatch();
        Check.That(preview.AtMatch && preview.Page[1].Text == "Bell 5" && view.Revision == current &&
            new PassagePreview(view, current, 0, 19, 19).Page.Count == 0,
            "return to the selection without advancing the reading or opening an unseen word");
        var nearStart = new PassagePreview(view, current, 0, 19, 4);
        nearStart.Previous();
        Check.That(nearStart.Page.Count == 1, "an uneven leading page does not repeat the search result");
        nearStart.Next();
        Check.That(nearStart.AtMatch && nearStart.Page[1].Text == "Bell 2", "back and forward retain the selection");
        Console.WriteLine("Passed passage search, original word offsets, chapter and viewpoint filters, and preview navigation.");
        return Task.CompletedTask;
    }
}
