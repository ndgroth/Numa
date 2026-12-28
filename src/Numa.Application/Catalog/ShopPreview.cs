using System.Text.Json;
using System.Text.Json.Serialization;

namespace Numa.Web.Services;

// Only publicly listed interior photos may be displayed outside a book.
public sealed record BookBackdrop(string Id, string Title, string[] Photos, string? LibraryId = null,
    IReadOnlyDictionary<string, string>? Videos = null)
{
    public static IEnumerable<BookBackdrop> From(IEnumerable<BookCard> listings, IReadOnlyList<ShopPreview>? previews = null)
    {
        var linked = previews?.Where(p => p.LibraryId != null).ToDictionary(p => p.Id, p => p.LibraryId);
        foreach (var book in listings)
        {
            if (book.Private) continue;
            var photos = book.Teasers.Select(frame => frame.ImageUrl)
                .Where(url => !string.IsNullOrWhiteSpace(url) && url != book.CoverUrl)
                .Distinct(StringComparer.Ordinal).Take(ShopPreviewPackage.MaxScenes).ToArray();
            if (photos.Length == 0) continue;
            var videos = book.Teasers.Where(frame => frame.VideoUrl != null && photos.Contains(frame.ImageUrl))
                .DistinctBy(frame => frame.ImageUrl).ToDictionary(frame => frame.ImageUrl, frame => frame.VideoUrl!);
            yield return new(book.Id, book.Title, photos, book.PreviewOnly ? linked?.GetValueOrDefault(book.Id) : null,
                videos.Count == 0 ? null : videos);
        }
    }
}

public sealed record ShopTeaserFrame(int Image, string Text, string? VideoSha256 = null);

// Public promotional copy only. A preview is never a BookEdition or an entitlement.
public sealed record ShopPreview(string Id, string Title, string Author, string Language, int Sections,
    string[] Genres, string Tagline, string Description, string Sample, string[]? Captions = null, string? LibraryId = null, ShopTeaserFrame[]? Teaser = null,
    int? PriceCents = null)
{
    public BookCard Card()
    {
        var path = $"/shop-art/{Id}/";
        return new(Id, Title, Author, Description, path + "0", "", [], Genres: Genres,
            CatalogueOnly: true, PriceCents: PriceCents, Tagline: Tagline)
        {
            PreviewOnly = true, SampleText = Sample, Language = Language, Sections = Sections,
            // Legacy registers can also contain a cover (zero) and repeat a
            // poster. Play each numbered scene once, with its own caption and clip.
            Teasers = Teaser?.Where(frame => frame.Image > 0).DistinctBy(frame => frame.Image)
                .OrderBy(frame => frame.Image)
                .Select(frame => new BookTeaser(frame.Text, path + frame.Image,
                frame.VideoSha256 is { } hash ? $"/shop-clips/{Id}/{frame.Image}/{hash}" : null)).ToArray()
                ?? Captions!.Select((caption, i) => new BookTeaser(caption, path + (i + 1))).ToArray()
        };
    }

    private bool ValidSequence(int version)
    {
        if (version == 1)
            return Teaser == null && Captions is { Length: 2 } && Captions.All(c => Text(c, 240));
        if (Captions != null || Teaser is not { Length: >= 3 and <= 8 } ||
            Teaser.Any(f => f == null || !Text(f.Text, 240) ||
                f.VideoSha256 != null && (version < 3 || !EditionTeaser.ValidHash(f.VideoSha256)))) return false;
        var numbers = Teaser.Select(f => f.Image).ToHashSet();
        return version == 2
            ? numbers.IsSubsetOf([0, 1, 2, 3]) && numbers.IsSupersetOf([1, 2, 3])
            : numbers.SetEquals(Enumerable.Range(1, ShopPreviewPackage.SceneCount(version)));
    }

    private static bool Text(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Length <= max;

    internal void Validate(int version)
    {
        static bool Key(string? value) => Text(value, 80) && value!.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
        if (PriceCents is <= 0 || !Key(Id) || LibraryId != null && (!Key(LibraryId) || Id == LibraryId) ||
            !Text(Title, 180) || !Text(Author, 120) || !Text(Language, 40) || Sections is < 1 or > 100000 ||
            Genres is not { Length: > 0 and <= 8 } || Genres.Any(g => !Text(g, 50)) ||
            !Text(Tagline, 240) || !Text(Description, 1200) || !Text(Sample, 2000) ||
            !ValidSequence(version))
            throw new InvalidDataException("Invalid shop preview metadata.");
    }
}

public sealed record ShopPreviewPackage(int Version, ShopPreview[] Books)
{
    public const int MaxScenes = 8;
    public static int SceneCount(int version) => version switch
    {
        1 => 2,
        2 => 3,
        3 => MaxScenes,
        _ => throw new InvalidDataException("Unknown shop preview version.")
    };

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    public static ShopPreviewPackage Parse(ReadOnlySpan<byte> json)
    {
        var package = JsonSerializer.Deserialize<ShopPreviewPackage>(json, Options);
        if (package is not { Books.Length: > 0 and <= 64 } ||
            package.Books.Any(b => b is null) || package.Books.DistinctBy(b => b.Id).Count() != package.Books.Length)
            throw new InvalidDataException("Expected one to 64 distinct shop previews.");
        _ = SceneCount(package.Version);
        foreach (var book in package.Books) book.Validate(package.Version);
        return package;
    }

    public static IReadOnlyList<BookCard> Merge(IReadOnlyList<BookCard> published, IReadOnlyList<ShopPreview> previews)
    {
        if (previews.Count == 0) return published;
        var ids = published.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var visible = previews.Where(p => !ids.Contains(p.Id)).ToArray();
        var linked = visible.Select(p => p.LibraryId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return [.. visible.Select(p => p.Card()), .. published.Where(b => !linked.Contains(b.Id))];
    }
}
