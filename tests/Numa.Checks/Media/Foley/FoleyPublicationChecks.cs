using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// The caller supplies an empty disposable test database. All package edits
// happen in a temporary copy. No provider, API key or development mirror.
internal static class FoleyPublicationChecks
{
    internal static async Task RunAsync(int port, string folder, string sheetPath)
    {
        var connection = $"Host=127.0.0.1;Port={port};Database=numa_reader_test;Username=numa_reader_app";
        await using var db = new PostgresReadingStore(connection);
        await db.InitializeCatalogAsync();
        Check.That(await db.CatalogCountAsync() == 0, "use an empty disposable Numa database");
        var sheet = await SoundPerformanceSheet.ReadAsync(sheetPath, default);
        var original = BookCatalog.LoadEditionFolder(folder).Edition;
        sheet.Validate(original);
        var budget = await db.GetBudgetAsync(default);
        await db.PublishEditionAsync(folder);
        await using var sql = new NpgsqlConnection(connection);
        await sql.OpenAsync();
        await SeedRecordingsAsync(sql, sheet);
        await db.SavePerformancesAsync(sheet, default);
        var stale=sheet with { Events=sheet.Events.Skip(1).ToArray() };
        await Check.ThrowsAsync<InvalidOperationException>(()=>db.SavePerformancesAsync(stale,default,stale),
            "a stale casting pass cannot overwrite a concurrently edited placement");
        await db.SavePerformancesAsync(sheet,default,sheet);

        var root = Directory.CreateTempSubdirectory("numa-foley-publication-");
        try
        {
            EditionSoundFiles.CopyPackage(folder, root.FullName, default);
            var path = Path.Combine(root.FullName, "book.json");
            var book = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
            var start = Version.Parse(sheet.Edition);
            async Task<StoredEdition> PublishAsync(int increment, bool import = false)
            {
                var version = new Version(start.Major, start.Minor, checked(start.Build + increment)).ToString();
                book["edition"] = version;
                await File.WriteAllTextAsync(path, book.ToJsonString());
                if (import) await db.ImportCatalogAsync(root.FullName);
                else await db.PublishEditionAsync(root.FullName);
                var active = (await db.LoadTitleAsync(sheet.BookId)).Single();
                Check.That(active.Edition == version && await db.CatalogCountAsync() == 1,
                    "the replacement is the only published edition");
                return active;
            }

            var first = await PublishAsync(1);
            await CheckEventsAsync(sql, first, sheet.Events);
            await db.PublishEditionAsync(root.FullName);
            await CheckEventsAsync(sql, first, sheet.Events);
            Check.That((await db.PendingSoundPlacementsAsync(sheet.BookId, 0, 2, default)).Count == 0,
                "an edition-only change and identical republication preserve every performance");

            // Remove one reviewed movement, leaving its prose and the other
            // viewpoint performances intact. Avoid a cue with media references.
            var removed = sheet.Events.First(e => e.Parts.Length > 1 && e.AdditionalSound() is null &&
                SoundPerformance.IsMovement(e.Key.Split(':')[0]) && original.Book.FindScene(e.SceneId)?.Media is null);
            var scene = book["scenes"]!.AsArray().OfType<JsonObject>().Single(s => s["id"]!.GetValue<string>() == removed.SceneId);
            var cues = scene["passageSounds"]!.AsArray();
            var cue = cues.OfType<JsonObject>().Single(c => $"{c["cue"]}:{c["start"]}" == removed.Key);
            var index = cues.IndexOf(cue);
            var evidence = scene["passage"]!.GetValue<string>().Substring(cue["start"]!.GetValue<int>(), cue["length"]!.GetValue<int>());
            cues.RemoveAt(index);
            var remaining = sheet.Events.Where(e => e != removed).ToArray();
            var second = await PublishAsync(2);
            await CheckEventsAsync(sql, second, remaining);
            async Task CheckPendingAsync(StoredEdition target)
            {
                var pending = (await db.PendingSoundPlacementsAsync(sheet.BookId, 0, 2, default)).Single();
                var item = pending.Review.Event;
                Check.That(pending.OriginEdition == first.Edition && pending.OriginDigest == first.Digest &&
                    pending.TargetEdition == target.Edition && item.SceneId == removed.SceneId && item.Key == removed.Key &&
                    item.Parts.SequenceEqual(removed.Parts) && pending.Review.Evidence == evidence &&
                    !string.IsNullOrWhiteSpace(pending.Review.Reason), "review preserves the exact original event and evidence");
            }
            await CheckPendingAsync(second);

            // Restoring the cue does not resolve a pending editorial decision.
            cues.Insert(index, cue);
            var third = await PublishAsync(3, import: true);
            await CheckEventsAsync(sql, third, remaining);
            await CheckPendingAsync(third);
            Task Resolve(string digest, SoundPerformance? target) =>
                db.ResolveSoundPlacementAsync(sheet.BookId, first.Digest, removed.SceneId, removed.Key, digest,
                    target?.SceneId, target?.Key, default);
            await Check.ThrowsAsync<InvalidOperationException>(() => Resolve(second.Digest, null),
                "an old review cannot dismiss a pending sound after a new import");
            var occupied = remaining.First(e => StorySound.Effects.Contains(e.Key.Split(':')[0]));
            await Check.ThrowsAsync<InvalidOperationException>(() => Resolve(third.Digest, occupied),
                "manual placement cannot overwrite an existing performance");
            await CheckPendingAsync(third);
            await Resolve(third.Digest, removed);
            await CheckEventsAsync(sql, third, sheet.Events);
            Check.That((await db.PendingSoundPlacementsAsync(sheet.BookId, 0, 2, default)).Count == 0 &&
                await db.GetBudgetAsync(default) == budget, "manual reattachment clears the review without spending credits");
            await FoleyPackDatabaseChecks.RunAsync(connection, root.FullName);
            Console.WriteLine($"Passed {original.Book.Title} publication with {sheet.Events.Length}/{sheet.Events.Length} performances, " +
                "one missing cue, review across import and author reattachment.");
        }
        finally { root.Delete(recursive: true); }
    }

