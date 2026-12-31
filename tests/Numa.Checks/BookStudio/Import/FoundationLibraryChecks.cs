using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Exercise the same project files, hash checks and media packages as a
// folder upload. No generation worker, publication or reader store is opened.
internal static class FoundationLibraryChecks
{
    internal static async Task RunAsync()
    {
        var books=Program.FindBooks();
        using var catalogue=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(books,"collection.json")));
        var folders=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var numbers=new HashSet<int>();
        var errors=new List<string>();
        int chapters=0,characters=0,artwork=0;
        foreach (var record in catalogue.RootElement.EnumerateArray())
        {
            var name=record.GetProperty("folder").GetString()!;
            var id=record.GetProperty("bookId").GetString()!;
            var number=record.GetProperty("number").GetInt32();
            Check.That(number>=0 && numbers.Add(number) && ids.Add(id) && folders.Add(name) &&
                name.StartsWith($"Book{number:D2}",StringComparison.Ordinal) && name.All(char.IsAsciiLetterOrDigit) &&
                Path.Combine(books,name)==NumaDataPaths.ResolveTitle(books,id).Folder,"Ambiguous book folder or identifier.");
            var folder=Path.Combine(books,name);
            var stage=Directory.CreateTempSubdirectory("numa-foundation-check-");
            try
            {
                using var files=BookProjectFiles.FromDirectory(folder);
                var importer=new BookProjectImporter(files,stage.FullName);
                var imported=await importer.ImportAsync(default,useOcr:false,useCast:true,useArtwork:true);
                var receipt=JsonSerializer.Deserialize<BookProjectReceipt>(
                    await File.ReadAllBytesAsync(Path.Combine(stage.FullName,BookProjectImporter.ReceiptName)),StudioWorkspace.Json)!;
                int count=imported.Source.Chapters.Count;
                Check.That(imported.BookId==id && count==record.GetProperty("sections").GetInt32() &&
                    imported.Source.Sha256.Equals(record.GetProperty("sha256").GetString(),StringComparison.OrdinalIgnoreCase),
                    "The imported manuscript differs from the collection register.");
                foreach (var path in new[]{"Artwork/Teasers","Artwork/Covers","Cast/Main","Cast/Others"})
                    Check.That(Directory.Exists(Path.Combine(folder,path)),"Missing "+path);
                foreach (var chapter in imported.Source.Chapters)
                {
                    var path=Path.Combine(folder,"Artwork","Covers",$"Chapter{chapter.Number:D3}");
                    Check.That(Directory.Exists(Path.Combine(path,"Insets")) && File.Exists(Path.Combine(path,"index.json")),
                        "Missing chapter folder or inset register.");
                }
                var soundReport=await CheckSoundPlacementsAsync(stage.FullName,receipt,imported.Source,id,default);
                Console.WriteLine($"{name} · {count} chapters · {receipt.CastProfiles} profiles · {receipt.ArtworkPlacements} image placements{soundReport}");
                chapters+=count;
                characters+=receipt.CastProfiles;
                artwork+=receipt.ArtworkPlacements;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or JsonException or ArgumentException)
            {
                errors.Add($"{name} · {ex.Message}");
            }
            finally { stage.Delete(true); }
        }
        Check.That(numbers.Contains(0) && folders.Count>0 && errors.Count==0,string.Join(Environment.NewLine,errors));
        Console.WriteLine($"Passed {folders.Count} project imports · {chapters} chapters · {characters} profiles · {artwork} image placements. Temporary inputs removed.");
    }

    private static async Task<string> CheckSoundPlacementsAsync(string folder, BookProjectReceipt receipt,
        ImportedBook source, string bookId, CancellationToken token)
    {
        var input = Path.Combine(folder, "project-input");
        using var project = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(input, "index.json"), token));
        var registered = project.RootElement.TryGetProperty("registers", out var registers) &&
            registers.TryGetProperty("sounds", out var sounds) ? sounds.GetString() : null;
        Check.That(registered == receipt.SoundPlacements, "The import receipt lost the sound register.");
        if (receipt.SoundPlacements is not { } path) return "";

        // Use the complete source passages without compiling character routes or publishing an edition.
        var book = new BookEdition
        {
            Id = bookId, Edition = "1.0.0",
            Scenes = source.Chapters.Select(chapter => new Scene
            {
                Id = $"reading-{chapter.Number}", Chapter = chapter.Number, Title = chapter.Title,
                ViewpointId = FullBookCompiler.BaselineId,
                Passage = string.Join("\n\n", chapter.Paragraphs.Select(p => p.Text))
            }).ToList()
        };
        var edition = new PublishedBook(book, new(), source.Sha256, new Dictionary<string, string>());
        var bound = await ProjectSoundDirection.BindAsync(folder, receipt, edition, token);

        using var register = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(input, path), token));
        var events = register.RootElement.GetProperty("events");
        Check.That(bound.Length > 0 && bound.Length == events.GetArrayLength(), "The number of bound sound events changed.");
        var scenes = book.Scenes.ToDictionary(s => s.Id, StringComparer.Ordinal);
        // Read the text back from each actual performance, independent of register order.
        var remaining = bound.ToDictionary(performance =>
        {
            if (!scenes.TryGetValue(performance.SceneId, out var scene) ||
                performance.AdditionalSound() is not { Cue: StorySound.Custom } span)
                throw new InvalidDataException($"Invalid sound placement {performance.SceneId} / {performance.Key}.");
            return (scene.Chapter, scene.Passage.Substring(span.Start, span.Length));
        });
        foreach (var item in events.EnumerateArray())
        {
            var number = item.GetProperty("chapter").GetInt32();
            var text = item.GetProperty("afterText").GetString()!;
            var parts = item.GetProperty("parts").Deserialize<SoundPart[]>(StudioWorkspace.Json)!;
            Check.That(remaining.Remove((number, text), out var performance) && performance.Parts.SequenceEqual(parts),
                $"Sound timing, mode or recording changed in chapter {number} at “{text}”.");
        }
        Check.That(remaining.Count == 0, "The import added unregistered sound events.");
        foreach (var group in bound.GroupBy(e => e.SceneId))
            CheckPages(scenes[group.Key], group.ToArray());
        var modes = bound.ToLookup(e => e.Parts[0].Mode ?? "once");
        var recordings = bound.SelectMany(e => e.Parts).Select(p => p.RecordingId).Distinct(StringComparer.Ordinal).Count();
        return $" · {bound.Length} sound placements ({modes["once"].Count()} once, {modes["loop"].Count()} loop, " +
            $"{modes["stop"].Count()} stop) · {recordings} distinct recordings";
    }

    private static void CheckPages(Scene scene, SoundPerformance[] entries)
    {
        var text = scene.Passage;
        var parts = new PassageLayout.PassageParts(scene, scene, null, new(text, [], []), 0, 0, 0, 0, 0);
        SoundLayer[] Page(int from, int through, string? altered = null)
        {
            var frame = new SoundFrame("", "", "", null, [], [], [], null, false)
            {
                SourceWindow = new(parts, altered ?? text, from, through)
            };
            return AuthoredSoundPage.Project(frame, entries)?.Mix(new([], []), _ => null).Layers.ToArray() ?? [];
        }
        foreach (var e in entries)
        {
            var cue = e.AdditionalSound()!;
            var end = cue.Start + cue.Length;
            var part = e.Parts[0];
            var file = SoundClip.PlaybackUrl(part.RecordingId);
            var page = Page(end - 1, end);
            var word = System.Text.RegularExpressions.Regex.Count(text.AsSpan(0, end), @"\S+") - 1;
            if (part.Mode == "once")
            {
                var layer = page.Single(x => x.Key == e.Key);
                Check.That(layer.Word == word && layer.Performance!.Select(p => p.File)
                        .SequenceEqual(e.Parts.Select(p => SoundClip.PlaybackUrl(p.RecordingId))) &&
                    !Page(cue.Start, end - 1).Any(x => x.Key == e.Key) &&
                    !Page(end, text.Length).Any(x => x.Key == e.Key) &&
                    !Page(end - 1, end, text.Remove(cue.Start, 1).Insert(cue.Start, "#")).Any(x => x.Key == e.Key),
                    "A performed effect must follow the unchanged anchor exactly once.");
                continue;
            }
            var bed = page.Single(x => x.Atmosphere);
            var change = bed.Switches?.LastOrDefault();
            Check.That((change?.Word ?? bed.Word) == word &&
                (part.Mode == "loop" ? (change?.Files ?? bed.Files).SequenceEqual([file]) :
                    change is { Files.Length: 0 } && bed.Files.Contains(file)),
                "The background must change at the last word of the cue.");
            var carried = Page(end, Math.Min(end + 1, text.Length)).SingleOrDefault(x => x.Atmosphere);
            Check.That(part.Mode == "loop" ? carried?.Word == null && carried?.Files.Contains(file) == true : carried == null,
                "Only the last active atmosphere can continue across a page break.");
        }
    }
}
