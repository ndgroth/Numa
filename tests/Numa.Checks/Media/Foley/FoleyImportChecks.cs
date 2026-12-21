using System.Security.Cryptography;
using Numa.Web.Services;

namespace Numa.Checks;

// Runs after the performance and catalogue checks in the isolated edition database.
internal static class FoleyImportChecks
{
    internal static async Task RunAsync(PostgresReadingStore db, PublishedBook book)
    {
        var budget = await db.GetBudgetAsync(default);
        var inventory = await db.InventoryAsync(book, default);
        var manual = inventory.Existing.Single();
        var approved = inventory.Clips.First(c => c.Id != manual.Parts[0].RecordingId &&
            c.Keywords.Contains("rehearsal") && c.Prompt.Contains("heels", StringComparison.OrdinalIgnoreCase));
        var candidate = (await db.ListClipsAsync("rehearsal laughter", false, 0, 2, default)).Single();
        Check.That(!inventory.Truncated && !candidate.Approved &&
            inventory.Clips.All(c => c.Approved && c.Id != candidate.Id) &&
            inventory.Clips.Any(c => c.Id == manual.Parts[0].RecordingId),
            "import sees the approved recording library and the existing manual assignment");

        var anchors = (from scene in book.Book.Scenes
                       from cue in scene.PassageSounds ?? []
                       select (Scene: scene, Cue: cue, Key: $"{cue.Cue}:{cue.Start}")).ToArray();
        var movement = anchors.First(a => a.Cue.Cue == "heels" && a.Scene.PassageSounds!.Any(c =>
            c.Cue == "shuffle" && c.Start >= a.Cue.Start && c.Start + c.Length <= a.Cue.Start + a.Cue.Length));
        var nested = anchors.First(a => a.Scene.Id == movement.Scene.Id && a.Cue.Cue == "shuffle" &&
            a.Cue.Start >= movement.Cue.Start && a.Cue.Start + a.Cue.Length <= movement.Cue.Start + movement.Cue.Length);
        var laugh = anchors.First(a => a.Cue.Cue == "femalelaugh");
        var need = new FoleyNeed(laugh.Scene.Id, laugh.Key, "laughter", candidate.Prompt, 4, false);
        Check.That(new FoleyLibraryIndex(inventory.Clips).Choose(need) is null,
            "an exact prompt match in the unapproved library cannot fill a cue");
        var part = manual.Parts[0] with { RecordingId = approved.Id, Gain = .6 };
        var missing = new SoundPerformance(movement.Scene.Id, movement.Key, [part]);
        var conflict = new SoundPerformance(nested.Scene.Id, nested.Key, [part]);
        var overwrite = manual with { Parts = [part] };
        var alien = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        foreach (var id in new[] { candidate.Id, alien })
        {
            var invalid = new SoundPerformance(laugh.Scene.Id, laugh.Key, [part with { RecordingId = id }]);
            await Check.ThrowsAsync<InvalidOperationException>(() => db.AppendAsync(book, [missing, invalid], default),
                "one unapproved or missing recording rejects the entire import");
        }
        await Check.ThrowsAsync<InvalidDataException>(() => db.AppendAsync(book,
            [missing, missing with { Key = "heels:-1" }], default), "invalid cue offsets cannot enter an import");
        var draft = book with { Digest = alien };
        Check.That((await db.InventoryAsync(draft, default)).Existing.Single().Parts.SequenceEqual(manual.Parts),
            "an unpublished draft can preview the previous assignment without committing it");
        await Check.ThrowsAsync<InvalidOperationException>(() => db.AppendAsync(draft, [missing], default),
            "a stale preparation cannot attach to another digest");
        Check.That((await db.InventoryAsync(book, default)).Existing.Count == inventory.Existing.Count,
            "failed batches leave every previously empty slot available");

        var batches = await Task.WhenAll(db.AppendAsync(book, [overwrite, missing, conflict, missing], default),
            db.AppendAsync(book, [missing], default));
        Check.That(batches.Sum() == 1 && await db.AppendAsync(book, [conflict, missing, overwrite], default) == 0,
            "competing imports fill one empty slot and leave the nested scrape and manual take alone");
        var after = await db.InventoryAsync(book, default);
        bool Preserved(SoundPerformance expected) => after.Existing.Any(e =>
            e.SceneId == expected.SceneId && e.Key == expected.Key && e.Parts.SequenceEqual(expected.Parts));
        Check.That(after.Existing.Count == inventory.Existing.Count + 1 && Preserved(manual) && Preserved(missing),
            "a repeated import preserves the exact original and newly filled performances");

        var text = laugh.Scene.Passage.Substring(laugh.Cue.Start, laugh.Cue.Length);
        var frame = new SoundFrame(laugh.Scene.Location, laugh.Scene.Title, text, null, [], [], [], null, false)
        {
            Chapter = laugh.Scene.Chapter, Anchors = [new(laugh.Key, laugh.Cue.Cue, 0, text)]
        };
        using var director = new SoundDirector();
        using var library = new OpenSoundLibrary(new Offline(), enabled: false);
        var plan = await SoundPlayback.BaselineAsync(frame, director, library, default);
        Check.That(plan.Layers.Any(l => l.Key == laugh.Key && l.Files.Any(f =>
            f.StartsWith("/sound-library/femalelaugh-", StringComparison.Ordinal))) && await db.GetBudgetAsync(default) == budget,
            "a cue without an approved candidate retains bundled playback without spending credits");
        Console.WriteLine($"Passed {book.Book.Title} Foley inventory, atomic import, competing assignments and bundled fallback.");
    }

    private sealed class Offline : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("Unexpected network access in a local mix.");
    }
}
