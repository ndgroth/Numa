using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record ArtworkPlacement(string File, int? Chapter, string? Viewpoint, string? Scene, string? Reason)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? IntendedSceneIds { get; init; }

    // Reports are reopened from JSON before checking a sound-only edit.
    // Compare the actual target sequence even when the containers differ.
    public bool Equals(ArtworkPlacement? other) => other!=null &&
        (File,Chapter,Viewpoint,Scene,Reason)==(other.File,other.Chapter,other.Viewpoint,other.Scene,other.Reason) &&
        (IntendedSceneIds==null ? other.IntendedSceneIds==null :
            other.IntendedSceneIds!=null && IntendedSceneIds.SequenceEqual(other.IntendedSceneIds,StringComparer.Ordinal));

    public override int GetHashCode()
    {
        var hash=new HashCode();
        hash.Add((File,Chapter,Viewpoint,Scene,Reason));
        foreach (var id in IntendedSceneIds ?? []) hash.Add(id,StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    [JsonIgnore]
    public string TargetLabel
    {
        get
        {
            if (IntendedSceneIds is not { Count: > 0 } ids) return Viewpoint ?? "Complete book";
            var scenes = ids.Count == 1 ? $"Scene {ids[0]}" : $"Scenes {string.Join(", ", ids)}";
            return Viewpoint == null ? scenes : $"{Viewpoint} · {scenes}";
        }
    }
}

// Uploaded artwork never participates in model prompts. Only an unambiguous placement in
// the approved chapter and viewpoint can expose an inset to a reader.
public static partial class ApprovedArtwork
{
    public const string InputName = PersonalUploadInput.ApprovedArtwork;
    public const long MaximumUploadBytes = 320L * 1024 * 1024;
    internal const long MaximumUploadMiB = MaximumUploadBytes / (1024 * 1024);
    internal const int MaximumImageBytes = 12 * 1024 * 1024;
    internal const int MaximumPlacements = 4000;
    private const int ManifestLimit = 1024 * 1024;
    private sealed record Manifest(int Version, IReadOnlyList<Picture> Pictures);
    internal sealed record Picture(string File, string? Sha256 = null, int? Chapter = null, string? Viewpoint = null,
        string? AfterText = null, string? Alt = null, string? Side = null, IReadOnlyList<string>? SceneIds = null);

    internal static bool ValidImageName(string name) => Filename().IsMatch(name);

    internal static async Task StageAsync(IFormFile file, string project, CancellationToken token)
    {
        if (file.Length is <= 0 or > MaximumUploadBytes ||
            !Path.GetExtension(file.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Choose an artwork ZIP up to {MaximumUploadMiB} MiB.");
        var target = Path.Combine(project, InputName);
        var temporary = target + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                await file.CopyToAsync(output, token);
            await ValidateAsync(temporary, token);
            File.Move(temporary, target, overwrite: true);
        }
        catch (JsonException ex) { throw new InvalidDataException("The artwork manifest is invalid.", ex); }
        finally { File.Delete(temporary); }
    }

    internal static async Task ValidateAsync(string path, CancellationToken token)
    {
        using var archive = ZipFile.OpenRead(path);
        var (manifest, entries) = await OpenAsync(archive, token);
        foreach (var picture in manifest.Pictures.DistinctBy(p => p.File, StringComparer.OrdinalIgnoreCase))
        {
            var bytes = await ImageAsync(entries[picture.File], picture, token);
            var type = Path.GetExtension(picture.File).Equals(".png", StringComparison.OrdinalIgnoreCase)
                ? "image/png" : "image/jpeg";
            OpenRouterImages.ValidateReference(bytes, type);
        }
    }

    internal static async Task<IReadOnlyList<ArtworkPlacement>> ApplyAsync(string input, string edition, CancellationToken token)
    {
        using var archive = ZipFile.OpenRead(input);
        var (manifest, entries) = await OpenAsync(archive, token);
        var bookPath = Path.Combine(edition, "book.json");
        var book = JsonNode.Parse(await File.ReadAllTextAsync(bookPath, token))!.AsObject();
        var characters = book["characters"]!.AsArray().ToDictionary(person => Field(person!, "id"), person => Field(person!, "name"));
        var chapters = book["scenes"]!.AsArray().Where(scene => Field(scene!, "id") != "choose-viewpoint")
            .ToLookup(scene => scene!["chapter"]!.GetValue<int>());
        var results = new List<ArtworkPlacement>(manifest.Pictures.Count);
        var copied = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var picture in manifest.Pictures)
        {
            var name = "approved-" + picture.File;
            string? placed = null, reason = null;
            if (picture.Chapter is not int chapter)
            {
                book["cover"] = name;
                placed = "cover";
            }
            else
            {
                var candidates = chapters[chapter].Where(scene => SceneMatches(scene!, picture, characters) &&
                    (picture.AfterText is not null || scene!["ending"]?.GetValue<bool>() != true));
                var matches = candidates.SelectMany(scene => picture.AfterText is null ? [(Scene: scene!, Anchor: "")] :
                    Anchors(Field(scene!, "passage"), picture.AfterText).Select(anchor => (Scene: scene!, Anchor: anchor)))
                    .Take(2).ToArray();
                if (matches.Length != 1)
                    reason = matches.Length == 0 ? "No matching passage in the specified viewpoint." : "More than one scene matches in the specified viewpoint.";
                else
                {
                    var (scene, anchor) = matches[0];
                    if (picture.AfterText is null) scene["image"] = name;
                    else
                    {
                        var insets = scene["insets"]?.AsArray() ?? new JsonArray();
                        if (insets.Count >= 32 || insets.Any(item => Field(item!, "file").Equals(name, StringComparison.OrdinalIgnoreCase)))
                            reason = "The scene already has this image or reached the inset limit.";
                        else
                        {
                            var hash = await CopyAsync(picture, name);
                            insets.Add(JsonSerializer.SerializeToNode(new { file = name, sha256 = hash,
                                afterText = anchor, alt = picture.Alt, side = picture.Side ?? "right" }));
                            if (scene["insets"] is null) scene["insets"] = insets;
                            book["formatVersion"] = Math.Max(19, book["formatVersion"]!.GetValue<int>());
                        }
                    }
                    if (reason is null) placed = Field(scene, "id");
                }
            }
            if (placed is not null) await CopyAsync(picture, name);
            results.Add(new(picture.File, picture.Chapter, picture.Viewpoint, placed, reason)
            {
                IntendedSceneIds = placed == null ? picture.SceneIds : null
            });
        }
        await File.WriteAllTextAsync(bookPath, book.ToJsonString(StudioWorkspace.Json), token);
        return results;

        async Task<string> CopyAsync(Picture picture, string name)
        {
            if (copied.TryGetValue(name, out var existing)) return existing;
            var bytes = await ImageAsync(entries[picture.File], picture, token);
            await File.WriteAllBytesAsync(Path.Combine(edition, "assets", name), bytes, token);
            var digest = Convert.ToHexString(SHA256.HashData(bytes));
            copied.Add(name, digest);
            return digest;
        }
    }

    private static string Field(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static bool SceneMatches(JsonNode scene, Picture picture, IReadOnlyDictionary<string,string> characters)
    {
        // A shared chapter number is insufficient approval for an alternate.
        if (scene["historyScope"] != null && picture.SceneIds is not { Count:>0 }) return false;
        if (picture.SceneIds is { Count: > 0 } ids && !ids.Contains(Field(scene, "id"), StringComparer.Ordinal))
            return false;
        var active = Field(scene, "viewpointId");
        return picture.Viewpoint is not { } requested ? picture.SceneIds is { Count: > 0 } || active == FullBookCompiler.BaselineId
            : requested.Equals(active, StringComparison.OrdinalIgnoreCase) ||
            requested.Equals(characters.GetValueOrDefault(active), StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Anchors(string passage, string anchor)
    {
        // PDF extraction can represent an authored hyphen as a soft hyphen.
        var pattern = string.Join(@"\s+", Space().Split(anchor.Trim()).Select(word =>
            string.Join(@"[-\u00AD]", word.Split('-', '\u00AD').Select(Regex.Escape))));
        var occurrences = Regex.Matches(passage, pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
        return occurrences.Take(2).Where(match => match.Length <= 512).Select(match => match.Value);
    }

    private static async Task<(Manifest Manifest, Dictionary<string, ZipArchiveEntry> Entries)> OpenAsync(ZipArchive archive, CancellationToken token)
    {
        if (archive.Entries.Count > 1500) throw new InvalidDataException("The artwork ZIP contains too many files.");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
            if (entry.FullName != entry.Name || !entries.TryAdd(entry.FullName, entry))
                throw new InvalidDataException("Put the artwork manifest and images directly in the ZIP with unique filenames.");
        var hasManifest = entries.TryGetValue("artwork.json", out var metadata);
        Manifest? manifest;
        if (metadata is not null)
        {
            if (metadata.Length is <= 0 or > ManifestLimit) throw new InvalidDataException("The artwork manifest is too large.");
            await using var manifestStream = metadata.Open();
            var bytes = new byte[checked((int)metadata.Length)];
            await manifestStream.ReadExactlyAsync(bytes, token);
            if (manifestStream.ReadByte() != -1) throw new InvalidDataException("The artwork manifest size differs from its ZIP entry.");
            manifest = JsonSerializer.Deserialize<Manifest>(bytes, StudioWorkspace.Json);
        }
        else manifest = new Manifest(1, entries.Keys.Select(FromFilename).ToArray());
        if (manifest is not { Version: 1, Pictures.Count: > 0 and <= MaximumPlacements })
            throw new InvalidDataException("Use artwork manifest version 1 with 1 to 4,000 placements.");
        int covers = 0;
        long expanded = 0;
        var assets = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var plates = new HashSet<(int, string)>();
        foreach (var picture in manifest.Pictures)
        {
            if (picture is null || !ValidImageName(picture.File) || picture.Sha256 is not null && !Digest().IsMatch(picture.Sha256) ||
                !entries.TryGetValue(picture.File, out var image) || image.FullName != picture.File || image.Length is <= 0 or > MaximumImageBytes ||
                picture.Chapter is <= 0 or > 5000 || picture.Viewpoint is { Length: > 160 } ||
                picture.Viewpoint is not null && string.IsNullOrWhiteSpace(picture.Viewpoint) ||
                picture.SceneIds is not null && (picture.Chapter is null || picture.AfterText is null ||
                    picture.SceneIds.Count is 0 or > 16 || picture.SceneIds.Any(id => !StudioSource.Short(id, 160))) ||
                picture.AfterText is not null && (picture.AfterText.Length > 512 || string.IsNullOrWhiteSpace(picture.AfterText) ||
                    string.IsNullOrWhiteSpace(picture.Alt) || picture.Alt.Length > 500 ||
                    picture.Side is not null && !PassageInset.IsValidSide(picture.Side)))
                throw new InvalidDataException("An artwork entry has an invalid image, chapter, viewpoint or anchor.");
            if (picture.Chapter is not int chapter)
            {
                if (++covers > 1 || picture.Viewpoint is not null || picture.AfterText is not null)
                    throw new InvalidDataException("Only one cover can omit the chapter, viewpoint and text anchor.");
            }
            else if (picture.AfterText is null && !plates.Add((chapter, picture.Viewpoint?.ToUpperInvariant() ?? "")))
                throw new InvalidDataException("Supply at most one chapter plate per viewpoint.");
            if (assets.TryAdd(picture.File, picture.Sha256)) expanded += image.Length;
            else if (!string.Equals(picture.Sha256, assets[picture.File], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("An image has conflicting checksums.");
        }
        if (expanded > MaximumUploadBytes || entries.Count != assets.Count + (hasManifest ? 1 : 0))
            throw new InvalidDataException($"Include only the manifest and its referenced artwork, up to {MaximumUploadMiB} MiB of images.");
        return (manifest, entries);
    }

    private static Picture FromFilename(string name)
    {
        if (Path.GetFileNameWithoutExtension(name).Equals("cover", StringComparison.OrdinalIgnoreCase))
            return new(name, null, null, null, null, null, null);
        var match = PlateFilename().Match(name);
        if (!match.Success)
            throw new InvalidDataException("Use filenames like cover.jpg and chapter-01.jpg, or add an artwork.json manifest for custom placements.");
        return new(name, null, int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), null, null, null, null);
    }

    private static async Task<byte[]> ImageAsync(ZipArchiveEntry entry, Picture picture, CancellationToken token)
    {
        var bytes = new byte[checked((int)entry.Length)];
        await using var input = entry.Open();
        await input.ReadExactlyAsync(bytes, token);
        if (input.ReadByte() != -1 || picture.Sha256 is not null &&
            !Convert.ToHexString(SHA256.HashData(bytes)).Equals(picture.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The artwork checksum differs for {picture.File}.");
        return bytes;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,155}\.(?:jpeg|jpg|png)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Filename();

    [GeneratedRegex(@"\Achapter-(\d{1,4})\.(?:jpeg|jpg|png)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlateFilename();

    [GeneratedRegex(@"\A[a-fA-F0-9]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Digest();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Space();
}
