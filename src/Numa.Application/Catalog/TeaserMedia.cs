using System.Security.Cryptography;
using System.Text.Json;

namespace Numa.Web.Services;

// The portable package follows a book across builds. Only the database manifest
// is bound to the final edition and reading digest.
public sealed record TeaserSequence(int Version, string BookId, EditionTeaser.Frame[] Frames)
{
    public const string DirectoryName = "teasers";
    public const string Manifest = "sequence.json";

    private void Validate(string id)
    {
        if (Version != 1 || string.IsNullOrWhiteSpace(BookId) || BookId != id)
            throw new InvalidDataException("Invalid teaser sequence version or book ID.");
        EditionTeaser.ValidateFrames(Frames);
    }

    public EditionTeaser Bind(string id, string edition, string digest)
    {
        Validate(id);
        return new(Frames.Length == ShopPreviewPackage.MaxScenes ? 1 : 2, id, edition, digest, Frames);
    }

    public static TeaserSequence? Read(string folder)
    {
        var path = Path.Combine(folder, DirectoryName, Manifest);
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<TeaserSequence>(
            TeaserMedia.Read(path, TeaserMedia.ManifestLimit), EditionTeaser.Options)
            ?? throw new InvalidDataException("Missing teaser sequence.");
    }

    public async Task WriteManifestAsync(string folder, CancellationToken token)
    {
        var directory = Directory.CreateDirectory(Path.Combine(folder, DirectoryName));
        await using var file = new FileStream(Path.Combine(directory.FullName, Manifest), FileMode.CreateNew, FileAccess.Write);
        await JsonSerializer.SerializeAsync(file, this, EditionTeaser.Options, token);
    }

    public static async Task CopyAsync(string source, string destination, string bookId, CancellationToken token)
    {
        if (Read(source) is not { } sequence) return;
        sequence.Validate(bookId);
        var target = Directory.CreateDirectory(Path.Combine(destination, DirectoryName));
        foreach (var (name, hash) in TeaserMedia.Files(sequence.Frames))
        {
            var bytes = await TeaserMedia.ReadAsync(Path.Combine(source, DirectoryName, name), TeaserMedia.Limit(name), token);
            TeaserMedia.Check(bytes, hash, name);
            await using var file = new FileStream(Path.Combine(target.FullName, name), FileMode.CreateNew, FileAccess.Write);
            await file.WriteAsync(bytes, token);
        }
        await sequence.WriteManifestAsync(destination, token);
    }

    internal static EditionTeaser? Load(string folder, string id, string edition, string digest, bool unlisted)
    {
        if (Read(folder) is not { } sequence) return null;
        if (unlisted) throw new InvalidDataException("An unlisted edition cannot advertise public teasers.");
        var teaser = sequence.Bind(id, edition, digest);
        foreach (var (name, hash) in TeaserMedia.Files(teaser.Frames))
        {
            var bytes = TeaserMedia.Read(Path.Combine(folder, DirectoryName, name), TeaserMedia.Limit(name));
            TeaserMedia.Check(bytes, hash, name);
        }
        return teaser;
    }
}

public static class TeaserMedia
{
    public const int PhotoLimit = 4 * 1024 * 1024;
    public const int ManifestLimit = 32768;

    public static IEnumerable<(string Name, string Hash)> Files(EditionTeaser.Frame[] frames)
    {
        foreach (var frame in frames)
        {
            yield return ($"scene-{frame.Image}.jpg", frame.Sha256);
            if (frame.VideoSha256 is { } hash) yield return ($"scene-{frame.Image}.mp4", hash);
        }
    }

    private static FileInfo Inspect(string path, int limit)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length < 4 || file.Length > limit ||
            file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            file.Directory!.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException($"Missing or invalid preview file {file.Name}.");
        return file;
    }

    internal static byte[] Read(string path, int limit)
    {
        var file = Inspect(path, limit);
        using var stream = file.OpenRead();
        var bytes = new byte[file.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public static async Task<byte[]> ReadAsync(string path, int limit, CancellationToken token)
    {
        var file = Inspect(path, limit);
        await using var stream = file.OpenRead();
        var bytes = new byte[file.Length];
        await stream.ReadExactlyAsync(bytes, token);
        return bytes;
    }

    public static int Limit(string name) =>
        name.EndsWith(".mp4", StringComparison.Ordinal) ? BookPresentation.MediaLimit : PhotoLimit;

    public static void CheckPhoto(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 4 or > PhotoLimit || bytes[0] != 255 || bytes[1] != 216 ||
            bytes[2] != 255 || bytes[^2] != 255 || bytes[^1] != 217)
            throw new InvalidDataException("Expected a teaser JPEG up to 4 MiB.");
    }

    private static void CheckVideo(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        BookPresentation.CheckMedia(stream, BookPresentation.Movie);
    }

    public static byte[] Check(byte[] bytes, string expected, string name)
    {
        var digest = SHA256.HashData(bytes);
        if (!EditionTeaser.ValidHash(expected) || !digest.AsSpan().SequenceEqual(Convert.FromHexString(expected)))
            throw new InvalidDataException($"Teaser file {name} has changed since review.");
        if (name.EndsWith(".mp4", StringComparison.Ordinal)) CheckVideo(bytes);
        else CheckPhoto(bytes);
        return digest;
    }
}
