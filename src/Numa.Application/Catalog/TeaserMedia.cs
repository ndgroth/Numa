using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Web.Services;

// The portable package follows a book across builds. Only the database manifest
// is bound to the final edition and reading digest.
public sealed record TeaserSequence(int Version, string BookId, EditionTeaser.Frame[] Frames)
{
    public const string DirectoryName = "teasers";
    public const string Manifest = "sequence.json";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TeaserIntro? Intro { get; init; }

    private void Validate(string id)
    {
        if (Version is not (1 or 2) || Version == 1 && Intro != null || string.IsNullOrWhiteSpace(BookId) || BookId != id)
            throw new InvalidDataException("Invalid teaser sequence version or book ID.");
        EditionTeaser.ValidateFrames(Frames);
        Intro?.Validate();
    }

    public EditionTeaser Bind(string id, string edition, string digest)
    {
        Validate(id);
        var version = Intro != null ? 3 : Frames.Length == ShopPreviewPackage.MaxScenes ? 1 : 2;
        return new(version, id, edition, digest, Frames) { Intro = Intro };
    }

    public static TeaserSequence? Read(string folder)
    {
        var path = Path.Combine(StoryPackage.ContentDirectory(folder, DirectoryName), Manifest);
        if (!File.Exists(path)) return null;
        var sequence = JsonSerializer.Deserialize<TeaserSequence>(
            TeaserMedia.Read(path, TeaserMedia.ManifestLimit), EditionTeaser.Options)
            ?? throw new InvalidDataException("Missing teaser sequence.");
        sequence.Validate(sequence.BookId);
        return sequence;
    }

    public async Task WriteManifestAsync(string folder, CancellationToken token)
    {
        Validate(BookId);
        var directory = Directory.CreateDirectory(StoryPackage.ContentDirectory(folder, DirectoryName));
        await using var file = new FileStream(Path.Combine(directory.FullName, Manifest), FileMode.CreateNew, FileAccess.Write);
        await JsonSerializer.SerializeAsync(file, this, EditionTeaser.Options, token);
    }

    public static async Task CopyAsync(string source, string destination, string bookId, CancellationToken token)
    {
        if (Read(source) is not { } sequence) return;
        sequence.Validate(bookId);
        var target = Directory.CreateDirectory(StoryPackage.ContentDirectory(destination, DirectoryName));
        var origin = StoryPackage.ContentDirectory(source, DirectoryName);
        foreach (var (name, hash) in TeaserMedia.Files(sequence.Frames, sequence.Intro))
        {
            var bytes = await TeaserMedia.ReadAsync(Path.Combine(origin, name), TeaserMedia.Limit(name), token);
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
        var source = StoryPackage.ContentDirectory(folder, DirectoryName);
        foreach (var (name, hash) in TeaserMedia.Files(teaser.Frames, teaser.Intro))
        {
            var bytes = TeaserMedia.Read(Path.Combine(source, name), TeaserMedia.Limit(name));
            TeaserMedia.Check(bytes, hash, name);
        }
        return teaser;
    }
}

public static class TeaserMedia
{
    public const int PhotoLimit = 4 * 1024 * 1024;
    public const int ManifestLimit = 32768;

    public static IEnumerable<(string Name, string Hash)> Files(EditionTeaser.Frame[] frames, TeaserIntro? intro = null)
    {
        foreach (var frame in frames)
        {
            yield return ($"scene-{frame.Image}.jpg", frame.Sha256);
            if (frame.VideoSha256 is { } hash) yield return ($"scene-{frame.Image}.mp4", hash);
        }
        if (intro != null)
            foreach (var track in intro.Files()) yield return track;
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

    public static int Limit(string name) => name switch
    {
        TeaserIntro.Subtitles => TeaserIntro.SubtitleLimit,
        TeaserIntro.Voiceover or TeaserIntro.Score => BookPresentation.MediaLimit,
        _ => name.EndsWith(".mp4", StringComparison.Ordinal) ? BookPresentation.MediaLimit : PhotoLimit
    };

    public static void CheckPhoto(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 4 or > PhotoLimit || bytes[0] != 255 || bytes[1] != 216 ||
            bytes[2] != 255 || bytes[^2] != 255 || bytes[^1] != 217)
            throw new InvalidDataException("Expected a teaser JPEG up to 4 MiB.");
    }

    public static byte[] Check(byte[] bytes, string expected, string name)
    {
        var digest = SHA256.HashData(bytes);
        if (!EditionTeaser.ValidHash(expected) || !digest.AsSpan().SequenceEqual(Convert.FromHexString(expected)))
            throw new InvalidDataException($"Teaser file {name} has changed since review.");
        if (name == TeaserIntro.Subtitles) TeaserIntro.CheckSubtitles(bytes);
        else if (name is TeaserIntro.Voiceover or TeaserIntro.Score || name.EndsWith(".mp4", StringComparison.Ordinal))
        {
            using var stream = new MemoryStream(bytes, writable: false);
            BookPresentation.CheckMedia(stream, name is TeaserIntro.Voiceover or TeaserIntro.Score
                ? BookPresentation.Audio : BookPresentation.Movie);
        }
        else CheckPhoto(bytes);
        return digest;
    }
}
