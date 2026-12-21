using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GalleryBrowserChecks
{
    internal static async Task RunAsync(ReadingView view, GalleryPicture opening)
    {
        CheckIndex();
        var mark = new SeenPicture(opening.Turn, "actor", 0);
        var gallery = new GalleryBrowser(view, 0, null);
        var js = new SeenPictures();
        await gallery.LoadAsync(js, null);
        Check.That(gallery.Failed && !gallery.Loading && gallery.Loaded == 0,
            "a failed browser lookup offers a retry without inventing gallery entries");

        js.Response = () => Task.FromResult(new GalleryBatch(true, true,
            [mark, mark, new(view.History.Count, "actor", 0), new(0, "actor", 0)]));
        await gallery.RetryAsync(js);
        Check.That(!gallery.Failed && gallery.More && gallery.Portraits && gallery.Pictures.Single() == opening &&
            gallery.Chapters.SequenceEqual([opening.Chapter]) && gallery.People.Single() == opening.Person,
            "the gallery only indexes a disclosed opening portrait, excluding picker and future entries");

        gallery.Query = opening.Person!;
        gallery.Filter();
        js.Response = () => throw new JSException("Interrupted");
        await gallery.LoadAsync(js, true, append: true);
        Check.That(gallery.Failed && gallery.Pictures.Single() == opening && gallery.Filtered,
            "an interrupted lookup retains the current view and search");
        js.Response = () => Task.FromResult(new GalleryBatch(true, false, [mark]));
        await gallery.RetryAsync(js);
        Check.That(!gallery.More && !gallery.Failed && gallery.Total == 1 && js.Offsets.SequenceEqual([0, 0, 4, 4]),
            "the retry resumes at the raw offset, including rejected and duplicate marks");

        var pending = new TaskCompletionSource<GalleryBatch>(TaskCreationOptions.RunContinuationsAsynchronously);
        js.Response = () => pending.Task;
        var change = gallery.LoadAsync(js, false);
        Check.That(gallery.Loading && gallery.BelongsTo(view, 0, null) &&
            !gallery.BelongsTo(view with { ViewpointId = "other" }, 0, null) &&
            !gallery.BelongsTo(view with { Id = Guid.NewGuid() }, 0, null) &&
            !gallery.BelongsTo(view, 1, null) && !gallery.BelongsTo(view, 0, "new"),
            "the gallery is scoped to the current reading, viewpoint and source segment");
        gallery.Close();
        pending.SetResult(new(false, false, []));
        await change;
        Check.That(!gallery.BelongsTo(view, 0, null) && gallery.Portraits && gallery.Pictures.Single() == opening,
            "a late lookup cannot replace the closed gallery");
        await RenderAsync(view, mark);
        Console.WriteLine("Passed illustration search, chapter filters, reading order, paging, retry and stale loads.");
    }

    private static async Task RenderAsync(ReadingView view, SeenPicture mark)
    {
        var js = new SeenPictures();
        await using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime>(js).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(ReaderGallery.View)] = view });
            var error = (await renderer.RenderComponentAsync<OpenGallery>(parameters)).ToHtmlString();
            Check.That(error.Contains("role=\"alert\"") && error.Contains("Retry loading") && !error.Contains("data-gallery-photo"),
                "a failed initial lookup renders a recoverable error without broken pictures");
            js.Response = () => Task.FromResult(new GalleryBatch(true, true, [mark, mark]));
            var html = (await renderer.RenderComponentAsync<OpenGallery>(parameters)).ToHtmlString();
            Check.That(html.Contains("Search scenes or characters") && html.Contains("All chapters") &&
                html.Contains("All characters") && html.Contains("Reading order") && html.Contains("Page 1 of 1") &&
                html.Contains("Load earlier appearances") && html.Split("data-gallery-photo").Length == 2,
                "the rendered gallery exposes filters, count, order and earlier batches alongside one authorized picture");
        });
    }

    private sealed class OpenGallery : ReaderGallery
    {
        protected override Task OnInitializedAsync() => Open();
    }

    private static void CheckIndex()
    {
        var view = new ReadingView(Guid.NewGuid(), 30, "tide", "Tide", "Pier", "Inlet", 3, 41,
            null, false, [], [], [], [], [], []);
        var gallery = new GalleryBrowser(view, 0, null);
        var pictures = Enumerable.Range(1, 30).Reverse().Select(turn => new GalleryPicture(turn,
            (turn - 1) / 10 + 1, turn % 2 == 0 ? "Pilot’s cabin" : "The inlet",
            turn % 3 == 0 ? "Lin" : "Rae", "/art/" + (turn % 3 == 0 ? "lin" : "rae") + "?turn=" + turn)).ToArray();
        gallery.Include(pictures[..18], append: false);
        gallery.Include([pictures[17] with { Url = "/art/rae?source=other" }, ..pictures[18..]], append: true);
        Check.That(gallery.Total == 30 && gallery.Pages == 3 && gallery.Page == 1 &&
            gallery.Chapters.SequenceEqual([1, 2, 3]) && gallery.People.Count == 2,
            "the same portrait on one turn appears only once across batches, retaining later appearances");
        var displayed = new List<GalleryPicture>();
        for (int i = 0; i < gallery.Pages; i++)
        {
            gallery.Move(i);
            Check.That(gallery.Pictures.Count() <= 12, "one bounded gallery page");
            displayed.AddRange(gallery.Pictures);
        }
        Check.That(displayed.SequenceEqual(pictures), "newest first gives each loaded picture once");
        gallery.Include(pictures[..18].Select(p => p with { Person = null }).ToArray(), append: false);
        Check.That(gallery.Page == 0 && gallery.Total == 18 && gallery.People.Count == 0 &&
            gallery.Pictures.First().Turn == 30, "changing category resets pagination and removes names from the previous tab");
        gallery.Include(pictures[..18], append: false);
        gallery.Include(pictures[18..], append: true);
        gallery.Chapter = 2;
        gallery.Query = " Lin   PILOT'S ";
        gallery.Filter();
        Check.That(gallery.Page == 0 && gallery.Pictures.Select(p => p.Turn).SequenceEqual([18, 12]),
            "chapter, name and scene filters combine across typography and whitespace");
        gallery.Person = "Rae";
        gallery.Filter();
        Check.That(gallery.Total == 0 && gallery.Pages == 1 && gallery.Filtered, "a conflicting filter shows an empty page");
        gallery.Order = GalleryOrder.Reading;
        gallery.ClearFilters();
        var first = gallery.Pictures.First();
        gallery.ImageFailed(first);
        Check.That(!gallery.Filtered && first.Turn == 1 && gallery.IsUnavailable(first) &&
            !gallery.IsUnavailable(gallery.Pictures.Last()), "reading order starts at the oldest picture and errors are per image");
        gallery.RetryImage(first);
        Check.That(!gallery.IsUnavailable(first) && gallery.Pictures.First() == first,
            "retry restores the same authorized image without moving the reader");
    }

    private sealed class SeenPictures : IJSRuntime
    {
        public List<int> Offsets { get; } = [];
        public Func<Task<GalleryBatch>> Response { get; set; } = () => throw new JSException("Unavailable");

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) =>
            SeenAsync<T>(this, identifier, args);

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return SeenAsync<T>(this, identifier, args);
        }
    }

    private static async ValueTask<T> SeenAsync<T>(SeenPictures js, string identifier, object?[]? args)
    {
        Check.That(identifier == "numaIllustrations.seen", "only query the browser's list of viewed images");
        js.Offsets.Add((int)args![2]!);
        return (T)(object)await js.Response();
    }
}
