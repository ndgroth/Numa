using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Npgsql;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class BookDatabaseChecks
{
    internal static async Task RunAsync(PostgresReadingStore database,string connection)
    {
        await database.InitializeCatalogAsync();
        await CheckSharedImagesAsync(database,connection);
        await CheckGeneratedSoundsAsync(database,connection);
        await CheckManuscriptRecoveryAsync(database);
        await CheckPublishedPackageAsync(database, connection);
        Console.WriteLine("Passed shared image and sound generation, prompt revision and recovery of upload inputs from PostgreSQL.");
    }

    internal static async Task CheckPublishedPackageAsync(PostgresReadingStore database, string connection)
    {
        var root = Directory.CreateTempSubdirectory("numa-catalog-storage-");
        var package = Path.Combine(root.FullName, "input");
        var id = $"catalog-storage-check-{Guid.NewGuid():N}";
        const string edition = "1.0.0";
        try
        {
            var fixture = Program.Fixture("station");
            foreach (var source in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(package, Path.GetRelativePath(fixture, source));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target);
            }
            var bookPath = Path.Combine(package, "book.json");
            var book = JsonNode.Parse(await File.ReadAllTextAsync(bookPath))!.AsObject();
            book["id"] = id;
            await File.WriteAllTextAsync(bookPath, book.ToJsonString());
            await File.WriteAllTextAsync(Path.Combine(package, "catalog.json"), """{"unlisted":true}""");
            var cover = book["cover"]!.GetValue<string>();
            var expected = await File.ReadAllBytesAsync(Path.Combine(package, "assets", cover));
            var originalBytes = await File.ReadAllBytesAsync(bookPath);
            await database.PublishEditionAsync(package);
            var stored = new BookCatalog();
            stored.Replace(await database.LoadTitleAsync(id, edition));
            var pinned = stored.Edition(id, edition);
            const string owner = "catalog-storage-check";
            var seed = PreviewNavigation.Open(pinned, pinned.StartReading(null));
            await database.WriteAsync(owner, pinned, seed, null);
            book["edition"] = "1.0.1";
            await File.WriteAllTextAsync(bookPath, book.ToJsonString());
            await database.PublishEditionAsync(package);
            stored.Replace(await database.LoadTitleAsync(id));
            var superseded = stored.Edition(id, "1.0.1");
            book["edition"] = "1.0.2";
            var firstScene = book["scenes"]!.AsArray()[0]!.AsObject();
            var revisedTitle = firstScene["title"]!.GetValue<string>() + " revised";
            firstScene["title"] = revisedTitle;
            await File.WriteAllTextAsync(bookPath, book.ToJsonString());
            await database.PublishEditionAsync(package, replaceCurrent: true);
            Directory.Move(package, Path.Combine(root.FullName, "removed-input"));

            var catalogue = new BookCatalog();
            catalogue.Replace(await database.LoadTitleAsync(id, edition));
            var published = catalogue.Edition(id, edition);
            var coverBytes = await published.AssetBytesAsync(cover, database.BookAssetAsync, default);
            Check.That(published.DatabaseBacked && coverBytes is not null && coverBytes.SequenceEqual(expected) &&
                StoryEngine.Available(published.Book, published.StartReading(null)).Count > 0,
                "the PostgreSQL edition opens its story and loads its artwork after the import directory is removed");
            var latest = await database.LoadTitleAsync(id);
            Check.That(latest.Single().Edition == "1.0.2" && (await database.LoadTitleAsync(id, "1.0.1")).Count == 0 &&
                (await database.LoadTitleAsync(id, edition)).Single().Book.SequenceEqual(originalBytes) &&
                (await database.BookAssetAsync(id, "1.0.2", cover))!.SequenceEqual(expected),
                "publication removes unused previous editions and preserves readings pinned to their original edition");
            stored.Replace(latest);
            Check.That(stored.Edition(id, "1.0.2").Book.Scenes[0].Title == revisedTitle, "the latest edition loads its changed scene bytes");
            catalogue.Replace([.. latest, .. await database.LoadTitleAsync(id, edition)]);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, false);
            var reader = new ReaderLibrary(catalogue, database, new TestIdentity(owner), writer, menus);
            var pinnedView = await reader.GetAsync(seed.State.Id);
            var choice = pinnedView.Choices[0];
            var expectedTurn = await PreviewNavigation.AdvanceAsync(pinned, seed, choice.Id, null, () => null);
            var committed = await reader.ChooseAsync(pinnedView.Id, pinnedView.Revision, choice.Id, pinnedView.SubmissionId);
            var reloaded = await database.GetAsync(owner, pinnedView.Id);
            Check.That(reloaded.Save.EditionDigest == pinned.Digest && committed.Choices.SequenceEqual(expectedTurn.Moments[^1].Menu!) &&
                committed.History[^1].Text == expectedTurn.Moments[^1].Text && provider.Calls == 0,
                "a persisted reading reopens on its original edition and commits the same next turn after publication");
            await Check.ThrowsAsync<InvalidOperationException>(() => database.WriteAsync("catalog-storage-check", superseded,
                PreviewNavigation.Open(superseded, superseded.StartReading(null)), null), "a stale catalogue cannot start a reading on a retired edition");
            await using var verify = new NpgsqlConnection(connection);
            await verify.OpenAsync();
            await using var payloads = new NpgsqlCommand("""
                SELECT count(*) FROM numa_reader.book_file_payloads WHERE book_id=$1 AND content_hash=$2
                """, verify);
            payloads.Parameters.AddWithValue(id);
            payloads.Parameters.AddWithValue(SHA256.HashData(expected));
            Check.That((long)(await payloads.ExecuteScalarAsync())! == 1, "both retained editions share one copy of the unchanged cover");
            await using var sharedScenes = new NpgsqlCommand("""
                SELECT count(*) FROM numa_reader.book_files f JOIN numa_reader.book_files g
                  ON f.book_id=g.book_id AND f.kind=g.kind AND f.name=g.name AND f.content_hash=g.content_hash
                WHERE f.book_id=$1 AND f.kind='scene' AND f.edition='1.0.0' AND g.edition='1.0.2'
                """, verify);
            sharedScenes.Parameters.AddWithValue(id);
            Check.That((long)(await sharedScenes.ExecuteScalarAsync())! == book["scenes"]!.AsArray().Count - 1,
                "the revision shares all scene payloads except the one that changed");
            Console.WriteLine("Passed PostgreSQL publication, shared file payloads and retirement of unused editions.");
        }
        finally
        {
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var clean = new NpgsqlCommand("""
                DELETE FROM numa_reader.readings WHERE book_id=@book;
                DELETE FROM numa_reader.managed_book_editions WHERE book_id=@book;
                WITH removed AS (DELETE FROM numa_reader.book_editions WHERE book_id=@book RETURNING book_id)
                UPDATE numa_reader.catalog_revision SET revision=revision+1 WHERE id=true AND EXISTS (SELECT 1 FROM removed);
                DELETE FROM numa_reader.book_file_payloads WHERE book_id=@book;
                """, db);
            clean.Parameters.AddWithValue("book", id);
            await clean.ExecuteNonQueryAsync();
            root.Delete(recursive: true);
        }
    }

    private static async Task CheckGeneratedSoundsAsync(PostgresReadingStore database,string connection)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var planKey = RandomNumberGenerator.GetBytes(32);
        const string original = "Stiletto footsteps on marble";
        const string revised = "Four stiletto footsteps on marble with a short echo";
        var prompts = new List<string>();
        await using var bundled = SoundPlayback.OpenBundled("footsteps-1.mp3")!;
        using var sample = new MemoryStream();
        await bundled.CopyToAsync(sample);
        var audio = sample.ToArray();
        Task<GeneratedSound?> Generate(string prompt,CancellationToken token)
        {
            prompts.Add(prompt);
            return Task.FromResult<GeneratedSound?>(new(ContextSoundEffects.DefaultModel,audio));
        }
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        try
        {
            Check.That((await database.GetAllModelSettingsAsync())[StoryTask.SoundEffects].Model.Length > 0,
                "the database provisions an independent sound-effects task");
            var first = await database.ResolveSoundAsync(key,original,Generate,default);
            Check.That(first is not null && (await database.SoundAsync(first,default))!.SequenceEqual(audio) &&
                (await database.ResolveSoundAsync(key,original,null,default))!.SequenceEqual(first),
                "the database returns the same saved MP3 for a replay");
            var originalPlan = new SoundPlaylist([],[]) { Layers = [new("detail",[Convert.ToHexString(first!)],"background","loop",.6,true)] };
            await database.SaveSoundPlanAsync(planKey,originalPlan,default);
            var repeatedPlan = await database.SaveSoundPlanAsync(planKey,new([],[]),default);
            Check.That(repeatedPlan.Layers.Single().Files.SequenceEqual(originalPlan.Layers[0].Files) &&
                (await database.FindSoundPlanAsync(planKey,default))?.Layers.Single().Key == "detail",
                "the saved generated mix survives later concurrent plans for the same passage");
            await using var update = new NpgsqlCommand("UPDATE numa_reader.generated_sound_prompts SET prompt=$2 WHERE context_hash=$1",db);
            update.Parameters.AddWithValue(key);
            update.Parameters.AddWithValue(revised);
            await update.ExecuteNonQueryAsync();
            Check.That(await database.ResolveSoundAsync(key,original,null,default) is null,
                "an edited prompt invalidates the current clip immediately");
            await using var another = new PostgresReadingStore(connection);
            var results = await Task.WhenAll(database.ResolveSoundAsync(key,original,Generate,default),
                another.ResolveSoundAsync(key,original,Generate,default));
            var second = results[0]!;
            Check.That(second.SequenceEqual(results[1]!) && !second.SequenceEqual(first!) &&
                prompts.SequenceEqual([original,revised]) && (await database.SoundAsync(first!,default))!.SequenceEqual(audio),
                "a database edit generates one new clip, while the earlier recording remains addressable");
            await update.ExecuteNonQueryAsync();
            Check.That((await another.ResolveSoundAsync(key,original,null,default))!.SequenceEqual(second),
                "a no-op prompt edit retains its recording");
            await using var audit = new NpgsqlCommand("""
                SELECT prompt FROM numa_reader.generated_sounds WHERE context_hash=$1 ORDER BY prompt_revision
                """,db);
            audit.Parameters.AddWithValue(key);
            await using var rows = await audit.ExecuteReaderAsync();
            var stored = new List<string>();
            while (await rows.ReadAsync()) stored.Add(rows.GetString(0));
            Check.That(stored.SequenceEqual(prompts),"each MP3 retains the exact prompt used to render it");
        }
        finally
        {
            await using var clean = new NpgsqlCommand("""
                WITH removed AS (DELETE FROM numa_reader.generated_sound_prompts WHERE context_hash=$1)
                DELETE FROM numa_reader.generated_sound_plans WHERE context_hash=$2
                """,db);
            clean.Parameters.AddWithValue(key);
            clean.Parameters.AddWithValue(planKey);
            await clean.ExecuteNonQueryAsync();
        }
    }

    private static async Task CheckSharedImagesAsync(PostgresReadingStore database,string connection)
    {
        var key = SHA256.HashData(Guid.NewGuid().ToByteArray());
        var retryKey = SHA256.HashData(Guid.NewGuid().ToByteArray());
        var calls = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        async Task<CandidateImage> GenerateAsync(CancellationToken token)
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await complete.Task.WaitAsync(token);
            return new(".png",[2,3,5]) { CostUsd = 0.1m };
        }

        try
        {
            await using var otherProcess = new PostgresReadingStore(connection);
            var first = database.GetOrCreateImageAsync(key,GenerateAsync,stop.Token);
            await entered.Task.WaitAsync(stop.Token);
            var second = otherProcess.GetOrCreateImageAsync(key,GenerateAsync,stop.Token);
            complete.SetResult();
            var images = await Task.WhenAll(first,second);
            Check.That(calls == 1 && images.Count(image => image.Reused) == 1 &&
                images[0].Bytes.SequenceEqual(images[1].Bytes),"matching readers share one provider call and identical stored bytes");
            var subsequent = await otherProcess.GetOrCreateImageAsync(key,_ => throw new InvalidOperationException("Cache miss"),stop.Token);
            Check.That(subsequent.Reused && subsequent.CostUsd is null && await otherProcess.HasGeneratedImageAsync(key,stop.Token) &&
                (await otherProcess.GeneratedImageAsync(key,stop.Token))!.Bytes.SequenceEqual(subsequent.Bytes),
                "a new process serves the durable image without a new generation charge");

            await Check.ThrowsAsync<IOException>(() => database.GetOrCreateImageAsync(retryKey,
                _ => throw new IOException("Provider failed"),stop.Token),"failed generation rolls back instead of caching an incomplete asset");
            var retry = await database.GetOrCreateImageAsync(retryKey,GenerateAsync,stop.Token);
            Check.That(!retry.Reused && calls == 2,"a later request can retry a failed generation");
        }
        finally
        {
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var clean = new NpgsqlCommand("DELETE FROM numa_reader.generated_images WHERE request_hash IN ($1,$2)",db);
            clean.Parameters.AddWithValue(key);
            clean.Parameters.AddWithValue(retryKey);
            await clean.ExecuteNonQueryAsync();
        }
    }

    internal static async Task CheckManuscriptRecoveryAsync(PostgresReadingStore database)
    {
        var input = Directory.CreateTempSubdirectory("numa-database-input-");
        var restored = Directory.CreateTempSubdirectory("numa-database-restore-");
        var owner = "upload-storage-"+Guid.NewGuid().ToString("N");
        await database.CreateAccountAsync(owner,"Database upload check",$"{owner}@example.invalid","FR","test",null,[]);
        try
        {
            var id = Guid.NewGuid();
            var original = RandomNumberGenerator.GetBytes(2 * 1024 * 1024 + 17);
            var artwork = RandomNumberGenerator.GetBytes(1024 * 1024 + 29);
            var cast = RandomNumberGenerator.GetBytes(1024 * 1024 + 19);
            await File.WriteAllBytesAsync(Path.Combine(input.FullName, PersonalUploadInput.CastPackage), cast);
            await File.WriteAllBytesAsync(Path.Combine(input.FullName,"original.pdf"),original);
            await File.WriteAllBytesAsync(Path.Combine(input.FullName, PersonalUploadInput.ApprovedArtwork), artwork);
            await File.WriteAllTextAsync(Path.Combine(input.FullName,"project.json"),"{\"title\":\"Stored sample\"}");
            await File.WriteAllTextAsync(Path.Combine(input.FullName,"source.json"),"{\"chapters\":[]}");
            Check.That(await database.RegisterUploadAsync(id,owner,"Stored sample","Test author",500,
                Convert.ToHexString(SHA256.HashData(original)),input.FullName),"the upload and its source become durable together");
            await database.RestoreUploadInputsAsync(id,restored.FullName,default);
            Check.That((await File.ReadAllBytesAsync(Path.Combine(restored.FullName, PersonalUploadInput.CastPackage))).SequenceEqual(cast),
                "the optional cast archive survives a multi-part database restore");
            Check.That((await File.ReadAllBytesAsync(Path.Combine(restored.FullName,"original.pdf"))).SequenceEqual(original),
                "multi-part uploads are restored without the original upload directory");
            Check.That((await File.ReadAllBytesAsync(Path.Combine(restored.FullName, PersonalUploadInput.ApprovedArtwork))).SequenceEqual(artwork),
                "the optional approved artwork is restored with the original PDF");
            var project = Path.Combine(restored.FullName,"project.json");
            await File.WriteAllTextAsync(project,"updated working draft");
            File.Delete(Path.Combine(restored.FullName,"source.json"));
            await database.RestoreUploadInputsAsync(id,restored.FullName,default);
            Check.That(await File.ReadAllTextAsync(project) == "updated working draft" &&
                File.Exists(Path.Combine(restored.FullName,"source.json")),"recovery repairs missing inputs and preserves active work");
        }
        finally
        {
            await database.DeleteAccountAsync(owner);
            input.Delete(recursive:true);
            restored.Delete(recursive:true);
        }
    }
}
