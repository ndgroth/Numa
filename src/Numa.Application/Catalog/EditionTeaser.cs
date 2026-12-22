using System.Text.Json;
using System.Text.Json.Serialization;

namespace Numa.Web.Services;

// Public promotional stills belong to an exact edition, outside its reading digest.
public sealed record EditionTeaser(int Version, string BookId, string Edition, string Digest, EditionTeaser.Frame[] Frames)
{
    public sealed record Frame(int Image, string Text, string Sha256, string? VideoSha256 = null);
    internal static bool ValidHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    public static EditionTeaser Parse(byte[] bytes)
    {
        var teaser = JsonSerializer.Deserialize<EditionTeaser>(bytes, Options);
        if (teaser is not { Version: 1, BookId.Length: > 0 and <= 128, Frames.Length: ShopPreviewPackage.MaxScenes } ||
            !System.Version.TryParse(teaser.Edition, out _) || !ValidHash(teaser.Digest) ||
            teaser.Frames.Any(f => f == null || f.Image is < 1 or > ShopPreviewPackage.MaxScenes ||
                string.IsNullOrWhiteSpace(f.Text) || f.Text.Length > 240 || !ValidHash(f.Sha256) ||
                f.VideoSha256 != null && !ValidHash(f.VideoSha256)) ||
            teaser.Frames.DistinctBy(f => f.Image).Count() != teaser.Frames.Length)
            throw new InvalidDataException("Expected a version 1 edition teaser with eight distinct numbered scenes and checksums.");
        return teaser;
    }

    public IReadOnlyList<BookTeaser> For(string id, string edition, string digest)
    {
        if (BookId != id || Edition != edition || !Digest.Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The teaser does not match the published edition.");
        var path = $"/edition-teasers/{Uri.EscapeDataString(id)}/{Uri.EscapeDataString(edition)}";
        return Frames.Select(f => new BookTeaser(f.Text, $"{path}/{f.Image}/{f.Sha256}",
            f.VideoSha256 is { } hash ? $"{path}/{f.Image}/{hash}.mp4" : null)).ToArray();
    }
}
