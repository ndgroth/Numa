using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FoleyPackDatabaseChecks
{
    // Called only by the disposable numa_reader_test publication fixture.
    internal static async Task RunAsync(string connection, string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "sounds")).FullName;
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Numa:Data:Path"] = root
        }).Build();
        await using var store = new PostgresReadingStore(connection, config);
        static string Id() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        static async Task<byte[]> Sample(string name)
        {
            await using var sample = SoundPlayback.OpenBundled(name)!;
            using var buffer = new MemoryStream();
            await sample.CopyToAsync(buffer);
            return buffer.ToArray();
        }

        // Repeat a short embedded sample to exercise both former PostgreSQL
        // bounds (30 seconds and 2 MiB) without checking in large fixtures.
        var audio = Enumerable.Repeat(await Sample("coast-1.mp3"), 20).SelectMany(b => b).ToArray();
        var excerpt = await Sample("coast-2.mp3");
        Check.That(audio.Length > 2 * 1024 * 1024, "exercise the long MP3 storage migration");
        var original = new FoleyPackClip(Id(), Convert.ToHexStringLower(SHA256.HashData(audio)),
            "Waves below a station", "WATRWave water waves AustralWaves stationcoast", "AustralWaves", "waves.flac",
            "AustralWaves_CC0_Starter_Pack_v1.zip", "CC0", "WATRWave", "Water", "Waves", "fixture", false,
            240000, true, 0, false, 0, SourceFingerprint:
                "875868e56a3551effeb224047eb536b16c3a04b89cb7e0a487598345ce36f56b", Access: "cc0");
        var take = original with { Id = Id(), Hash = Convert.ToHexStringLower(SHA256.HashData(excerpt)),
            Title = "Station wave excerpt", IsTake = true, Take = 1, StartMs = 1500, DurationMs = 12000, Loop = false };
        var privateAudio = await Sample("wind-1.mp3");
        var restricted = original with { Id = Id(), Hash = Convert.ToHexStringLower(SHA256.HashData(privateAudio)),
            Title = "Wind over a private dock", Licence = "Sonniss GDC 2.0", Access = "local",
            Pack = "Sonniss GDC 2026", Archive = "Sonniss.com-GDC2026-GameAudioBundle1of5.zip" };
        var manifest = new { Version = 1, UcsVersion = "8.2.1", Clips = new[] { original, take, restricted } };
        await File.WriteAllTextAsync(Path.Combine(folder, "catalogue.json"), JsonSerializer.Serialize(manifest));
        await File.WriteAllBytesAsync(Path.Combine(folder, original.Hash + ".mp3"), audio);
        var index = new FoleyPackIndex(folder);
        Check.That(index.Error is null, "the local Foley fixture is valid");
        await Check.ThrowsAsync<FileNotFoundException>(() => store.ImportFoleyPacksAsync(index, default),
            "a missing take aborts the whole import");
        Check.That(await store.SoundAsync(Convert.FromHexString(original.Id), default) is null,
            "a failed cache read cannot publish a partial catalogue");
        await File.WriteAllBytesAsync(Path.Combine(folder, take.Hash + ".mp3"), excerpt);
        await Check.ThrowsAsync<FileNotFoundException>(() => store.ImportFoleyPacksAsync(index, default),
            "a missing private file also rolls back the shared import");
        await File.WriteAllBytesAsync(Path.Combine(folder, restricted.Hash + ".mp3"), privateAudio);
        Check.That(await store.ImportFoleyPacksAsync(index, default) == 3 &&
            await store.SoundAsync(Convert.FromHexString(restricted.Id), default) is null,
            "a private recording never enters reader playback");
        var local = await store.LocalFoleyIndexAsync(default);
        Check.That(local is not null && local.Clips.Count == 3 &&
            local.Search("private dock", null, null, null).Single().Id == restricted.Id &&
            (await local.ReadAudioAsync(restricted, default)).SequenceEqual(privateAudio) &&
            (await local.ReadAudioAsync(original, default)).SequenceEqual(audio),
            "Studio can search and audition both classes of recordings from the database");
        var descriptions = await store.SharedFoleyDescriptionsAsync(default);
        Check.That(descriptions.Contains($"{original.Keywords} {original.Title}".Trim()) &&
            descriptions.All(text => !text.Contains(restricted.Title, StringComparison.Ordinal)),
            "private metadata stays out of embedding requests");
        var results = await store.ListClipsAsync("WATRWave stationcoast", true, 0, 10, default);
        Check.That(results is [{ Seconds: 240, Loop: true }] && results[0].Id == original.Id,
            "the long original is reusable by UCS code, while the auto-split take needs review");
        var vectors = await store.MemoryVectorIndexAsync(default);
        var model = "foley-check-" + Id();
        if (vectors != null)
        {
            // Synthetic vectors deliberately favour the private clip and the
            // unapproved excerpt. Only the original should survive both queries.
            var keys = manifest.Clips.Select(c => Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes($"{c.Keywords} {c.Title}".Trim())))).ToArray();
            await vectors.StoreAsync(model, 3, keys, [(0, [.8f, .6f, 0]), (1, [1, 0, 0]), (2, [0, 1, 0])], default);
            var ranked = await vectors.MatchFoleyAsync(model, [[1, 0, 0], [0, 1, 0], [-1, 0, 0]], default);
            Check.That(ranked is [[var first], [var second], []] && first.RecordingId == original.Id &&
                second.RecordingId == original.Id && Math.Abs(first.Similarity - .8) < .001 &&
                Math.Abs(second.Similarity - .6) < .001,
                "batch matches retain query order and exclude negative, private and unapproved recordings");
        }
        var id = Convert.FromHexString(take.Id);
        Check.That(await store.ApproveClipAsync(id, default), "the take can be approved");
        if (vectors != null)
            Check.That((await vectors.MatchFoleyAsync(model, [[1, 0, 0]], default))[0] is [var best, _] &&
                best.RecordingId == take.Id, "an expressly approved excerpt can win a match");
        Check.That(await store.SetKeywordsAsync(id, "custom", default), "the take can be relabelled");
        Check.That(await store.ImportFoleyPacksAsync(index, default) == 0 &&
            await store.ListClipsAsync(take.Id, true, 0, 1, default) is [{ Keywords: "custom" }],
            "repeat sync retains manual changes");

        // A metadata-only refresh must not need to reopen either cached MP3.
        var refresh = Directory.CreateDirectory(Path.Combine(root, "refreshed")).FullName;
        var changed = manifest.Clips.Select(c => c with
        {
            CatId = "WATRLap", Subcategory = "Lapping", Title = "Gentle waves lapping",
            Keywords = "WATRLap stationcoast sheltered", CustomKeywords = "sheltered"
        }).ToArray();
        await File.WriteAllTextAsync(Path.Combine(refresh, "catalogue.json"),
            JsonSerializer.Serialize(manifest with { Clips = changed }));
        var updated = new FoleyPackIndex(refresh);
        Check.That(updated.Error is null && await store.ImportFoleyPacksAsync(updated, default) == 0 &&
            await store.ListClipsAsync("WATRLap sheltered", true, 0, 10, default) is [{ Prompt: "Gentle waves lapping" }] &&
            await store.ListClipsAsync(take.Id, true, 0, 1, default) is [{ Keywords: "custom", Prompt: "Gentle waves lapping" }],
            "updated classification and title preserve manual tags and approvals");
        var saved = await store.LocalFoleyIndexAsync(default);
        Check.That(saved?.Find(take.Id)?.Keywords == "custom" && saved.Find(restricted.Id)?.CatId == "WATRLap",
            "Studio sees edited shared tags and refreshed private metadata without duplicating media");
        if (vectors != null)
            Check.That((await vectors.MatchFoleyAsync(model, [[1, 0, 0]], default))[0].Count == 0,
                "stale vectors cannot place a recording after title or keyword changes");

        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var check = new NpgsqlCommand("""
            SELECT cat_id, start_ms, duration_ms, licence, provider_keywords, source_fingerprint
            FROM numa_reader.foley_pack_sources WHERE recording_id=$1
            """, db);
        check.Parameters.AddWithValue(id);
        await using var reader = await check.ExecuteReaderAsync();
        Check.That(await reader.ReadAsync() && reader.GetString(0) == changed[1].CatId &&
            reader.GetInt32(1) == take.StartMs && reader.GetInt32(2) == take.DurationMs && reader.GetString(3) == "CC0" &&
            reader.GetString(4) == changed[1].Keywords && reader.GetString(5) == original.SourceFingerprint,
            "the catalogue retains licensing, timing and classification data");
    }
}
