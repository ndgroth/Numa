using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;

namespace Numa.Foley;

public sealed record FoleyPackClip(
    string Id, string Hash, string Title, string Keywords, string Pack, string Member, string Archive,
    string Licence, string CatId, string Category, string Subcategory, string Method, bool Review,
    int DurationMs, bool Loop, int StartMs, bool IsTake, int Take,
    DateTimeOffset ConvertedUtc = default, long SourceBytes = 0, long AudioBytes = 0,
    string SourceFingerprint = "", string Access = "local", string CustomKeywords = "")
{
    public bool SharedEligible => Access == "cc0" && Licence == "CC0" &&
        FoleyPackPolicy.Approved.Contains((Pack, Archive, SourceFingerprint));
}

internal static class FoleyPackPolicy
{
    private sealed record ArchiveSpec(string Archive, string Sha256);
    private sealed record PackSpec(string Pack, string Licence, string Access, ArchiveSpec[] Archives);
    private sealed record Manifest(PackSpec[] Packs);
    private sealed record Restrictions(string[] Sha256);

    private static readonly Lazy<FrozenSet<(string, string, string)>> Grants = new(Load);
    internal static FrozenSet<(string Pack, string Archive, string Fingerprint)> Approved => Grants.Value;

    private static FrozenSet<(string, string, string)> Load()
    {
        var denied = SoundData.InstalledPolicy<Restrictions>("local-only", embeddedOnly: true).Sha256
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var definitions = SoundData.InstalledPolicy<Manifest>("packs");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var approved = new List<(string, string, string)>();
        foreach (var pack in definitions.Packs ?? throw new InvalidDataException("Missing pack list."))
        {
            if (pack is not { Pack.Length: > 0 and <= 50, Archives.Length: > 0, Access: "cc0" or "local" } ||
                pack.Access == "cc0" && pack.Licence != "CC0")
                throw new InvalidDataException("Check the pack name, licence and access.");
            foreach (var zip in pack.Archives)
            {
                if (zip is not { Archive.Length: > 0 and <= 120 } || !SoundSearch.IsRecordingId(zip.Sha256) ||
                    !seen.Add(zip.Sha256)) throw new InvalidDataException("Invalid or repeated archive fingerprint.");
                if (pack.Access == "cc0" && !denied.Contains(zip.Sha256))
                    approved.Add((pack.Pack, zip.Archive, zip.Sha256.ToLowerInvariant()));
            }
        }
        return approved.ToFrozenSet();
    }
}

// Local Studio only. No raw file paths are accepted from the browser or the manifest.
public sealed class FoleyPackIndex
{
    private sealed record Manifest(int Version, string UcsVersion, FoleyPackClip[] Clips);
    private readonly Func<FoleyPackClip, CancellationToken, Task<byte[]>> readAudio;
    private readonly FrozenDictionary<string, FoleyPackClip> byId;
    private readonly FrozenDictionary<string, string[]> words;
    public IReadOnlyList<FoleyPackClip> Clips { get; }
    public string UcsVersion { get; }
    public string? Error { get; }

    public FoleyPackIndex(string directory) : this(ReadManifest(directory),
        (clip, token) => ReadFileAsync(directory, clip, token)) { }

    public FoleyPackIndex(string ucsVersion, FoleyPackClip[] clips,
        Func<FoleyPackClip, CancellationToken, Task<byte[]>> readAudio)
        : this(new Manifest(1, ucsVersion, [.. clips]), readAudio) { }

