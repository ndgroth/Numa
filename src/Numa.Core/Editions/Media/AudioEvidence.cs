using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Numa.Core;

// Only checked when an editor loads a package from disk. No quotations from
// the private register are included in a published book or a validation error.
public static class AudioEvidence
{
    private readonly record struct Anchor(string Scene, string Id, int Start, int Length);

    public static bool Verify(string directory, BookEdition book)
    {
        var path = Path.Combine(StoryPackage.ContentDirectory(directory, "authoring"), "sound-cues.json");
        if (!File.Exists(path)) return false;
        using var file = File.OpenRead(path);
        if (file.Length > 16 * 1024 * 1024) throw new BookValidationException("The audio register exceeds 16 MiB.");
        try
        {
            using var document = JsonDocument.Parse(file, new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("verifyEvidence", out var check) ||
                !check.GetBoolean()) return false;
            var sounds = new HashSet<Anchor>();
            var speech = new HashSet<Anchor>();
            foreach (var scene in book.Scenes)
            {
                foreach (var sound in scene.PassageSounds ?? [])
                    if (!sounds.Add(new(scene.Id,sound.Cue,sound.Start,sound.Length)))
                        throw new BookValidationException($"Duplicate sound in {scene.Id} at {sound.Start}.");
                foreach (var line in scene.Speech)
                    if (!speech.Add(new(scene.Id,line.CharacterId,line.Start,line.Length)))
                        throw new BookValidationException($"Duplicate speech in {scene.Id} at {line.Start}.");
            }
            Check(root.GetProperty("cues"),sounds,book,"cue");
            Check(root.GetProperty("speech"),speech,book,"characterId");
            var narration = Narrated(book).ToHashSet();
            if (narration.Count != 0 || root.TryGetProperty("narratedQuotes",out _))
                Check(root.GetProperty("narratedQuotes"),narration,book,null);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException ||
            ex is FormatException and not BookValidationException)
        {
            throw new BookValidationException("Invalid audio evidence register.", ex);
        }
    }

    private static IEnumerable<Anchor> Narrated(BookEdition book)
    {
        foreach (var scene in book.Scenes)
        {
            if (scene.NarratedQuotes is not { Count:>0 } starts) continue;
            var selected = starts.ToHashSet();
            foreach (var range in SpeechAttribution.QuotationRanges(scene.Passage))
            {
                var (at,count) = range.GetOffsetAndLength(scene.Passage.Length);
                if (selected.Remove(at)) yield return new(scene.Id,"",at,count);
            }
            if (selected.Count>0) throw new BookValidationException($"Unmatched narration in {scene.Id}.");
        }
    }

    // Generate a fresh private register for a newly compiled candidate, after
    // validating its source. Existing editorial files must never be replaced.
    public static async Task WriteAsync(string directory, BookEdition book, CancellationToken token)
    {
        var folder = Directory.CreateDirectory(Path.Combine(directory,"authoring"));
        var cues = book.Scenes.SelectMany(s => (s.PassageSounds ?? []).Select(c => new
        {
            scene = s.Id, s.Chapter, c.Cue, c.Start, c.Length, evidence = s.Passage.Substring(c.Start,c.Length)
        }));
        var speech = book.Scenes.SelectMany(s => s.Speech.Select(line => new
        {
            scene = s.Id, s.Chapter, line.CharacterId, line.Start, line.Length,
            sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s.Passage.Substring(line.Start,line.Length))))
        }));
        var narratedQuotes = Narrated(book).Select(a => new
        {
            a.Scene, a.Start, a.Length,
            sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(book.FindScene(a.Scene)!.Passage.Substring(a.Start,a.Length))))
        });
        await using var target = new FileStream(Path.Combine(folder.FullName,"sound-cues.json"),FileMode.CreateNew,
            FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous);
        await JsonSerializer.SerializeAsync(target, new { book.Edition, verifyEvidence=true, cues, speech, narratedQuotes },
            JsonSerializerOptions.Web, token);
    }

    private static void Check(JsonElement records, HashSet<Anchor> pending, BookEdition book, string? id)
    {
        foreach (var entry in records.EnumerateArray())
        {
            var anchor = new Anchor(entry.GetProperty("scene").GetString() ?? "",
                id is null ? "" : entry.GetProperty(id).GetString() ?? "",
                entry.GetProperty("start").GetInt32(),entry.GetProperty("length").GetInt32());
            if (!pending.Remove(anchor) || book.FindScene(anchor.Scene) is not { } scene)
                throw new BookValidationException($"Unmatched audio evidence in {anchor.Scene} at {anchor.Start}.");
            var text = scene.Passage.Substring(anchor.Start,anchor.Length);
            var matches = id != "cue"
                ? string.Equals(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))),
                    entry.GetProperty("sha256").GetString(),StringComparison.OrdinalIgnoreCase)
                : text == entry.GetProperty("evidence").GetString();
            if (!matches)
                throw new BookValidationException($"Audio evidence changed in {scene.Id} at {anchor.Start}. Review the passage before publishing.");
        }
        if (pending.Count != 0)
            throw new BookValidationException($"Missing audio evidence in {pending.First().Scene} at {pending.First().Start}.");
    }
}
