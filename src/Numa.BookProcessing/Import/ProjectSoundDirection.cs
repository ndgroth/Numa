using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Numa.Core;
using Numa.Foley;
using Numa.Web.Services;

namespace Numa.BookStudio;

// The register identifies a recording by ID and its cue by exact manuscript text.
// Only the compiler knows the scene IDs and UTF-16 offsets of a particular build.
internal static class ProjectSoundDirection
{
    private sealed record Source(string Path, string Sha256);
    private sealed record Placement(int Chapter, string AfterText, SoundPart[] Parts);
    private sealed record Register(string Schema, int Version, string PathBase, string BookId, Source Source, Placement[] Events);

    internal static IReadOnlyDictionary<int,IReadOnlyList<SoundPerformance>> Validate(
        JsonElement data, string bookId, string manuscript, string sha256,
        IReadOnlyDictionary<int, string> chapters, CancellationToken token)
    {
        var directions = Read(data, bookId, manuscript, sha256);
        var resolved = new Dictionary<int,IReadOnlyList<SoundPerformance>>();
        foreach (var group in directions.GroupBy(e => e.Chapter))
        {
            if (!chapters.TryGetValue(group.Key, out var passage))
                throw new InvalidDataException($"Sound placement refers to unknown chapter {group.Key}.");
            resolved.Add(group.Key, Resolve(group, passage, null, token));
        }
        return resolved;
    }

    internal static async Task<SoundPerformance[]> BindAsync(string folder, BookProjectReceipt receipt,
        PublishedBook edition, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (receipt.SoundPlacements is not { } path) return [];
        var references = receipt.References.Where(r => r.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (references.Length != 1) throw new InvalidDataException("A single checked sound register is required.");
        using var snapshot = BookProjectFiles.FromDirectory(Path.GetFullPath(Path.Combine(folder, "project-input")));
        var entry = snapshot.Get(references[0].Path, BookProjectImporter.MaximumReferenceBytes);
        var bytes = new byte[entry.Length];
        using (var buffer = new MemoryStream(bytes)) await entry.CopyAsync(buffer, token);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(references[0].Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The saved project sound register has changed since import.");

        // The imported original has a fixed local name. Never open a source path
        // or a recording URL supplied by the sound register.
        var extension = Path.GetExtension(receipt.Manuscript).ToLowerInvariant();
        if (extension is not (".md" or ".docx" or ".pdf")) throw new InvalidDataException("Unknown manuscript format.");
        using var workspace = BookProjectFiles.FromDirectory(Path.GetFullPath(folder));
        var original = workspace.Get("original" + extension,
            extension == ".md" ? ManuscriptImporter.MaximumTextBytes : ManuscriptImporter.MaximumUploadBytes);
        await using var stream = original.Open();
        var digest = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
        Placement[] directions;
        try
        {
            var data = JsonSerializer.Deserialize<JsonElement>(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'), StudioWorkspace.Json);
            directions = Read(data, edition.Book.Id, receipt.Manuscript, digest);
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid saved project sound register.", ex); }

        var baseline = edition.Book.Scenes.Where(s => !s.Ending && s.HistoryScope is null &&
            s.ViewpointId == FullBookCompiler.BaselineId).ToLookup(s => s.Chapter);
        var events = new List<SoundPerformance>();
        foreach (var group in directions.GroupBy(e => e.Chapter))
        {
            token.ThrowIfCancellationRequested();
            var scenes = baseline[group.Key].Take(2).ToArray();
            if (scenes.Length == 0) continue; // Only selected chapters may have been compiled.
            if (scenes.Length != 1)
                throw new InvalidDataException($"Ambiguous source narration for chapter {group.Key}.");
            events.AddRange(Resolve(group, scenes[0].Passage, scenes[0].Id, token));
        }
        var bound = events.ToArray();
        if (bound.Length > 0)
            new SoundPerformanceSheet(1, edition.Book.Id, edition.Book.Edition, edition.Digest, bound).Validate(edition);
        return bound;
    }

    private static Placement[] Read(JsonElement data, string bookId, string manuscript, string sha256)
    {
        if (data.Deserialize<Register>(StudioWorkspace.Json) is not
            { Schema: "numa.sound-placements", Version: 1, PathBase: "project-root",
              Events.Length: > 0 and <= SoundPerformanceSheet.MaximumEvents } register ||
            register.BookId != bookId || !register.Source.Path.Equals(manuscript, StringComparison.OrdinalIgnoreCase) ||
            !register.Source.Sha256.Equals(sha256, StringComparison.OrdinalIgnoreCase) ||
            register.Events.Any(e => e is null))
            throw new InvalidDataException("Select a version 1 sound register for this project and manuscript revision.");
        return register.Events;
    }

    private static IReadOnlyList<SoundPerformance> Resolve(IGrouping<int, Placement> group, string passage,
        string? sceneId, CancellationToken token)
    {
        var ordered = new List<(int End, SoundPerformance Performance)>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cue in group)
        {
            token.ThrowIfCancellationRequested();
            var phrase = cue.AfterText;
            if (keys.Count >= StorySound.MaximumPassageSounds || string.IsNullOrWhiteSpace(phrase) ||
                phrase.Length > StorySound.MaximumSoundEvidenceLength)
                throw new InvalidDataException($"Invalid sound placement or too many events in chapter {group.Key}.");
            int start = passage.IndexOf(phrase, StringComparison.Ordinal);
            if (start < 0 || start != passage.LastIndexOf(phrase, StringComparison.Ordinal))
                throw new InvalidDataException($"Each sound in chapter {group.Key} needs a unique visible phrase.");
            var key = $"{StorySound.Custom}:{start}:{phrase.Length}";
            var performance = new SoundPerformance(sceneId ?? "", key, cue.Parts);
            if (!keys.Add(key) || !performance.Valid || performance.Parts[0].Mode is null)
                throw new InvalidDataException($"Invalid or duplicate sound placement in chapter {group.Key} at {key}.");
            ordered.Add((start + phrase.Length, performance));
        }

        // Register order is editorial. A stop must address the loop audible at
        // that point in the chapter, even when other effects intervene.
        string? active = null;
        var results = new List<SoundPerformance>(ordered.Count);
        foreach (var (_, performance) in ordered.OrderBy(row => row.End))
        {
            var part = performance.Parts[0];
            if (part.Mode == "loop") active = part.RecordingId;
            else if (part.Mode == "stop")
            {
                if (active != part.RecordingId)
                    throw new InvalidDataException($"Sound stop in chapter {group.Key} does not match the active loop.");
                active = null;
            }
            results.Add(performance);
        }
        return results;
    }
}