    private static Manifest? ReadManifest(string directory)
    {
        var path = Path.Combine(directory, "catalogue.json");
        try
        {
            if (!File.Exists(path)) return new(1, "", []);
            using var input = File.OpenRead(path);
            if (input.Length > 16 * 1024 * 1024) return null;
            return JsonSerializer.Deserialize<Manifest>(input, JsonSerializerOptions.Web);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private FoleyPackIndex(Manifest? data, Func<FoleyPackClip, CancellationToken, Task<byte[]>> readAudio)
    {
        this.readAudio = readAudio;
        if (data is not { Version: 1, UcsVersion: not null, Clips.Length: <= 20000 } ||
            data.Clips.Length > 0 && data.UcsVersion.Length == 0 ||
            data.Clips.Any(c => c is null || !Valid(c)) ||
            data.Clips.Select(c => c.Id).Distinct().Count() != data.Clips.Length)
        {
            Error = "The local Foley catalogue could not be read. Rebuild the sound cache and restart Studio.";
            data = new Manifest(1, "", []);
        }
        UcsVersion = data.UcsVersion;
        Clips = Array.AsReadOnly(data.Clips);
        byId = Clips.ToFrozenDictionary(c => c.Id);
        words = Clips.ToFrozenDictionary(c => c.Id, c =>
            SoundSearch.Terms($"{c.Title} {c.Keywords} {c.Member} {c.CatId} {c.Category} {c.Subcategory} {c.Pack}")
                .Select(t => t.Word).Distinct().ToArray());
    }

    private static bool Valid(FoleyPackClip c) =>
        SoundSearch.IsRecordingId(c.Id) && SoundSearch.IsRecordingId(c.Hash) &&
        c.Id == c.Id.ToLowerInvariant() && c.Hash == c.Hash.ToLowerInvariant() &&
        c.Title is { Length: > 0 and <= 300 } && c.Keywords is { Length: <= 240 } &&
        c.Member is { Length: > 0 and <= 400 } && c.Archive is { Length: > 0 and <= 120 } &&
        c.CatId is { Length: <= 32 } && c.Category is { Length: <= 80 } && c.Subcategory is { Length: <= 80 } &&
        c.Pack is { Length: <= 50 } && c.Method is { Length: <= 40 } &&
        c.DurationMs is > 0 and <= StoryRecording.MaximumCatalogueSeconds * 1000 &&
        c.StartMs >= 0 && c.StartMs <= StoryRecording.MaximumCatalogueSeconds * 1000 - c.DurationMs &&
        c.IsTake == (c.Take > 0) && (c.IsTake || c.StartMs == 0) &&
        c.Licence is { Length: > 0 and <= 120 } && c.CustomKeywords is { Length: <= 240 } &&
        (c.SourceFingerprint == "" || SoundSearch.IsRecordingId(c.SourceFingerprint)) &&
        c.Access is "local" or "cc0";

    public FoleyPackClip? Find(string? id) => id is null ? null : byId.GetValueOrDefault(id);

    public IEnumerable<FoleyPackClip> Search(string? query, string? pack, string? category, string? kind)
    {
        var terms = SoundSearch.Terms(query ?? "");
        var semantic = kind == "meaning";
        if (semantic) terms = terms.Where(t => t.Excluded).ToArray();
        foreach (var clip in Clips)
        {
            if (semantic && !clip.SharedEligible) continue;
            if (!string.IsNullOrEmpty(pack) && clip.Pack != pack ||
                !string.IsNullOrEmpty(category) && clip.Category != category) continue;
            if (kind switch
            {
                "original" => clip.IsTake, "take" => !clip.IsTake, "loop" => !clip.Loop,
                "long" => clip.DurationMs <= 30000, "review" => !clip.Review, _ => false
            }) continue;
            var tokens = words[clip.Id];
            if (terms.All(t => t.Excluded != tokens.Any(w => t.Alternatives.Contains(w) ||
                t.Word.Length >= 4 && w.StartsWith(t.Word, StringComparison.Ordinal))))
                yield return clip;
        }
    }

    private static async Task<byte[]> ReadFileAsync(string directory, FoleyPackClip clip, CancellationToken token)
    {
        var file = Path.Combine(directory, clip.Hash + ".mp3");
        await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (input.Length is < 12 or > StoryRecording.MaximumBytes) throw new InvalidDataException("Invalid audio length.");
        var bytes = new byte[input.Length];
        await input.ReadExactlyAsync(bytes, token);
        return bytes;
    }

    public async Task<byte[]> ReadAudioAsync(FoleyPackClip clip, CancellationToken token)
    {
        if (Find(clip.Id) != clip) throw new InvalidDataException("Unknown sound.");
        var bytes = await readAudio(clip, token);
        if (bytes.LongLength is < 12 or > StoryRecording.MaximumBytes) throw new InvalidDataException("Invalid audio length.");
        using var buffer = new MemoryStream(bytes, writable: false);
        if (!StoryRecording.IsAudio(buffer, "clip.mp3") ||
            !SHA256.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(clip.Hash)))
            throw new InvalidDataException("Invalid Foley recording.");
        return bytes;
    }
}
