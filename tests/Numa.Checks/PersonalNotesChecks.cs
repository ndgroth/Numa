using Numa.Web.Services;

namespace Numa.Checks;

internal static class PersonalNotesChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        await store.GrantBookAsync("reader-a", "gold-rush", CancellationToken.None);
        var reader = new ReaderLibrary(catalog, store, new TestIdentity("reader-a", registered: true), writer, menus);
        var opening = await reader.StartAsync("gold-rush");
        var mark = new PersonalMark(Guid.NewGuid(), 0, 3, 7, PersonalMarkKind.Highlight, "", "");
        Check.That(AnnotationText.Quote(opening, mark, 0, 7) == "Max reached the house," &&
            AnnotationText.Quote(opening, mark, 0, 5) == "Max reached" &&
            AnnotationText.Quote(opening, mark, 0, 3) == "",
            "a word range can be recovered across page sizes without displaying unseen words");
        Check.That(!AnnotationText.Search(opening, 0, 7, "Reichs", 0, 32).Any() &&
            AnnotationText.Search(opening, 0, 7, "max REACHED", 0, 32).Single().Text == "By the time Max reached the house,",
            "search stops at the last displayed word even inside a paragraph");
        var openingSearch = new PassageSearch(opening, 0, 7, true);
        Check.That(openingSearch.Find("Max    reached", opening.Chapter, opening.ViewpointName ?? "", 0, 32).Single()
            is { Start: 3, End: 5, Words: "Max reached", After: " the house," },
            "the opening search lands on the named words without exposing the rest of the paragraph");
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.SaveMarkAsync(opening, mark, 0, 4, default),
            "a selection beyond the visible page cannot be saved");
        var source = await reader.StartAsync("gold-rush", "as-source-narrator");
        Check.That(source.SourceSegments.Count > 1 &&
            !AnnotationText.Search(source, 0, int.MaxValue, "the house eat you", 0, 1).Any() &&
            !new PassageSearch(source, 0, int.MaxValue, true).Find("the house eat you", 0, "", 0, 1).Any() &&
            AnnotationText.Search(source, source.SourceSegments.Count - 1, int.MaxValue, "the house eat you", 0, 1).Any() &&
            !AnnotationText.Read(source, 0, source.SourceSegments.Count, int.MaxValue).Any(),
            "source cuts and invalid segments do not reveal upcoming paragraphs");
        var current = opening;
        foreach (var action in new[] { "open-gate", "take-room", "learn-the-gate", "try-latch-yourself", "follow-graham-on-drive" })
            current = await reader.CustomAsync(current.Id, current.Revision, action);
        var turn = current.History.Count - 1;
        Check.That(current.History[^1].Text.Contains("stood inside the gate") &&
            !AnnotationText.Search(current, 0, int.MaxValue, "stood inside the gate", turn, 1).Any() &&
            AnnotationText.Quote(current, mark, 0, 0) == "Max reached the house," &&
            !AnnotationText.Search(current, 0, int.MaxValue, "the house eat you", turn, 1).Any(),
            "search uses visible display blocks, respects the requested turn batch and preserves earlier anchors");
        var parent = Guid.NewGuid();
        var paths = ReadingPaths.Arrange(current.Id, [
            new(parent, null, null, turn, "Garden", "Visit", "On the drive"),
            new(current.Id, parent, 1, turn, "Gate", "Learn", "Try it myself")
        ]);
        Check.That(paths.Nodes[0].Name == "On the drive" && paths.Nodes[1] is { Name: "Try it myself", SharedTurn: 5 } &&
            provider.Calls == 0, "private names keep their own path and never request generation");
    }
}
