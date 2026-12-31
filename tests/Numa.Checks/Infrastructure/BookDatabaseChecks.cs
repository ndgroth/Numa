using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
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
        var older = Path.Combine(root.FullName, "older");
        var id = $"catalog-storage-check-{Guid.NewGuid():N}";
        var imageHash = RandomNumberGenerator.GetBytes(32);
        const string edition = "1.0.0";
        const string current = "1.0.10";
        try
        {
            var fixture = Program.Fixture("station");
            foreach (var destination in new[] { package, older })
            foreach (var source in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(destination, Path.GetRelativePath(fixture, source));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target);
            }
            var bookPath = Path.Combine(package, "book.json");
            var book = JsonNode.Parse(await File.ReadAllTextAsync(bookPath))!.AsObject();
            book["id"] = id;
            book["edition"] = edition;
            await File.WriteAllTextAsync(bookPath, book.ToJsonString());
            await File.WriteAllTextAsync(Path.Combine(package, "catalog.json"), """{"unlisted":true}""");
            await File.WriteAllTextAsync(Path.Combine(older, "catalog.json"), """{"unlisted":true}""");
            var cover = book["cover"]!.GetValue<string>();
            var expected = await File.ReadAllBytesAsync(Path.Combine(package, "assets", cover));
            await database.PublishEditionAsync(package);
            var stored = new BookCatalog();
            stored.Replace(await database.LoadTitleAsync(id, edition));
            var first = stored.Edition(id, edition);
            var estimates = await ProfileEstimateStoreChecks.WriteAsync(database, first);
            const string owner = "catalog-storage-check";
            var previous = PreviewNavigation.Open(first, first.StartReading(null));
            var oldId = previous.State.Id;
            await database.WriteAsync(owner, first, previous, null);
            await database.SaveMarkAsync(owner, oldId, 0, new(Guid.NewGuid(), 0, 0, 1, PersonalMarkKind.Note, "Place", "Arrival"), default);
            await database.GetOrCreateImageAsync(imageHash, _ => Task.FromResult(new CandidateImage(".png", [1, 2, 3])), default);
            Check.That(await database.GeneratedReadingImageAsync(owner, oldId, imageHash, default) is not null,
                "the original reading can access a cached image");

            book["edition"] = "1.0.2";
            await File.WriteAllTextAsync(bookPath, book.ToJsonString());
            await File.WriteAllTextAsync(Path.Combine(older, "book.json"), book.ToJsonString());
            await database.PublishEditionAsync(package);
            await Check.ThrowsAsync<KeyNotFoundException>(() => database.GetAsync(owner, oldId),
                "publishing a newer edition removes previous solo readings");
            Check.That(await database.GeneratedReadingImageAsync(owner, oldId, imageHash, default) is null &&
                await database.HasGeneratedImageAsync(imageHash, default) &&
                await database.BookAssetAsync(id, edition, cover) is null,
                "a retired reading loses image access while shared image bytes remain cached");
            stored.Replace(await database.LoadTitleAsync(id));
            var superseded = stored.Edition(id, "1.0.2");
            await ProfileEstimateStoreChecks.RetiredAsync(database, first, superseded, estimates);
            var pending = PreviewNavigation.Open(superseded, superseded.StartReading(null));
            await database.WriteAsync(owner, superseded, pending, null);
            book["edition"] = current;
            var firstScene = book["scenes"]!.AsArray()[0]!.AsObject();
            var revisedTitle = firstScene["title"]!.GetValue<string>() + " revised";
            firstScene["title"] = revisedTitle;
            await File.WriteAllTextAsync(bookPath, book.ToJsonString());
            var fingerprint = BookCatalog.LoadEditionFolder(package).Edition.PublicationFingerprint();
            await Check.ThrowsAsync<InvalidOperationException>(() => database.PublishEditionAsync(package, fingerprint, edition, first.Digest),
                "a stale shelf review cannot retire an intervening edition");
            Check.That((await database.GetAsync(owner, pending.State.Id)).Save.EditionDigest == superseded.Digest,
                "a failed publication leaves readings intact");
            await database.PublishEditionAsync(package, fingerprint, superseded.Book.Edition, superseded.Digest);
            await Check.ThrowsAsync<KeyNotFoundException>(() => database.GetAsync(owner, pending.State.Id),
                "reviewed publication retires the previous edition's readings");
            await Check.ThrowsAsync<InvalidOperationException>(() => database.PublishEditionAsync(older),
                "a single-package import cannot downgrade a title");

            var catalogue = new BookCatalog();
            catalogue.Replace(await database.LoadTitleAsync(id));
            var published = catalogue.Edition(id, current);
            var seed = PreviewNavigation.Open(published, published.StartReading(null));
            await database.WriteAsync(owner, published, seed, null);
            await database.ImportCatalogAsync(root.FullName);
            Directory.Move(package, Path.Combine(root.FullName, "removed-input"));
            await CheckReadingImageAsync(database, connection, owner, seed.State.Id);
            var coverBytes = await published.AssetBytesAsync(cover, database.BookAssetAsync, default);
            Check.That(published.DatabaseBacked && coverBytes is not null && coverBytes.SequenceEqual(expected) &&
                StoryEngine.Available(published.Book, published.StartReading(null)).Count > 0,
                "the PostgreSQL edition opens its story and loads its artwork after the import directory is removed");
            var retained = (await database.LoadCatalogAsync()).Where(row => row.Id == id).ToArray();
            catalogue.Replace(retained);
            Check.That(catalogue.EditionCount == 1 && catalogue.Edition(id, current).Digest == published.Digest &&
                catalogue.Edition(id, current).Book.Scenes[0].Title == revisedTitle,
                "bulk reimport retains only the numerically latest unlisted edition, scene chunks and asset hashes");
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, false);
            var reader = new ReaderLibrary(catalogue, database, new TestIdentity(owner), writer, menus);
            var view = await reader.GetAsync(seed.State.Id);
            var choice = view.Choices[0];
            var expectedTurn = await PreviewNavigation.AdvanceAsync(published, seed, choice.Id, null, () => null);
            var committed = await reader.ChooseAsync(view.Id, view.Revision, choice.Id, view.SubmissionId);
            var reloaded = await database.GetAsync(owner, view.Id);
            Check.That(reloaded.Save.EditionDigest == published.Digest && committed.Choices.SequenceEqual(expectedTurn.Moments[^1].Menu!) &&
                committed.History[^1].Text == expectedTurn.Moments[^1].Text && provider.Calls == 0,
                "reimporting the current edition preserves its reading and deterministic next turn");
            await Check.ThrowsAsync<InvalidOperationException>(() => database.WriteAsync(owner, superseded,
                PreviewNavigation.Open(superseded, superseded.StartReading(null)), null), "a stale catalogue cannot start a reading on a retired edition");
            await using var verify = new NpgsqlConnection(connection);
            await verify.OpenAsync();
            await using var payloads = new NpgsqlCommand("""
                SELECT count(*) FROM numa_reader.book_file_payloads WHERE book_id=$1 AND content_hash=$2
                """, verify);
            payloads.Parameters.AddWithValue(id);
            payloads.Parameters.AddWithValue(SHA256.HashData(expected));
            Check.That((long)(await payloads.ExecuteScalarAsync())! == 1, "the retained edition keeps one copy of the unchanged cover");
            await using var removed = new NpgsqlCommand("""
                SELECT NOT EXISTS (SELECT 1 FROM numa_reader.personal_notes WHERE reading_id=$2)
                    AND NOT EXISTS (SELECT 1 FROM numa_reader.profile_estimates WHERE book_id=$1)
                    AND NOT EXISTS (SELECT 1 FROM numa_reader.profile_author_settings WHERE book_id=$1)
                    AND NOT EXISTS (SELECT 1 FROM numa_reader.book_file_payloads p WHERE p.book_id=$1 AND NOT EXISTS (
                        SELECT 1 FROM numa_reader.book_files f WHERE f.book_id=p.book_id
                            AND f.content_hash=p.content_hash AND f.content IS NULL))
                """, verify);
            removed.Parameters.AddWithValue(id);
            removed.Parameters.AddWithValue(oldId);
            Check.That(await removed.ExecuteScalarAsync() is true, "retirement removes old notes and unreferenced scene and asset payloads");
            await verify.CloseAsync();
            await CheckPackagedTeasersAsync(database, older, book, owner, connection);
            Console.WriteLine("Passed PostgreSQL publication, current reading retention and retirement of previous editions.");
        }
        finally
        {
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var clean = new NpgsqlCommand("""
                DELETE FROM numa_reader.generated_images WHERE request_hash=@image;
                DELETE FROM numa_reader.readings WHERE book_id=@book;
                DELETE FROM numa_reader.managed_book_editions WHERE book_id=@book;
                WITH removed AS (DELETE FROM numa_reader.book_editions WHERE book_id=@book RETURNING book_id)
                UPDATE numa_reader.catalog_revision SET revision=revision+1 WHERE id=true AND EXISTS (SELECT 1 FROM removed);
                DELETE FROM numa_reader.book_file_payloads WHERE book_id=@book;
                """, db);
            clean.Parameters.AddWithValue("book", id);
            clean.Parameters.AddWithValue("image", imageHash);
            await clean.ExecuteNonQueryAsync();
            root.Delete(recursive: true);
        }
    }

    private static async Task CheckPackagedTeasersAsync(PostgresReadingStore database, string folder, JsonObject book,
        string owner, string connection)
    {
        var id = book["id"]!.GetValue<string>();
        const string edition = "2.0.0";
        book["edition"] = edition;
        await File.WriteAllTextAsync(Path.Combine(folder, "book.json"), book.ToJsonString());
        await File.WriteAllTextAsync(Path.Combine(folder, "catalog.json"), "{}");
        var media = Directory.CreateDirectory(Path.Combine(folder, TeaserSequence.DirectoryName)).FullName;
        using var jpeg = new MemoryStream();
        new StbImageWriteSharp.ImageWriter().WriteJpg(new byte[3], 1, 1, StbImageWriteSharp.ColorComponents.RedGreenBlue, jpeg, 90);
        var poster = jpeg.ToArray();
        var clip = "....ftypisom"u8.ToArray();
        var subtitles = "WEBVTT\n\n00:00:00.250 --> 00:00:02.500\nAll aboard."u8.ToArray();
        var posterHash = Convert.ToHexString(SHA256.HashData(poster));
        var clipHash = Convert.ToHexString(SHA256.HashData(clip));
        var subtitleHash = Convert.ToHexString(SHA256.HashData(subtitles));
        await File.WriteAllBytesAsync(Path.Combine(media, "scene-7.jpg"), poster);
        await File.WriteAllBytesAsync(Path.Combine(media, "scene-7.mp4"), clip);
        await File.WriteAllBytesAsync(Path.Combine(media, "subtitles.vtt"), subtitles);
        Task SaveSequenceAsync(string? videoHash, TeaserIntro? intro = null) =>
            File.WriteAllBytesAsync(Path.Combine(media, TeaserSequence.Manifest), JsonSerializer.SerializeToUtf8Bytes(
                new TeaserSequence(intro == null ? 1 : 2, id, [new(7, "Departure", posterHash, videoHash)]) { Intro = intro },
                JsonSerializerOptions.Web));

        await SaveSequenceAsync(clipHash, new TeaserIntro(SubtitlesSha256: subtitleHash));
        var reviewed = BookCatalog.LoadEditionFolder(folder).Edition;
        var fingerprint = reviewed.PublicationFingerprint();
        await database.PublishEditionAsync(folder, fingerprint);
        var catalog = new BookCatalog();
        catalog.Replace(await database.LoadTitleAsync(id));
        var live = catalog.Current(id);
        Check.That(live.Teaser is { Version: 3 } && live.TeaserSlides is [{ Text: "Departure", VideoUrl: not null,
                Intro: { VoiceoverUrl: null, ScoreUrl: null, SubtitlesUrl: not null } }] &&
            live.TeaserSlides.SequenceEqual(reviewed.TeaserSlides) && live.PublicationFingerprint() == fingerprint &&
            (await database.EditionTeaserMediaAsync(id, edition, 7, posterHash, false, default))?.SequenceEqual(poster) == true &&
            (await database.EditionTeaserMediaAsync(id, edition, 7, clipHash, true, default))?.SequenceEqual(clip) == true,
            "a listed package projects its reviewed poster and clip from PostgreSQL");
        Check.That((await database.EditionTeaserTrackAsync(id, edition, "subtitles.vtt", subtitleHash, default))
                ?.SequenceEqual(subtitles) == true &&
            await database.EditionTeaserTrackAsync(id, edition, "subtitles.vtt", clipHash, default) is null &&
            await database.EditionTeaserTrackAsync(id, edition, "scene-7.mp4", clipHash, default) is null,
            "only a declared intro track with a matching digest can be served");
        var reading = PreviewNavigation.Open(live, live.StartReading(null));
        await database.WriteAsync(owner, live, reading, null);

        // The clip remains on disk but is no longer approved for this edition.
        await SaveSequenceAsync(null);
        var revised = BookCatalog.LoadEditionFolder(folder).Edition;
        Check.That(revised.Digest == live.Digest && revised.PublicationFingerprint() != fingerprint,
            "changing only approved media invalidates publication review without changing the reading digest");
        await Check.ThrowsAsync<InvalidDataException>(() => database.PublishEditionAsync(folder, fingerprint),
            "a stale review cannot withdraw a public clip");
        Check.That(await database.EditionTeaserMediaAsync(id, edition, 7, clipHash, true, default) is not null,
            "a rejected publication preserves the previous clip");
        await database.PublishEditionAsync(folder, revised.PublicationFingerprint(), edition, live.Digest);
        catalog.Replace(await database.LoadTitleAsync(id));
        Check.That(catalog.Current(id).TeaserSlides is [{ VideoUrl: null, Intro: null }] &&
            await database.EditionTeaserMediaAsync(id, edition, 7, clipHash, true, default) is null &&
            await database.EditionTeaserTrackAsync(id, edition, "subtitles.vtt", subtitleHash, default) is null &&
            (await database.GetAsync(owner, reading.State.Id)).Save.EditionDigest == live.Digest,
            "same-edition replacement retires undeclared film and subtitle media and keeps the reading");

        var mirror = Path.Combine(Path.GetDirectoryName(folder)!, "development");
        var config = new ConfigurationManager { ["Numa:Data:Path"] = mirror };
        await using var local = new PostgresReadingStore(connection, config);
        await local.RefreshDevelopmentPackageAsync(id);
        var title = Path.Combine(mirror, "books", id);
        var old = Path.Combine(title, edition);
        var privateNote = Path.Combine(old, "notes.txt");
        await File.WriteAllTextAsync(privateNote, "Independent work");
        book["edition"] = "2.0.1";
        await File.WriteAllTextAsync(Path.Combine(folder, "book.json"), book.ToJsonString());
        await local.PublishEditionAsync(folder);
        Check.That(File.Exists(Path.Combine(title, "2.0.1", "book.json")) &&
            Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories).SequenceEqual([privateNote]) &&
            !Directory.Exists(Path.Combine(mirror, "local", "archives")),
            "retiring a deployment leaves independent work and no prior book or archive");
        catalog.Replace(await database.LoadTitleAsync(id));
        Check.That(catalog.Current(id).Teaser is { Edition: "2.0.1" } &&
            await database.EditionTeaserMediaAsync(id, edition, 7, posterHash, false, default) is null &&
            await database.EditionTeaserMediaAsync(id, "2.0.1", 7, posterHash, false, default) is not null,
            "the replacement edition rebinds the portable sequence and retires the old poster URL");
        await Check.ThrowsAsync<KeyNotFoundException>(() => database.GetAsync(owner, reading.State.Id),
            "a new edition with the same poster still retires the superseded reading");
    }

    private static async Task CheckGeneratedSoundsAsync(PostgresReadingStore database,string connection)
    {
        await SoundBudgetChecks.CheckPostgresAsync(database,connection);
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

    private static async Task CheckReadingImageAsync(PostgresReadingStore database, string connection, string owner, Guid reading)
    {
        var hash = RandomNumberGenerator.GetBytes(32);
        try
        {
            var image = await database.GetOrCreateImageAsync(hash, _ => Task.FromResult(new CandidateImage(".png", [1, 2, 3])), default);
            Check.That(await database.GeneratedReadingImageAsync(owner, reading, hash, default) is { } own &&
                own.Bytes.SequenceEqual(image.Bytes) &&
                await database.GeneratedReadingImageAsync(owner, Guid.NewGuid(), hash, default) == null &&
                await database.GeneratedReadingImageAsync(owner + "-other", reading, hash, default) == null,
                "a cached image requires a current reading owned by the requesting account");
        }
        finally
        {
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var clean = new NpgsqlCommand("DELETE FROM numa_reader.generated_images WHERE request_hash=$1", db);
            clean.Parameters.AddWithValue(hash);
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

            var textId = Guid.NewGuid();
            var textInput = input.CreateSubdirectory("catalogue").FullName;
            var textRestore = restored.CreateSubdirectory("catalogue").FullName;
            File.Copy(Path.Combine(input.FullName, "project.json"), Path.Combine(textInput, "project.json"));
            File.Copy(Path.Combine(input.FullName, "source.json"), Path.Combine(textInput, "source.json"));
            var text = System.Text.Encoding.UTF8.GetBytes(new string('a', 1024 * 1024 - 1) + "épilogue");
            Task<bool> RegisterTextAsync() => database.RegisterUploadAsync(textId, owner, "Catalogue sample", "Test author", 500,
                Convert.ToHexString(SHA256.HashData(text)), textInput);
            await Check.ThrowsAsync<InvalidDataException>(RegisterTextAsync, "a missing original cannot be queued");
            await File.WriteAllBytesAsync(Path.Combine(textInput, "original.txt"), text);
            await File.WriteAllTextAsync(Path.Combine(textInput, "original.pdf"), "second original");
            await Check.ThrowsAsync<InvalidDataException>(RegisterTextAsync, "a manuscript cannot have two originals");
            File.Delete(Path.Combine(textInput, "original.pdf"));
            Check.That(await RegisterTextAsync(), "registration rolls back invalid uploads and accepts a catalogue text");
            await database.RestoreUploadInputsAsync(textId, textRestore, default);
            Check.That((await File.ReadAllBytesAsync(Path.Combine(textRestore, "original.txt"))).SequenceEqual(text) &&
                !File.Exists(Path.Combine(textRestore, "original.pdf")) && Directory.GetFiles(textRestore).Length == 3,
                "recovery preserves UTF-8 across parts without requiring a PDF or attachments");
        }
        finally
        {
            await database.DeleteAccountAsync(owner);
            input.Delete(recursive:true);
            restored.Delete(recursive:true);
        }
    }
}
