using Numa.Web.Components.Pages;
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
        var latest = run.History.Count - 1;
        run = await reader.BookmarkAsync(run.Id, run.Revision, latest);
        run = await reader.SetBookmarkAsync(run.Id, run.Revision, latest, 0, true);
        var resumed = await reader.GetAsync(run.Id);
        ConversationHistoryChecks.CheckEdition(resumed, book.Book.Title);
        Check.That(!reader.ReviewDecisions(resumed).Search("").Any(),
            "turning through the source chapters does not create story decisions");
        var search = new PassageSearch(resumed, 0, int.MaxValue, true);
        var source = search.Find(phrase, opening.Chapter, "", 0, 32).First();
        Check.That(search.Turns(0, "", bookmarksOnly: true).SequenceEqual([latest, 0]) &&
            search.Turns(0, "", bookmarksOnly: true, readingOrder: true).SequenceEqual([0, latest]) &&
            search.Find(phrase, 0, "", 1, 1, bookmarksOnly: true).First() == source &&
            search.Find(phrase, 0, "", 0, 1, bookmarksOnly: true, readingOrder: true, wholeWords: true).First() == source &&
            search.Find(phrase, 0, "", 0, 1, readingOrder: true).First() == source,
            "a newly bookmarked opening comes first in reading order across the full path, even after reloading");
        Check.That(search.Chapters.Count >= 35 && source.Turn == 0 && source.Start == anchor.Start &&
            search.Find(phrase, 0, "", 32, 32).Contains(source) &&
            new PassagePreview(resumed, 0, 0, int.MaxValue, source.Start).Page.Contains(anchor) &&
            (await reader.GetAsync(run.Id)).Revision == run.Revision && provider.Calls == 0,
            "an early chapter remains searchable after a long reading and reload, with no change to the live reading");
        Console.WriteLine($"Passed {book.Book.Title} {book.Book.Edition} search across {search.Chapters.Count} chapters and reload.");
    }

    internal static async Task RunAsync()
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
        var bookmarked = new PassageSearch(view with
        {
            Bookmarks = [new(0, "Opening"), new(1, "Crossing"), new(current, "Bell")]
        }, 0, 19, true);
        Check.That(!search.Turns(0, "", bookmarksOnly: true).Any() &&
            bookmarked.Turns(0, "", bookmarksOnly: true).SequenceEqual([current, 1, 0]) &&
            bookmarked.Turns(1, "Rae", bookmarksOnly: true, readingOrder: true).SequenceEqual([0, 1]) &&
            bookmarked.Find(query, 1, "Rae", 0, 1, bookmarksOnly: true, readingOrder: true, wholeWords: true).Count() == 2 &&
            !passages[1].IsValueCreated && !passages[2].IsValueCreated &&
            !bookmarked.Find("Bell 9", 0, "", 0, 1, bookmarksOnly: true, wholeWords: true).Any() &&
            !bookmarked.Find("coda", 0, "", 0, 1, bookmarksOnly: true).Any(),
            "bookmark and order filters run before clipping the batch and leave unselected visits and unseen text alone");
        var matched = search.Find(query, 1, "Rae", 0, 32).ToArray();
        Check.That(matched is [{ Turn: 0, Start: 1, End: 3, Words: "“deck‑hand’s”\t  lamp—dim" },
                               { Turn: 0, Start: 4, End: 6, Words: "“deck-hand’s” lamp–dim" }] &&
            matched.All(m => words.AsSpan(m.Character).StartsWith(m.Words, StringComparison.Ordinal)) &&
            !passages[2].IsValueCreated && AnnotationText.Search(view, 0, 19, query, 0, 1).Single().Text == words,
            "typography and irregular spacing retain original characters, multiple occurrences and exact jump words");
        Check.That(bookmarked.Find("quay", 1, "Rae", 1, 1, bookmarksOnly: true, readingOrder: true, wholeWords: true)
                .Single() is { Before: "Old ", Turn: 1 } &&
            bookmarked.Find("quay", 2, "Rae", 0, 1, bookmarksOnly: true).Single().Before == "New " &&
            !bookmarked.Find("quay", 3, "Kit", 0, 32, bookmarksOnly: true).Any() && !passages[2].IsValueCreated,
            "the journal filter respects each side of an arrival and skips an unmarked viewpoint");
        CheckWholeWords(view);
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

        var crossing = view with
        {
            ViewpointName = "Kit",
            SourceSegments = [new([new("Leaving shore", 0), new("Harbour lights", 2) { BeginsArrival = true }], null, [])]
        };
        var before = new PassageSearch(crossing, 0, 2, false);
        var returned = new PassageSearch(crossing, 0, 3, false);
        var arrivalNote = new PersonalMark(Guid.NewGuid(), current, 2, 3, PersonalMarkKind.Note, "", "Arrival");
        Check.That(!before.Chapters.Contains(4) && before.Describe(arrivalNote) is (null, "", false) &&
            returned.Chapters.Contains(4) && returned.Describe(arrivalNote) is ({ Chapter: 4, Viewpoint: "Kit" }, "Harbour", true) &&
            returned.Find("shore", 3, "Kit", 0, 1).Single().Turn == current &&
            returned.Find("Harbour", 4, "Kit", 0, 1).Single().Turn == current &&
            !returned.Find("lights", 0, "", 0, 1).Any(),
            "paging back across an arrival retains the labels of seen words without revealing the next word");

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
        await CheckSavedNotesAsync(search, matched[1], current);
        Console.WriteLine("Passed passage search, original word offsets, chapter and viewpoint filters, and preview navigation.");
    }

    private static void CheckWholeWords(ReadingView view)
    {
        const string text = "Kitten ‘Kit’ Kit’s Kit2 Кит 𐐀Kit Kit\u0301 Kit_boat —KIT! 🐋Kit xred red\t  red. Hidden text";
        var search = new PassageSearch(view with
        {
            SourceSegments = [new([new(text, 0)], null, [])]
        }, 0, 13, true);
        var matches = search.Find("kit", 0, "", 0, 1, wholeWords: true).ToArray();
        Check.That(matches.Select(hit => hit.Start).SequenceEqual([1, 8, 9]) &&
            matches.All(hit => hit.End == hit.Start + 1 && text.Substring(hit.Character, hit.Words.Length) == hit.Words) &&
            search.Find("kit", 0, "", 0, 1).Count() == 9 &&
            search.Find("kit's", 0, "", 0, 1, wholeWords: true).Single() is { Start: 2, Words: "Kit’s" },
            "whole words distinguish quotations, contractions, numbers, connectors, combining marks and supplementary letters");
        var phrase = search.Find("red red", 0, "", 0, 1, wholeWords: true).Single();
        Check.That(phrase is { Start: 11, End: 13, Words: "red\t  red", After: "." } &&
            phrase.Character == text.IndexOf("red\t", StringComparison.Ordinal) &&
            !search.Find("hidden", 0, "", 0, 1, wholeWords: true).Any(),
            "an overlapping valid phrase keeps original spacing and offsets without revealing the rest of the passage");
    }

    private static async Task CheckSavedNotesAsync(PassageSearch search, PassageMatch hit, int current)
    {
        var saved = new PersonalMark(Guid.NewGuid(), 1, 2, 4, PersonalMarkKind.Location, "Pier", "After landing");
        Check.That(search.Describe(saved) is ({ Chapter: 2, Viewpoint: "Rae" }, "New quay", true) &&
            search.Describe(saved with { Start = 0, End = 2 }) is ({ Chapter: 1 }, "Old quay", true) &&
            search.Describe(saved with { Turn = 2, Start = 7, End = 8 }) is ({ Viewpoint: "Kit" }, "Kit", true) &&
            search.Describe(saved with { Turn = current, Start = 18, End = 21 }) is ({ Chapter: 4 }, "Bell", false) &&
            search.Describe(saved with { Turn = current, Start = 20, End = 22 }) is (null, "", false),
            "saved excerpts follow their actual chapter and role and withhold unseen words and labels");

        static string Selected(ReadingExcerpt excerpt, int start, int end) =>
            AnnotationText.Selection(excerpt, start, end) is { } span ? excerpt.Text[span] : "";
        var first = new ReadingExcerpt(1, 4, 8, "At  the\told quay.");
        var second = new ReadingExcerpt(1, 8, 11, "Two lamps dimmed.");
        Check.That(Selected(first, 5, 7) == "the\told" && Selected(first, 6, 9) == "old quay." &&
            Selected(second, 6, 9) == "Two" && Selected(second, 4, 8) == "" && Selected(first, 6, 6) == "",
            "only overlapping marked words are highlighted, preserving original spacing across paragraphs");

        var editor = new PersonalNoteEditor();
        editor.Reset(false);
        editor.Active.Body = "My draft";
        editor.Active.AnchorIndex = 1;
        editor.Begin(saved);
        editor.Active.Body = "Correction";
        Check.That(editor.Create([]) == saved with { Body = "Correction" }, "an edit preserves the saved anchor and identity");
        editor.Finish();
        editor.Annotate(hit);
        editor.Active.Body = "Remember the second occurrence";
        var mark = editor.Create([]);
        Check.That(mark.Id != saved.Id && mark.Turn == hit.Turn && mark.Start == hit.Start && mark.End == hit.End &&
            search.Describe(mark) is ({ Viewpoint: "Rae" }, var words, true) && words.StartsWith(hit.Words, StringComparison.Ordinal),
            "a search annotation uses the original words of the selected occurrence");
        editor.Finish();
        Check.That(editor.Create([first, second]) is { Start: 8, End: 11, Body: "My draft", Subject: "", Kind: PersonalMarkKind.Note },
            "returning from an edit or a search restores the original unsaved page draft");
        editor.Reset(true);
        Check.That(editor.Active is { Body.Length: 0, AnchorIndex: 0, Kind: PersonalMarkKind.Highlight } && editor.Target == null,
            "closing the notes dialog clears both drafts");

        var reads = new List<int>();
        Task<IReadOnlyList<PersonalMark>> Read(int offset)
        {
            reads.Add(offset);
            return Task.FromResult<IReadOnlyList<PersonalMark>>(offset > ReaderLibrary.MarksPerPage ? [] : [saved]);
        }
        var page = await SavedNotesPage.ReadAsync(ReaderLibrary.MarksPerPage, Read);
        Check.That(page.Offset == ReaderLibrary.MarksPerPage && reads.Count == 1, "editing keeps the current results page");
        reads.Clear();
        var fallback = await SavedNotesPage.ReadAsync(ReaderLibrary.MarksPerPage * 2, Read);
        Check.That(fallback.Offset == page.Offset && fallback.Marks.Single() == saved && reads.Count == 2,
            "removing the only match on a page goes back one page with one bounded extra read");
        Console.WriteLine("Passed private note attribution, exact highlights, isolated drafts, search annotations and paging.");
    }
}
