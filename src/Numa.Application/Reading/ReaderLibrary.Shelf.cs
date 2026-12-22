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
}

public sealed partial class ReaderLibrary
{
    // Use the same public introductions as the opening picker. Do not start a reading.
    public IReadOnlyList<(string Name, string Role)> OpeningCast(BookCard card)
    {
        if (catalog.Find(new(card.Id, card.Edition)) is not { } edition ||
            edition.Book.FindScene("choose-viewpoint") is not { } picker) return [];
        return Numa.Core.PovChoices.ForOpening(edition.Book, picker)
            .Where(role => role.Person.Id != "source-narrator" && role.Action.To is { } id &&
                edition.Book.FindScene(id)?.Chapter is 0 or 1)
            .DistinctBy(role => role.Person.Name).Take(6)
            .Select(role => (role.Person.Name, edition.Introduction(role.Person).Role)).ToArray();
    }

    // Restrict the home preview to the opening segment of the current turn.
    // The reading media endpoint independently checks every image request.
    public async Task<IReadOnlyList<BookTeaser>> ReadingTeasersAsync(RunCard run, CancellationToken token)
    {
        if (run.IsDebug || run.IsPicker || run.Ended) return [];
        var window = await store.ReadWindowAsync(await OwnerAsync(), run.Id, null, 2, token);
        var save = window.Save;
        var edition = catalog.For(save);
        if (edition.Book.Id != run.BookId || edition.Book.Edition != run.Edition ||
            save.State.Revision != run.Turns) return [];
        var scene = edition.Scene(save.State.SceneId);
        if (scene.Interventions.Count > 0) return [];
        var slides = new List<BookTeaser>();
        void Add(string? file, string caption)
        {
            if (file != null && edition.AssetUrl(file, run.Id) is { } url &&
                slides.All(s => s.ImageUrl != url) && PassageLayout.AllowsArt(edition, save, file, null, 0))
                slides.Add(new(caption, url));
        }
        foreach (var slide in edition.Metadata.Presentation?.Slides ?? [])
        {
            if (slide.Public || slide.Chapter != null && slide.Chapter != scene.Chapter ||
                slide.Viewpoint != null && slide.Viewpoint != scene.ViewpointId) continue;
            if (slide.Image is null) slides.Add(new(slide.Text, edition.AssetUrl(edition.Book.Cover)!));
            else Add(slide.Image, slide.Text);
        }
        Add(PassageLayout.CurrentIllustration(edition, save), run.Preview ?? run.SceneTitle);
        if (run.Preview is { Length: > 0 } preview && slides.All(s => s.Text != preview))
            slides.Add(new(preview, edition.AssetUrl(edition.Book.Cover)!));
        foreach (var portrait in PassageLayout.Portraits(edition.Book, scene, save).Take(2))
            Add(portrait.File, portrait.Name);
        return slides;
    }

    public async Task<IReadOnlyList<RunCard>> RunsAsync()
    {
        var owner = await OwnerAsync();
        return store is IBookshelfStore shelf
            ? (await shelf.ShelfEntriesAsync(owner)).Select(entry => entry.Describe(catalog)).ToArray()
            : await store.ListAsync(owner);
    }
}
