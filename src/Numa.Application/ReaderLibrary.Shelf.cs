namespace Numa.Web.Services;

// Only the active snapshot is needed, including for readings with a sealed journal.
public sealed record ShelfEntry(RunCard Run, string Digest, string SceneId, string? Actor, string? Excerpt)
{
    public RunCard Describe(BookCatalog catalog)
    {
        if (Run.Edition is not { } edition || catalog.Find(new(Run.BookId, edition)) is not { } published ||
            published.Digest != Digest || published.Book.FindScene(SceneId) is not { } scene)
            return Run;
        if (Numa.Core.PovChoices.IsPicker(published.Book, scene)) return Run with { IsPicker = true };

        // A transition can start with words only the previous character knew.
        // A source intervention can stop before even the first sentence ends.
        // In either case leave the excerpt out, including on an older save.
        string? preview = null;
        if (scene.Interventions.Count == 0 && !string.IsNullOrWhiteSpace(Excerpt) &&
            (Actor == scene.ViewpointId || scene.Passage.StartsWith(Excerpt, StringComparison.Ordinal)))
        {
            var first = Excerpt.Split('\n', 2)[0].Trim();
            if (first.Length >= 180 && first.LastIndexOf(' ') is > 0 and var boundary)
                first = first[..boundary] + "…";
            if (first.Length > 0) preview = first;
        }
        return Run with
        {
            Viewpoint = scene.ViewpointName ?? Numa.Core.DialogueCast.Viewpoint(published.Book, scene)?.Name,
            Chapter = scene.Chapter,
            ChapterLabel = published.Metadata.ChapterLabel(scene.Chapter),
            TotalChapters = published.TotalChapters,
            Preview = preview
        };
    }
}

public interface IBookshelfStore
{
    Task<IReadOnlyList<ShelfEntry>> ShelfEntriesAsync(string owner);
    Task MarkOpenedAsync(string owner, Guid readingId);
    Task<IReadOnlyDictionary<string, string[]>> CollectionsAsync(string owner);
    Task SetCollectionAsync(string owner, string bookId, string name, bool include);
}

public sealed partial class ReaderLibrary
{
    public async Task<IReadOnlyList<RunCard>> RunsAsync()
    {
        var owner = await OwnerAsync();
        return store is IBookshelfStore shelf
            ? (await shelf.ShelfEntriesAsync(owner)).Select(entry => entry.Describe(catalog)).ToArray()
            : await store.ListAsync(owner);
    }

    public async Task<IReadOnlyDictionary<string, string[]>> CollectionsAsync() =>
        store is IBookshelfStore shelf ? await shelf.CollectionsAsync(await OwnerAsync()) : new Dictionary<string, string[]>();

    public async Task SetCollectionAsync(string bookId, string name, bool include)
    {
        name = name.Trim();
        if (name.Length is 0 or > 64 || name.Any(char.IsControl))
            throw new ArgumentException("Use a collection name between 1 and 64 characters.");
        if (store is not IBookshelfStore shelf || !(await BooksForReaderAsync()).Any(book => book.Id == bookId))
            throw new InvalidOperationException("This book is not on your shelf.");
        await shelf.SetCollectionAsync(await OwnerAsync(), bookId, name, include);
    }
}
