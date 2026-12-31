using System.Security.Cryptography;
using Npgsql;
using NpgsqlTypes;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IEditionEditorialFiles
{
    private readonly SemaphoreSlim catalogSchema = new(1, 1);
    private volatile bool catalogReady;

    private async Task EnsureCatalogAsync(NpgsqlConnection connection, CancellationToken token = default)
    {
        if (catalogReady) return;
        await EnsureAccountsAsync(connection, token);
        await catalogSchema.WaitAsync(token);
        try
        {
            if (catalogReady) return;
            await using var tx = await connection.BeginTransactionAsync(token);
            await using var schema = new NpgsqlCommand("""
                SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.catalog.v2', 0))
                """, connection, tx);
            await schema.ExecuteNonQueryAsync(token);
            await using var command = new NpgsqlCommand("""
                CREATE TABLE IF NOT EXISTS numa_reader.shop_previews (
                    id text PRIMARY KEY, position integer NOT NULL, metadata text NOT NULL,
                    cover bytea NOT NULL, first_scene bytea NOT NULL, second_scene bytea NOT NULL);
                ALTER TABLE numa_reader.shop_previews ADD COLUMN IF NOT EXISTS third_scene bytea;
                CREATE TABLE IF NOT EXISTS numa_reader.shop_preview_photos (
                    preview_id text NOT NULL REFERENCES numa_reader.shop_previews(id) ON DELETE CASCADE,
                    scene integer NOT NULL CHECK (scene > 3), photo bytea NOT NULL,
                    PRIMARY KEY (preview_id, scene));
                CREATE TABLE IF NOT EXISTS numa_reader.shop_preview_clips (
                    preview_id text NOT NULL REFERENCES numa_reader.shop_previews(id) ON DELETE CASCADE,
                    scene integer NOT NULL CHECK (scene BETWEEN 1 AND 8),
                    content_hash bytea NOT NULL, content bytea NOT NULL,
                    PRIMARY KEY (preview_id, scene));
                CREATE TABLE IF NOT EXISTS numa_reader.book_editions (
                    book_id text NOT NULL, edition text NOT NULL, book_bytes bytea NOT NULL, world_bytes bytea NOT NULL,
                    metadata_bytes bytea NOT NULL, digest text NOT NULL, PRIMARY KEY(book_id, edition));
                CREATE TABLE IF NOT EXISTS numa_reader.profile_estimates (
                    book_id text NOT NULL, edition text NOT NULL, digest text NOT NULL,
                    analysis_version text NOT NULL CHECK (length(analysis_version) BETWEEN 1 AND 128),
                    actor_id text NOT NULL CHECK (actor_id<>''), target_id text NOT NULL CHECK (target_id<>actor_id),
                    chapter integer NOT NULL CHECK (chapter>=0),
                    points jsonb NOT NULL CHECK (jsonb_typeof(points)='array' AND jsonb_array_length(points)<=41
                        AND octet_length(points::text)<=131072),
                    PRIMARY KEY(book_id, edition, digest, analysis_version, actor_id, target_id, chapter),
                    FOREIGN KEY(book_id, edition) REFERENCES numa_reader.book_editions ON DELETE CASCADE);
                CREATE TABLE IF NOT EXISTS numa_reader.profile_author_settings (
                    book_id text NOT NULL, edition text NOT NULL, digest text NOT NULL,
                    revision bigint NOT NULL CHECK (revision>0),
                    points jsonb NOT NULL CHECK (jsonb_typeof(points)='array' AND jsonb_array_length(points)<=2048
                        AND octet_length(points::text)<=2097152),
                    PRIMARY KEY(book_id, edition, digest),
                    FOREIGN KEY(book_id, edition) REFERENCES numa_reader.book_editions ON DELETE CASCADE);
                ALTER TABLE numa_reader.profile_author_settings ADD COLUMN IF NOT EXISTS discoveries jsonb
                    NOT NULL DEFAULT '[]'::jsonb CHECK (jsonb_typeof(discoveries)='array'
                        AND jsonb_array_length(discoveries)<=128 AND octet_length(discoveries::text)<=2097152);
                CREATE TABLE IF NOT EXISTS numa_reader.book_files (
                    book_id text NOT NULL, edition text NOT NULL, kind text NOT NULL, name text NOT NULL, content bytea,
                    content_hash bytea NOT NULL, PRIMARY KEY(book_id, edition, kind, name),
                    FOREIGN KEY(book_id, edition) REFERENCES numa_reader.book_editions ON DELETE CASCADE);
                CREATE TABLE IF NOT EXISTS numa_reader.book_file_payloads (
                    book_id text NOT NULL, content_hash bytea NOT NULL CHECK (octet_length(content_hash)=32), content bytea NOT NULL,
                    PRIMARY KEY(book_id, content_hash));
                CREATE TABLE IF NOT EXISTS numa_reader.managed_book_editions (book_id text PRIMARY KEY);
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM pg_catalog.pg_attribute
                        WHERE attrelid='numa_reader.book_files'::regclass AND attname='content' AND attnotnull) THEN
                        ALTER TABLE numa_reader.book_files ALTER COLUMN content DROP NOT NULL;
                    END IF;
                END $$;
                CREATE INDEX IF NOT EXISTS book_files_inline_hash ON numa_reader.book_files(book_id, content_hash) WHERE content IS NOT NULL;
                CREATE TABLE IF NOT EXISTS numa_reader.world_entries (
                    book_id text NOT NULL, edition text NOT NULL, entry_id text NOT NULL, kind text NOT NULL,
                    name text NOT NULL, description text NOT NULL, search_vector tsvector NOT NULL,
                    PRIMARY KEY(book_id, edition, entry_id),
                    FOREIGN KEY(book_id, edition) REFERENCES numa_reader.book_editions ON DELETE CASCADE);
                CREATE INDEX IF NOT EXISTS world_entries_search ON numa_reader.world_entries USING gin(search_vector);
                CREATE INDEX IF NOT EXISTS readings_catalog_book ON numa_reader.readings(book_id);
                CREATE INDEX IF NOT EXISTS shared_readings_catalog_book ON numa_reader.shared_readings(book_id, edition);
                """, connection, tx);
            await command.ExecuteNonQueryAsync(token);
            await EnsureSoundPerformancesAsync(connection,tx);
            await tx.CommitAsync(token);
            catalogReady = true;
        }
        finally { catalogSchema.Release(); }
    }

    public async Task InitializeCatalogAsync(CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
    }

    public async Task ImportCatalogAsync(string directory, Func<PublishedBook, CancellationToken, Task>? prepare = null)
    {
        // Validate each package once and include unlisted titles. An earlier
        // folder must never replace a newer edition, even temporarily.
        var latest = new Dictionary<string, (Version Version, string Folder, PublishedBook Book)>(StringComparer.Ordinal);
        var seen = new HashSet<(string Id, Version Version)>();
        foreach (var bookPath in Directory.EnumerateFiles(directory, "book.json", SearchOption.AllDirectories).Order())
        {
            var folder = Path.GetDirectoryName(bookPath)!;
            var (book, _) = BookCatalog.LoadEditionFolder(folder);
            var id = book.Book.Id;
            var version = Version.Parse(book.Book.Edition);
            if (!seen.Add((id, version)))
                throw new InvalidDataException($"Duplicate edition {version} for {id}.");
            if (!latest.TryGetValue(id, out var previous) || version > previous.Version)
                latest[id] = (version, folder, book);
        }
        if (latest.Count == 0) throw new InvalidOperationException($"No book editions found in {directory}.");
        foreach (var (_, folder, book) in latest.Values)
            await PublishEditionAsync(folder, book, prepare: prepare);
    }

    public async Task<long> CatalogCountAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM numa_reader.book_editions", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    public async Task<long> CatalogRevisionAsync(CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand("SELECT revision FROM numa_reader.catalog_revision WHERE id=true", connection);
        return (long)(await command.ExecuteScalarAsync(token))!;
    }

    private static async Task AdvanceCatalogRevisionAsync(NpgsqlConnection connection, NpgsqlTransaction tx)
    {
        await using var command = new NpgsqlCommand("UPDATE numa_reader.catalog_revision SET revision=revision+1 WHERE id=true", connection, tx);
        await command.ExecuteNonQueryAsync();
    }

    public Task PublishEditionAsync(string folder, string? expectedFingerprint = null,
        Func<PublishedBook, CancellationToken, Task>? prepare = null) =>
        PublishPackageAsync(folder, expectedFingerprint, null, default, prepare);

    // A reviewed first publication expects an empty shelf. This is different from
    // a bulk import that did not compare against the current title.
    public Task PublishEditionAsync(string folder, string expectedFingerprint,
        string? expectedCurrentEdition, string? expectedCurrentDigest, CancellationToken token = default,
        Func<PublishedBook, CancellationToken, Task>? prepare = null) =>
        PublishPackageAsync(folder, expectedFingerprint, new(expectedCurrentEdition, expectedCurrentDigest), token, prepare);

    internal sealed record PublicationBase(string? Edition, string? Digest)
    {
        internal void Verify(string? edition, string? digest)
        {
            if (Edition != edition || Digest != digest)
                throw new InvalidOperationException("The shelf changed after review. Compare the edition with the shelf again.");
        }
    }

    private async Task PublishPackageAsync(string folder, string? expectedFingerprint,
        PublicationBase? reviewed, CancellationToken token, Func<PublishedBook, CancellationToken, Task>? prepare)
    {
        token.ThrowIfCancellationRequested();
        var (edition, _) = BookCatalog.LoadEditionFolder(folder);
        if (expectedFingerprint != null && edition.PublicationFingerprint() != expectedFingerprint)
            throw new InvalidDataException("This edition changed after review. Rebuild and review it again.");
        await PublishEditionAsync(folder, edition, token: token, reviewed: reviewed, prepare: prepare);
    }

    private async Task PublishEditionAsync(string folder, PublishedBook book, UploadClaim? upload = null,
        CancellationToken token = default, PublicationBase? reviewed = null,
        Func<PublishedBook, CancellationToken, Task>? prepare = null)
    {
        var retired = await StoreEditionAsync(folder, book, upload, reviewed, token);
        if (upload is not null) return;
        if (MirrorDevelopmentPackages)
        {
            try
            {
                await RefreshDevelopmentPackageAsync(book.Book.Id, retired, CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
                InvalidDataException or FormatException or System.Text.Json.JsonException or NpgsqlException or BookValidationException)
            {
                throw new InvalidOperationException(
                    $"Edition {book.Book.Edition} is already published. The local package refresh failed. " +
                    $"Check the local files and run --refresh-package {book.Book.Id}.",ex);
            }
        }
        // Preparation may call providers. Release both the title lock and
        // the connection before asking it to fill any remaining gaps.
        if (prepare is not null) await prepare(book, token);
    }

    private async Task<RetiredPackage?> StoreEditionAsync(string folder, PublishedBook book, UploadClaim? upload,
        PublicationBase? reviewed, CancellationToken token)
    {
        var uploadId = upload?.Upload.Id;
        if (uploadId.HasValue && book.Teaser != null)
            throw new InvalidOperationException("Personal uploads cannot attach public edition teasers.");
        if (uploadId.HasValue ? book.Book.Id != $"upload-{uploadId:N}" : IsUploadBookId(book.Book.Id))
            throw new InvalidOperationException("Personal editions must use the upload and catalogue review workflow.");
        var bookBytes = await File.ReadAllBytesAsync(Path.Combine(folder, "book.json"), token);
        var sceneStorage = uploadId.HasValue ? null : SplitSceneBytes(bookBytes);
        var worldBytes = await File.ReadAllBytesAsync(Path.Combine(folder, "world.json"), token);
        var metaPath = Path.Combine(folder, "catalog.json");
        var metadata = File.Exists(metaPath) ? await File.ReadAllBytesAsync(metaPath, token) : "{}"u8.ToArray();
        var files = new List<(string Kind, string Name, string Path)>();
        var moduleDir = StoryPackage.ContentDirectory(folder, "world");
        if (Directory.Exists(moduleDir))
            foreach (var path in Directory.GetFiles(moduleDir, "*.json").Order(StringComparer.Ordinal))
                files.Add(("world", Path.GetFileName(path), path));
        foreach (var asset in book.Assets)
            files.Add(("asset", asset.Key, asset.Value));
        foreach (var name in ReviewFiles)
        {
            var path = Path.Combine(folder,name);
            if (File.Exists(path)) files.Add(("editorial",name,path));
        }
        var authoring = StoryPackage.ContentDirectory(folder,"authoring");
        if (Directory.Exists(authoring))
            foreach (var path in Directory.EnumerateFiles(authoring,"*",SearchOption.TopDirectoryOnly)
                .Where(path => Path.GetExtension(path) is ".json" or ".md"))
                files.Add(("editorial","authoring/" + Path.GetFileName(path),path));
        var castDirectory = StoryPackage.ContentDirectory(authoring, "cast");
        if (Directory.Exists(castDirectory))
            foreach (var path in Directory.EnumerateFiles(castDirectory, "*", SearchOption.TopDirectoryOnly)
                .Where(path => Path.GetExtension(path) is ".md" or ".jpg" or ".png" or ".jpeg"))
                files.Add(("editorial", "authoring/cast/" + Path.GetFileName(path), path));
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        string? previousEdition = null;
        if (!uploadId.HasValue)
        {
            await LockBookPublicationAsync(connection, tx, book.Book.Id, token);
            await using var editions = new NpgsqlCommand("""
                SELECT edition,digest,metadata_bytes FROM numa_reader.book_editions WHERE book_id=$1
                ORDER BY string_to_array(edition,'.')::integer[] DESC, edition LIMIT 1
                """, connection, tx);
            editions.Parameters.AddWithValue(book.Book.Id);
            await using var rows = await editions.ExecuteReaderAsync(token);
            var found = await rows.ReadAsync(token);
            var current = found ? rows.GetString(0) : null;
            reviewed?.Verify(current, found ? rows.GetString(1) : null);
            if (found)
            {
                var existingMap=CatalogMetadata.Parse(rows.GetFieldValue<byte[]>(2)).ReadingMap;
                GeographyCoverage.RequireRetention(existingMap,book.Geography,current==book.Book.Edition);
            }
            if (current != null && current != book.Book.Edition && Version.Parse(current) >= Version.Parse(book.Book.Edition))
                throw new InvalidOperationException("Publish an edition newer than the current catalogue edition.");
            if (current != book.Book.Edition) previousEdition = current;
        }
        if (upload is { } claimed)
        {
            // Hold the generation row through publication so a lease cannot
            // transfer between the ownership check and the catalogue commit.
            await using var claim = new NpgsqlCommand($"""
                SELECT true FROM numa_reader.personal_uploads u
                JOIN numa_reader.accounts a ON a.id=u.owner WHERE u.id=$1 AND u.book_id=$3 AND {UploadClaimActive}
                FOR KEY SHARE OF a FOR UPDATE OF u
                """, connection, tx);
            claim.Parameters.AddWithValue(claimed.Upload.Id);
            claim.Parameters.AddWithValue(claimed.Token);
            claim.Parameters.AddWithValue(book.Book.Id);
            if (await claim.ExecuteScalarAsync(token) is not true) throw new UploadClaimLostException();
        }
        await using var insert = new NpgsqlCommand("""
            INSERT INTO numa_reader.book_editions(book_id, edition, book_bytes, world_bytes, metadata_bytes, digest)
            VALUES ($1,$2,$3,$4,$5,$6) ON CONFLICT DO NOTHING
            """, connection, tx);
        insert.Parameters.AddWithValue(book.Book.Id); insert.Parameters.AddWithValue(book.Book.Edition);
        insert.Parameters.AddWithValue(sceneStorage?.Manifest ?? bookBytes); insert.Parameters.AddWithValue(worldBytes);
        insert.Parameters.AddWithValue(metadata); insert.Parameters.AddWithValue(book.Digest);
        if (await insert.ExecuteNonQueryAsync(token) == 0)
        {
            if (uploadId.HasValue) throw new InvalidOperationException("This upload identifier already has an edition.");
            await using var existing = new NpgsqlCommand("SELECT digest,metadata_bytes FROM numa_reader.book_editions WHERE book_id=$1 AND edition=$2", connection, tx);
            existing.Parameters.AddWithValue(book.Book.Id); existing.Parameters.AddWithValue(book.Book.Edition);
            await using var stored = await existing.ExecuteReaderAsync(token);
            if (!await stored.ReadAsync(token) || stored.GetString(0) != book.Digest)
                throw new InvalidOperationException("This edition already exists with different contents. Publish a newer edition.");
            var previous = CatalogMetadata.Parse(stored.GetFieldValue<byte[]>(1));
            if (previous.Unlisted && book.Teaser != null)
                throw new InvalidOperationException("Unlisted editions cannot advertise public teasers.");
            previous.ValidateSharedStories(book.Book, book.Guide.Geography);
            if (!previous.SharedStories.Select(story => story.Fingerprint)
                .SequenceEqual(book.Metadata.SharedStories.Select(story => story.Fingerprint)))
                throw new InvalidOperationException("Publish a new edition for a changed paired story.");
            var oldBaseline = previous.BaselineCastChapters;
            var newBaseline = book.Metadata.BaselineCastChapters;
            if (oldBaseline?.Count != newBaseline?.Count || oldBaseline?.Any(pair =>
                newBaseline?.GetValueOrDefault(pair.Key) is not { } chapters || !pair.Value.SequenceEqual(chapters)) == true)
                throw new InvalidOperationException("Publish a new edition for changed baseline cast coverage.");
            var oldProfiles = previous.CharacterProfiles;
            var newProfiles = book.Metadata.CharacterProfiles;
            if (oldProfiles?.Count != newProfiles?.Count ||
                oldProfiles?.Any(pair => newProfiles?.GetValueOrDefault(pair.Key) != pair.Value) == true)
                throw new InvalidOperationException("Publish a new edition for changed character introductions.");
            await stored.CloseAsync();
            if (book.Teaser is { } updated)
                await StoreTeasersAsync(connection, tx, StoryPackage.ContentDirectory(folder, TeaserSequence.DirectoryName), updated, token);
            await RetainCurrentEditionAsync(connection, tx, book, token);
            await AdvanceCatalogRevisionAsync(connection, tx);
            await tx.CommitAsync(token);
            return null;
        }
        if (book.Teaser is { } teaser)
            await StoreTeasersAsync(connection, tx, StoryPackage.ContentDirectory(folder, TeaserSequence.DirectoryName), teaser, token);
        if (sceneStorage is not null)
            await StoreScenesAsync(connection, tx, book, sceneStorage.Scenes);
        foreach (var file in files)
        {
            if (!uploadId.HasValue)
            {
                await PublishFileAsync(connection, tx, book, file.Kind, file.Name, file.Path);
                continue;
            }
            var content = file.Kind == "editorial" ? await ReadEditorialInputAsync(file.Path,token,file.Name)
                ?? throw new FileNotFoundException("An editorial file disappeared during publication.",file.Path)
                : await File.ReadAllBytesAsync(file.Path, token);
            await StoreEditionFileAsync(connection,tx,book,file.Kind,file.Name,content);
        }
        foreach (var entry in book.Guide.Entries)
        {
            await using var add = new NpgsqlCommand("""
                INSERT INTO numa_reader.world_entries VALUES ($1,$2,$3,$4,$5,$6,
                    pg_catalog.to_tsvector('pg_catalog.simple'::pg_catalog.regconfig, $5 || ' ' || $6))
                """, connection, tx);
            add.Parameters.AddWithValue(book.Book.Id); add.Parameters.AddWithValue(book.Book.Edition); add.Parameters.AddWithValue(entry.Id);
            add.Parameters.AddWithValue(entry.Kind); add.Parameters.AddWithValue(entry.Name); add.Parameters.AddWithValue(entry.Description);
            await add.ExecuteNonQueryAsync(token);
        }
        RetiredPackage? retired = null;
        if (uploadId is Guid completed) await MarkUploadReadyAsync(connection, tx, completed, book, token);
        else
        {
            if (previousEdition is not null)
            {
                if (MirrorDevelopmentPackages)
                    retired = await IdentifyPreviousPackageAsync(connection, tx, book.Book.Id, previousEdition, token);
                await CarrySoundPerformancesAsync(connection, tx, previousEdition, book, token);
            }
            await RetainCurrentEditionAsync(connection, tx, book, token);
        }
        await AdvanceCatalogRevisionAsync(connection,tx);
        await tx.CommitAsync(token);
        return retired;
    }

    private static async Task LockBookPublicationAsync(NpgsqlConnection connection, NpgsqlTransaction tx, string bookId,
        CancellationToken token = default, bool exclusive = true)
    {
        var sql = exclusive ? "SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended($1, 0))" :
            "SELECT pg_catalog.pg_advisory_xact_lock_shared(pg_catalog.hashtextextended($1, 0))";
        await using var gate = new NpgsqlCommand(sql, connection, tx);
        gate.Parameters.AddWithValue("numa_reader.edition:" + bookId);
        await gate.ExecuteNonQueryAsync(token);
    }

    private static async Task RetainCurrentEditionAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        PublishedBook book, CancellationToken token)
    {
        // Reading starts take the shared publication lock. While this title is
        // exclusively locked, verify the edition of every save before deletion.
        // Both inline saves and versioned journal heads carry the edition.
        var savedEdition = $$"""
            (CASE WHEN jsonb_typeof(save_json)='object' THEN save_json#>'{state,edition}'
                  WHEN save_json->0='{{JournalVersion}}'::jsonb THEN save_json#>'{1,state,edition}' END)
            """;
        await using var check = new NpgsqlCommand($$"""
            SELECT CASE WHEN jsonb_typeof(value)='string' THEN value#>>'{}' END
            FROM (SELECT DISTINCT {{savedEdition}} AS value FROM numa_reader.readings WHERE book_id=$1) AS saves
            UNION SELECT edition FROM numa_reader.shared_readings WHERE book_id=$1
            """, connection, tx);
        check.Parameters.AddWithValue(book.Book.Id);
        var current = Version.Parse(book.Book.Edition);
        await using (var rows = await check.ExecuteReaderAsync(token))
        {
            while (await rows.ReadAsync(token))
            {
                var edition = rows.IsDBNull(0) ? null : rows.GetString(0);
                if (edition != book.Book.Edition && (!Version.TryParse(edition, out var version) || version >= current))
                    throw new InvalidOperationException($"A reading of {book.Book.Id} has an unknown or newer edition. Publication was cancelled.");
            }
        }

        // Deleting readings cascades to journals, notes and seats. Files,
        // world entries and edition profiles cascade from the retired
        // edition. Keep all scene and media payloads still in use.
        await using var prune = new NpgsqlCommand($"""
            INSERT INTO numa_reader.managed_book_editions (book_id) VALUES (@book) ON CONFLICT DO NOTHING;
            DELETE FROM numa_reader.readings WHERE book_id=@book AND {savedEdition}<>to_jsonb(@edition::text);
            DELETE FROM numa_reader.shared_readings WHERE book_id=@book AND edition<>@edition;
            UPDATE numa_reader.pending_sound_placements SET target_edition=@edition
                WHERE book_id=@book AND target_edition<>@edition;
            DELETE FROM numa_reader.book_editions WHERE book_id=@book AND edition<>@edition;
            {PruneUnusedPayloads}
            """, connection, tx);
        // Retiring a media-heavy edition cascades through its stored files and
        // their payloads. Keep the cleanup inside the publication transaction.
        if (prune.CommandTimeout is > 0 and < 420) prune.CommandTimeout = 420;
        prune.Parameters.AddWithValue("book", book.Book.Id);
        prune.Parameters.AddWithValue("edition", book.Book.Edition);
        await prune.ExecuteNonQueryAsync(token);
    }

    private const string PruneUnusedPayloads = """
        DELETE FROM numa_reader.book_file_payloads p WHERE p.book_id=@book AND NOT EXISTS (
            SELECT 1 FROM numa_reader.book_files f
            WHERE f.book_id=p.book_id AND f.content_hash=p.content_hash AND f.content IS NULL);
        """;

    private async Task CheckReadingEditionAsync(NpgsqlConnection connection, NpgsqlTransaction tx, PublishedBook book, CancellationToken token)
    {
        await LockBookPublicationAsync(connection, tx, book.Book.Id, token, exclusive: false);
        await using var check = new NpgsqlCommand("""
            SELECT NOT EXISTS (SELECT 1 FROM numa_reader.managed_book_editions WHERE book_id=$1)
                OR EXISTS (SELECT 1 FROM numa_reader.book_editions WHERE book_id=$1 AND edition=$2 AND digest=$3)
            """, connection, tx);
        check.Parameters.AddWithValue(book.Book.Id);
        check.Parameters.AddWithValue(book.Book.Edition);
        check.Parameters.AddWithValue(book.Digest);
        if (await check.ExecuteScalarAsync(token) is not true)
            throw new InvalidOperationException("A newer edition is now available. Reload the book and start again.");
    }

    private static async Task PublishFileAsync(NpgsqlConnection connection, NpgsqlTransaction tx, PublishedBook book,
        string kind, string name, string path)
    {
        var info = new FileInfo(path);
        if (kind == "editorial") CheckEditorialInput(info,name);
        await using var input = info.OpenRead();
        var hash = await SHA256.HashDataAsync(input);
        await using var reuse = new NpgsqlCommand("""
            INSERT INTO numa_reader.book_file_payloads (book_id, content_hash, content)
            SELECT $1,$2,file.content FROM numa_reader.book_files file
            WHERE file.book_id=$1 AND file.content_hash=$2 AND file.content IS NOT NULL
                AND NOT EXISTS (SELECT 1 FROM numa_reader.book_file_payloads WHERE book_id=$1 AND content_hash=$2)
            LIMIT 1 ON CONFLICT DO NOTHING
            """, connection, tx);
        reuse.Parameters.AddWithValue(book.Book.Id);
        reuse.Parameters.AddWithValue(hash);
        await reuse.ExecuteNonQueryAsync();

        await using var reference = new NpgsqlCommand("""
            INSERT INTO numa_reader.book_files (book_id, edition, kind, name, content_hash)
            SELECT $1,$2,$3,$4,$5 FROM numa_reader.book_file_payloads WHERE book_id=$1 AND content_hash=$5
            """, connection, tx);
        reference.Parameters.AddWithValue(book.Book.Id);
        reference.Parameters.AddWithValue(book.Book.Edition);
        reference.Parameters.AddWithValue(kind);
        reference.Parameters.AddWithValue(name);
        reference.Parameters.AddWithValue(hash);
        if (await reference.ExecuteNonQueryAsync() != 0) return;

        input.Position = 0;
        var content = new byte[checked((int)input.Length)];
        await input.ReadExactlyAsync(content);
        if (!SHA256.HashData(content).AsSpan().SequenceEqual(hash))
            throw new InvalidDataException($"The edition file {name} changed during publication.");
        await using var add = new NpgsqlCommand("""
            INSERT INTO numa_reader.book_file_payloads (book_id, content_hash, content) VALUES ($1,$2,$3) ON CONFLICT DO NOTHING
            """, connection, tx);
        add.Parameters.AddWithValue(book.Book.Id);
        add.Parameters.AddWithValue(hash);
        add.Parameters.AddWithValue(content);
        await add.ExecuteNonQueryAsync();
        await reference.ExecuteNonQueryAsync();
    }

    public Task<IReadOnlyList<StoredEdition>> LoadCatalogAsync(CancellationToken token = default)
        => LoadEditionsAsync(null,null,token);

    public Task<IReadOnlyList<StoredEdition>> LoadTitleAsync(string bookId,string? edition = null,CancellationToken token = default)
        => LoadEditionsAsync(bookId,edition,token);

    private async Task<IReadOnlyList<StoredEdition>> LoadEditionsAsync(string? featuredBook,string? edition,CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
        var results = await ReadEditionsAsync(connection, tx, featuredBook, edition, token);
        await tx.CommitAsync(token);
        return results;
    }

    private static async Task<IReadOnlyList<StoredEdition>> ReadEditionsAsync(NpgsqlConnection connection,
        NpgsqlTransaction tx, string? featuredBook, string? edition, CancellationToken token)
    {
        var results = new List<StoredEdition>();
        await using var command = new NpgsqlCommand("""
            SELECT e.book_id,e.edition,e.book_bytes,e.world_bytes,e.metadata_bytes,e.digest,u.status,coalesce(u.price_cents,0)
            FROM numa_reader.book_editions e LEFT JOIN numa_reader.personal_uploads u ON u.book_id=e.book_id
            WHERE $1 IS NULL OR (e.book_id=$1 AND ($2 IS NULL OR e.edition=$2) AND (u.book_id IS NULL OR u.status='approved'))
            ORDER BY e.book_id,CASE WHEN $1 IS NOT NULL THEN string_to_array(e.edition,'.')::integer[] END DESC,e.edition
            LIMIT CASE WHEN $1 IS NOT NULL THEN 1 END
            """, connection,tx);
        command.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)featuredBook ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)edition ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync(token);
        var raw = new List<(string Id, string Edition, byte[] Book, byte[] World, byte[] Metadata, string Digest, string? Status, int PriceCents)>();
        while (await reader.ReadAsync(token)) raw.Add((reader.GetString(0), reader.GetString(1), reader.GetFieldValue<byte[]>(2), reader.GetFieldValue<byte[]>(3),
            reader.GetFieldValue<byte[]>(4), reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetInt32(7)));
        await reader.CloseAsync();
        // Keep edition order inside the caller's transaction. Pipeline at
        // most 32 editions per round trip without leasing more connections.
        foreach (var group in raw.Chunk(32))
        {
            await using var batch = new NpgsqlBatch(connection, tx);
            foreach (var row in group)
            {
                var files = new NpgsqlBatchCommand("""
                    SELECT f.kind, f.name, CASE WHEN f.kind<>'asset' THEN coalesce(f.content,p.content) END, f.content_hash
                    FROM numa_reader.book_files f LEFT JOIN numa_reader.book_file_payloads p
                        ON f.kind<>'asset' AND f.content IS NULL AND p.book_id=f.book_id AND p.content_hash=f.content_hash
                    WHERE f.book_id=$1 AND f.edition=$2 AND (f.kind IN ('world','asset')
                        OR (f.kind='editorial' AND f.name='reader-media.json')
                        OR (f.kind='teaser' AND f.name='teaser.json')) ORDER BY f.name
                    """);
                files.Parameters.AddWithValue(row.Id);
                files.Parameters.AddWithValue(row.Edition);
                batch.BatchCommands.Add(files);
                if (HasSceneManifest(row.Book)) batch.BatchCommands.Add(SceneChunks(row.Id, row.Edition));
            }
            await using var entries = await batch.ExecuteReaderAsync(token);
            foreach (var (index, row) in group.Index())
            {
                if (index > 0 && !await entries.NextResultAsync(token))
                    throw new InvalidDataException("Missing edition files in the catalogue response.");
                var modules = new List<StoredFile>();
                var assets = new List<StoredAssetHash>();
                byte[]? media=null;
                EditionTeaser? teaser = null;
                while (await entries.ReadAsync(token))
                {
                    if (entries.GetString(0) == "world") modules.Add(new(entries.GetString(1), entries.GetFieldValue<byte[]>(2)));
                    else if (entries.GetString(0) is "editorial" or "teaser")
                    {
                        var content = entries.GetFieldValue<byte[]>(2);
                        if (!SHA256.HashData(content).AsSpan().SequenceEqual(entries.GetFieldValue<byte[]>(3)))
                            throw new InvalidDataException("The saved reader media manifest failed verification.");
                        if (entries.GetString(0) == "teaser") teaser = EditionTeaser.Parse(content);
                        else media = content;
                    }
                    else assets.Add(new(entries.GetString(1), entries.GetFieldValue<byte[]>(3)));
                }
                var book = HasSceneManifest(row.Book) ? await ReadSceneBytesAsync(entries, row.Book, token) : row.Book;
                results.Add(new StoredEdition(row.Id,row.Edition,book,row.World,row.Metadata,row.Digest,modules,assets)
                    { UploadStatus = row.Status, UploadPriceCents = row.PriceCents, ReaderMedia=media, Teaser=teaser });
            }
        }
        return results;
    }

    public Task<byte[]?> BookAssetAsync(string id, string edition, string name, CancellationToken token = default)
        => EditionFileAsync(id,edition,"asset",name,token);

    public Task<byte[]?> EditorialFileAsync(string id, string edition, string name, CancellationToken token)
        => EditionFileAsync(id,edition,"editorial",name,token);

    private async Task<byte[]?> EditionFileAsync(string id, string edition, string kind, string name, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var command = new NpgsqlCommand("""
            SELECT coalesce(f.content,p.content) FROM numa_reader.book_files f LEFT JOIN numa_reader.book_file_payloads p
                ON f.content IS NULL AND p.book_id=f.book_id AND p.content_hash=f.content_hash
            WHERE f.book_id=$1 AND f.edition=$2 AND f.kind=$3 AND f.name=$4
            """, connection);
        command.Parameters.AddWithValue(id); command.Parameters.AddWithValue(edition);
        command.Parameters.AddWithValue(kind); command.Parameters.AddWithValue(name);
        return await command.ExecuteScalarAsync(token) as byte[];
    }

    public async Task<IReadOnlyList<string>> SearchWorldAsync(string id, string edition, IReadOnlyList<string> visibleIds, string query)
    {
        if (visibleIds.Count == 0 || string.IsNullOrWhiteSpace(query)) return [];
        if (query.Length > 600) query = query[..600];
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand("""
            WITH prompt AS (
                SELECT to_tsquery('pg_catalog.simple', string_agg(quote_literal(term), ' | ')) AS words
                FROM unnest(tsvector_to_array(to_tsvector('pg_catalog.simple', $4))) AS tokens(term)
                WHERE length(to_tsvector('pg_catalog.english', term)) > 0
            )
            SELECT entry_id FROM numa_reader.world_entries CROSS JOIN prompt
            WHERE book_id=$1 AND edition=$2 AND entry_id=ANY($3)
              AND search_vector @@ words
            ORDER BY ts_rank_cd(search_vector, words) DESC, entry_id
            LIMIT 12
            """, connection);
        command.Parameters.AddWithValue(id); command.Parameters.AddWithValue(edition);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = visibleIds.ToArray() });
        command.Parameters.AddWithValue(query);
        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) result.Add(reader.GetString(0));
        return result;
    }
}