    private static async Task SeedRecordingsAsync(NpgsqlConnection connection, SoundPerformanceSheet sheet)
    {
        var ids = sheet.Events.SelectMany(e => e.Parts).Select(p => p.RecordingId).Distinct(StringComparer.Ordinal)
            .Select(id => Convert.FromHexString(id)).ToArray();
        await using var sample = SoundPlayback.OpenBundled("heeltap-1.mp3")!;
        using var buffer = new MemoryStream();
        await sample.CopyToAsync(buffer);
        var audio = buffer.ToArray();
        await using var seed = new NpgsqlCommand("""
            INSERT INTO numa_reader.generated_sound_prompts(context_hash, prompt)
            SELECT id, 'Bundled test tap' FROM unnest(@ids::bytea[]) AS sample(id) ON CONFLICT DO NOTHING;
            INSERT INTO numa_reader.generated_sounds(recording_id,context_hash,prompt_revision,prompt,model,content_hash,content,approved)
            SELECT id,id,1,'Bundled test tap','test',@hash,@audio,true FROM unnest(@ids::bytea[]) AS sample(id)
            ON CONFLICT DO NOTHING;
            """, connection);
        seed.Parameters.AddWithValue("ids", ids);
        seed.Parameters.AddWithValue("hash", SHA256.HashData(audio));
        seed.Parameters.AddWithValue("audio", audio);
        await seed.ExecuteNonQueryAsync();
    }

    private static async Task CheckEventsAsync(NpgsqlConnection connection, StoredEdition active, SoundPerformance[] expected)
    {
        var pending = expected.ToDictionary(e => (e.SceneId, e.Key));
        await using var select = new NpgsqlCommand("""
            SELECT edition,digest,scene_id,event_key,parts FROM numa_reader.sound_performances WHERE book_id=$1
            """, connection);
        select.Parameters.AddWithValue(active.Id);
        await using var rows = await select.ExecuteReaderAsync();
        while (await rows.ReadAsync())
        {
            var key = (rows.GetString(2), rows.GetString(3));
            var parts = JsonSerializer.Deserialize<SoundPart[]>(rows.GetString(4), JsonSerializerOptions.Web)!;
            Check.That(rows.GetString(0) == active.Edition && rows.GetString(1) == active.Digest &&
                pending.Remove(key, out var item) && parts.SequenceEqual(item.Parts),
                $"current edition retains the complete ordered performance at {key}");
        }
        Check.That(pending.Count == 0, $"all {expected.Length} expected performances survived publication");
    }
}
