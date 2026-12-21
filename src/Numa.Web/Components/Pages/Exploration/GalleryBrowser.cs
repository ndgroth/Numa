using System.Text.Json;
using Microsoft.JSInterop;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

internal sealed record GalleryBatch(bool Portraits, bool More, SeenPicture[] Items);
internal enum GalleryOrder { Newest, Reading }

// Each opening owns a separate list. Only the server's authorized projections
// supply labels and URLs. Browser offsets count raw marks, including duplicates.
internal sealed class GalleryBrowser(ReadingView view, int segment, string? mediaToken)
{
    private const int PageSize = 12;
    private readonly List<GalleryPicture> loaded = [];
    private readonly HashSet<(int Turn, string File, string? Person)> seen = [];
    private readonly HashSet<GalleryPicture> unavailable = [];
    private GalleryPicture[] matches = [];
    private (bool? Category, bool Append)? failed;
    private int offset;
    private bool closed;

    public bool Portraits { get; private set; }
    public bool More { get; private set; }
    public bool Loading { get; private set; }
    public bool Failed => failed.HasValue;
    public int Loaded => loaded.Count;
    public int Total => matches.Length;
    public int Page { get; private set; }
    public int Pages => Math.Max(1, (Total + PageSize - 1) / PageSize);
    public IEnumerable<GalleryPicture> Pictures => matches.Skip(Page * PageSize).Take(PageSize);
    public IReadOnlyList<int> Chapters { get; private set; } = [];
    public IReadOnlyList<string> People { get; private set; } = [];
    public int? Chapter { get; set; }
    public string Person { get; set; } = "";
    public string Query { get; set; } = "";
    public GalleryOrder Order { get; set; }
    private bool ReadingOrder => Order == GalleryOrder.Reading;
    public bool Filtered => Chapter.HasValue || Person.Length > 0 || !string.IsNullOrWhiteSpace(Query);

    public bool BelongsTo(ReadingView current, int part, string? token) =>
        !closed && ReferenceEquals(view, current) && part == segment && token == mediaToken;

    public void Close() => closed = true;
    public bool IsUnavailable(GalleryPicture picture) => unavailable.Contains(picture);
    public void ImageFailed(GalleryPicture picture) => unavailable.Add(picture);
    public void RetryImage(GalleryPicture picture) => unavailable.Remove(picture);
    public void Move(int page) => Page = Math.Clamp(page, 0, Pages - 1);

    public void ClearFilters()
    {
        Chapter = null;
        Query = Person = "";
        Filter();
    }

    public void Filter()
    {
        var terms = Query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var filtered = loaded.Where(p =>
            (Chapter is null || p.Chapter == Chapter) && (Person.Length == 0 || p.Person == Person) &&
            terms.All(term => PassageSearch.MatchSpans(p.Scene, term).Any() ||
                              p.Person is not null && PassageSearch.MatchSpans(p.Person, term).Any()));
        // Marks arrive newest first, including multiple sightings on one turn.
        matches = (ReadingOrder ? filtered.Reverse().OrderBy(p => p.Turn) :
            filtered.OrderByDescending(p => p.Turn)).ToArray();
        Page = 0;
    }

    public Task RetryAsync(IJSRuntime js) => failed is { } request
        ? LoadAsync(js, request.Category, request.Append) : Task.CompletedTask;

    public async Task LoadAsync(IJSRuntime js, bool? category, bool append = false)
    {
        if (closed || Loading || view.Artwork is null || append && (!More || category != Portraits)) return;
        failed = null;
        Loading = true;
        try
        {
            var batch = await js.InvokeAsync<GalleryBatch?>("numaIllustrations.seen",
                view.Id.ToString("N"), category, append ? offset : 0);
            if (closed) return;
            if (batch?.Items is not { Length: <= 18 } marks || batch.More && marks.Length == 0 ||
                category.HasValue && category != batch.Portraits ||
                marks.Any(m => m is null || (m.Kind != "scene") != batch.Portraits))
            {
                failed = (category, append);
                return;
            }
            Include(view.Artwork.Page(marks, segment, mediaToken), append);
            Portraits = batch.Portraits;
            More = batch.More;
            offset = (append ? offset : 0) + marks.Length;
        }
        catch (Exception ex) when (ex is JSDisconnectedException or JSException or OperationCanceledException or JsonException)
        {
            if (!closed) failed = (category, append);
        }
        finally { Loading = false; }
    }

    internal void Include(IReadOnlyList<GalleryPicture> pictures, bool append)
    {
        if (!append)
        {
            loaded.Clear();
            seen.Clear();
            unavailable.Clear();
            Chapter = null;
            Query = Person = "";
        }
        foreach (var picture in pictures)
        {
            // An actor and a speaker can refer to the same image with different
            // authorization parameters. A later appearance is still distinct.
            int query = picture.Url.IndexOf('?');
            var file = query < 0 ? picture.Url : picture.Url[..query];
            if (seen.Add((picture.Turn, file, picture.Person))) loaded.Add(picture);
        }
        Chapters = loaded.Select(p => p.Chapter).Distinct().Order().ToArray();
        People = loaded.Select(p => p.Person).OfType<string>().Distinct().Order().ToArray();
        var previousCount = Total;
        var previousPage = Page;
        Filter();
        if (append) Move(Total == previousCount ? previousPage : ReadingOrder ? 0 : previousCount / PageSize);
    }
}
