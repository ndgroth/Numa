using System.Text.Json;
using System.Text.Json.Serialization;

namespace Numa.Web.Services;

// Public promos belong to an exact edition, outside its reading digest.
public sealed record EditionTeaser(int Version, string BookId, string Edition, string Digest, EditionTeaser.Frame[] Frames)
{
    // Omit absent tracks so fingerprints for already reviewed editions stay stable.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TeaserIntro? Intro { get; init; }

    public TeaserSequence ToSequence() => new(Intro == null ? 1 : 2, BookId, Frames) { Intro = Intro };

    public sealed record Frame(int Image, string Text, string Sha256, string? VideoSha256 = null);
    internal static bool ValidHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    public static EditionTeaser Parse(byte[] bytes)
    {
        var teaser = JsonSerializer.Deserialize<EditionTeaser>(bytes, Options);
        if (teaser is not { Version: 1 or 2 or 3, BookId.Length: > 0 and <= 128 } ||
            (teaser.Version == 3) != (teaser.Intro != null) ||
            teaser.Version == 1 && teaser.Frames?.Length != ShopPreviewPackage.MaxScenes ||
            !System.Version.TryParse(teaser.Edition, out _) || !ValidHash(teaser.Digest))
            throw new InvalidDataException("Invalid edition teaser version or identity.");
        ValidateFrames(teaser.Frames);
        teaser.Intro?.Validate();
        return teaser;
    }

    public static void ValidateFrames(Frame[] frames)
    {
        if (frames is not { Length: >= 1 and <= ShopPreviewPackage.MaxScenes } ||
            frames.Any(f => f == null || f.Image is < 1 or > ShopPreviewPackage.MaxScenes ||
                string.IsNullOrWhiteSpace(f.Text) || f.Text.Length > 240 || !ValidHash(f.Sha256) ||
                f.VideoSha256 != null && !ValidHash(f.VideoSha256)) ||
            frames.DistinctBy(f => f.Image).Count() != frames.Length)
            throw new InvalidDataException("Expected one to eight distinct numbered teaser scenes with captions and checksums.");
    }

    public IReadOnlyList<BookTeaser> For(string id, string edition, string digest)
    {
        if (BookId != id || Edition != edition || !Digest.Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The teaser does not match the published edition.");
        var path = $"/edition-teasers/{Uri.EscapeDataString(id)}/{Uri.EscapeDataString(edition)}";
        // Keep the reviewed register intact. Playback follows the scene numbers.
        return Frames.OrderBy(f => f.Image).Select((f, index) => new BookTeaser(f.Text, $"{path}/{f.Image}/{f.Sha256}",
            f.VideoSha256 is { } hash ? $"{path}/{f.Image}/{hash}.mp4" : null)
        {
            Intro = index == 0 ? Intro?.Media(path) : null
        }).ToArray();
    }
}
