using Numa.Web.Services;

namespace Numa.Checks;

internal static class PersonalNotesChecks
{
    internal static async Task RunAsync()
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var catalog = new BookCatalog(Program.Fixture("station"));
        var owner = await store.BookOwnerAsync("reader-a", "station-at-dawn");
        var reader = new ReaderLibrary(catalog, store, owner, writer, menus);
        var opening = await reader.StartAsync("station-at-dawn");
        var mark = new PersonalMark(Guid.NewGuid(), 0, 3, 7, PersonalMarkKind.Highlight, "", "");
        Check.That(AnnotationText.Quote(opening, mark, 0, 7) == "silent station through the" &&
            AnnotationText.Quote(opening, mark, 0, 5) == "silent station" &&
            AnnotationText.Quote(opening, mark, 0, 3) == "",
            "a word range can be recovered across page sizes without displaying unseen words");
        Check.That(!AnnotationText.Search(opening, 0, 7, "Chen", 0, 32).Any() &&
            AnnotationText.Search(opening, 0, 7, "SILENT station", 0, 32).Single().Text == "I watch the silent station through the",
            "search stops at the last displayed word even inside a paragraph");
        var openingSearch = new PassageSearch(opening, 0, 7, true);
        Check.That(openingSearch.Find("silent    station", opening.Chapter, opening.ViewpointName ?? "", 0, 32).Single()
            is { Start: 3, End: 5, Words: "silent station", After: " through the" },
            "the opening search lands on the named words without exposing the rest of the paragraph");
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.SaveMarkAsync(opening, mark, 0, 4, default),
            "a selection beyond the visible page cannot be saved");
        var current = await reader.CustomAsync(opening.Id, opening.Revision, "wait 1 minute", opening.SubmissionId);
        Check.That(AnnotationText.Quote(current, mark, 0, 0) == "silent station through the" &&
            !AnnotationText.Search(opening, 1, int.MaxValue, "station", 0, 32).Any(),
            "a later turn preserves the earlier anchor and an invalid source segment cannot expose text");
        var parent = Guid.NewGuid();
        var paths = ReadingPaths.Arrange(current.Id, [
            new(parent, null, null, 1, "Flight deck", "Listen", "At the console"),
            new(current.Id, parent, 1, 1, "Station", "Wait", "Try later")
        ]);
        Check.That(paths.Nodes[0].Name == "At the console" && paths.Nodes[1] is { Name: "Try later", SharedTurn: 1 } &&
            provider.Calls == 0, "private names keep their own path and never request generation");
    }
}
