using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IUploadAccess
{
    // The account migration serializes this DDL across reader and Studio processes.
    private static async Task EnsureUploadTablesAsync(NpgsqlConnection connection, NpgsqlTransaction tx)
    {
        var inputNames = string.Join(", ", UploadMetadata.Concat(UploadOriginals).Concat(OptionalUploadInputs).Select(name => $"'{name}'"));
        await using var command = new NpgsqlCommand($$"""
            CREATE TABLE IF NOT EXISTS numa_reader.personal_uploads (
                id uuid PRIMARY KEY,
                owner text REFERENCES numa_reader.accounts(id) ON DELETE SET NULL,
                book_id text NOT NULL UNIQUE CHECK (book_id = 'upload-' || replace(id::text,'-','')),
                edition text NOT NULL DEFAULT '1.0.0',
                title text NOT NULL, author text NOT NULL,
                status text NOT NULL DEFAULT 'processing'
                    CHECK (status IN ('processing','private','pending','declined','approved','failed')),
                created timestamptz NOT NULL DEFAULT now(),
                submitted timestamptz, reviewed timestamptz,
                reviewer text REFERENCES numa_reader.accounts(id) ON DELETE SET NULL,
                reason text CHECK (char_length(reason) <= 1000),
                revision integer NOT NULL DEFAULT 0,
                CHECK (owner IS NOT NULL OR status = 'approved'),
                CHECK (owner <> reviewer)
            );
            DO $$ BEGIN
              IF (SELECT count(*) FROM pg_catalog.pg_attribute
                  WHERE attrelid='numa_reader.personal_uploads'::regclass AND NOT attisdropped
                    AND attname IN ('price_cents','ai_limit_cents','source_sha256','worker_claim','worker_expires','worker_progress')) < 6 THEN
                ALTER TABLE numa_reader.personal_uploads ADD COLUMN IF NOT EXISTS price_cents integer NOT NULL DEFAULT 0
                    CHECK (price_cents >= 0);
                ALTER TABLE numa_reader.personal_uploads ADD COLUMN IF NOT EXISTS ai_limit_cents integer NOT NULL DEFAULT 0
                    CHECK (ai_limit_cents BETWEEN 0 AND 10000);
                ALTER TABLE numa_reader.personal_uploads ADD COLUMN IF NOT EXISTS source_sha256 text;
                ALTER TABLE numa_reader.personal_uploads ADD COLUMN IF NOT EXISTS worker_claim uuid;
                ALTER TABLE numa_reader.personal_uploads ADD COLUMN IF NOT EXISTS worker_expires timestamptz;
                ALTER TABLE numa_reader.personal_uploads ADD COLUMN IF NOT EXISTS worker_progress varchar(120);
              END IF;
            END $$;
            CREATE UNIQUE INDEX IF NOT EXISTS uploads_owner_source ON numa_reader.personal_uploads(owner, source_sha256)
                WHERE source_sha256 IS NOT NULL;
            CREATE INDEX IF NOT EXISTS uploads_by_owner ON numa_reader.personal_uploads(owner, created DESC);
            CREATE INDEX IF NOT EXISTS uploads_by_status ON numa_reader.personal_uploads(status, submitted, id);
            CREATE INDEX IF NOT EXISTS upload_jobs_by_age ON numa_reader.personal_uploads(created,id) WHERE status='processing';
            CREATE TABLE IF NOT EXISTS numa_reader.upload_inputs (
                upload_id uuid NOT NULL REFERENCES numa_reader.personal_uploads(id) ON DELETE CASCADE,
                name text NOT NULL CONSTRAINT upload_inputs_name_v4_check CHECK (name IN ({{inputNames}})),
                part integer NOT NULL CHECK (part>=0),
                content bytea NOT NULL CHECK (octet_length(content) BETWEEN 1 AND 1048576),
                PRIMARY KEY(upload_id,name,part)
            );
            DO $$ BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint
                    WHERE conrelid='numa_reader.upload_inputs'::regclass AND conname='upload_inputs_name_v4_check') THEN
                    ALTER TABLE numa_reader.upload_inputs ADD CONSTRAINT upload_inputs_name_v4_check
                        CHECK (name IN ({{inputNames}}));
                    ALTER TABLE numa_reader.upload_inputs DROP CONSTRAINT IF EXISTS upload_inputs_name_check;
                    ALTER TABLE numa_reader.upload_inputs DROP CONSTRAINT IF EXISTS upload_inputs_name_v2_check;
                    ALTER TABLE numa_reader.upload_inputs DROP CONSTRAINT IF EXISTS upload_inputs_name_v3_check;
                END IF;
            END $$;
            CREATE TABLE IF NOT EXISTS numa_reader.catalog_revision (
                id boolean PRIMARY KEY CHECK (id), revision bigint NOT NULL DEFAULT 0
            );
            INSERT INTO numa_reader.catalog_revision(id) VALUES(true) ON CONFLICT DO NOTHING;

            -- Ordinary editions use the existing entitlement checks. A preview is scoped
            -- to a current review and never grants shelf ownership to a moderator.
            CREATE OR REPLACE FUNCTION numa_reader.can_read_upload(reader_id text, target text, preview boolean)
            RETURNS boolean LANGUAGE sql STABLE AS $$
                SELECT target !~ '^upload-[0-9a-f]{32}$' OR EXISTS (
                    SELECT 1 FROM numa_reader.personal_uploads u
                    WHERE u.book_id=target AND (
                        (u.status='approved' AND (u.price_cents=0 OR EXISTS (
                            SELECT 1 FROM numa_reader.account_books b WHERE b.owner=reader_id AND b.book_id=target)))
                        OR (u.owner=reader_id AND u.status IN ('private','pending','declined'))
                        OR (preview AND u.status='pending' AND EXISTS (
                            SELECT 1 FROM numa_reader.accounts a WHERE a.id=reader_id AND a.is_admin
                        ))
                    )
                )
            $$;
            """, connection, tx);
        await command.ExecuteNonQueryAsync();
    }

    public async Task CreateAdministratorAsync(string id, string name, string email, string country, string passwordHash)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("""
            INSERT INTO numa_reader.accounts(id,name,email,country,password_hash,is_admin)
            VALUES ($1,$2,$3,$4,$5,true) ON CONFLICT DO NOTHING
            """, connection);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(name);
        command.Parameters.AddWithValue(email.Trim().ToLowerInvariant());
        command.Parameters.AddWithValue(country);
        command.Parameters.AddWithValue(passwordHash);
        if (await command.ExecuteNonQueryAsync() != 1)
            throw new InvalidOperationException("The administrator ID or email is already in use.");
    }

    public Task<bool> IsAdministratorAsync(string owner) => IsAdministratorAsync(owner, default);

    public async Task<bool> IsAdministratorAsync(string owner, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand("SELECT is_admin FROM numa_reader.accounts WHERE id=$1", connection);
        command.Parameters.AddWithValue(owner);
        return await command.ExecuteScalarAsync(token) is true;
    }

    public async Task<bool> RegisterUploadAsync(Guid id, string owner, string title, string author, int aiLimitCents = 0,
        string? sourceHash = null,string? inputDirectory = null,CancellationToken token = default)
    {
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(title) || title.Length > 200 ||
            string.IsNullOrWhiteSpace(author) || author.Length > 160)
            throw new ArgumentException("Supply an upload ID, a title and an author.");
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        await using var tx = await connection.BeginTransactionAsync(token);
        await using var command = new NpgsqlCommand("""
            INSERT INTO numa_reader.personal_uploads(id,owner,book_id,title,author,ai_limit_cents,source_sha256)
            SELECT $1,id,$3,$4,$5,$6,$7 FROM numa_reader.accounts WHERE id=$2
            ON CONFLICT (owner,source_sha256) WHERE source_sha256 IS NOT NULL DO NOTHING
            """, connection,tx);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue($"upload-{id:N}");
        command.Parameters.AddWithValue(title.Trim());
        command.Parameters.AddWithValue(author.Trim());
        command.Parameters.AddWithValue(aiLimitCents);
        command.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)sourceHash ?? DBNull.Value);
        if (await command.ExecuteNonQueryAsync(token) != 1) return false;
        if (inputDirectory is not null) await StoreUploadInputsAsync(connection,tx,id,inputDirectory,token);
        await tx.CommitAsync(token);
        return true;
    }

    public async Task CompleteUploadAsync(UploadClaim claim, string folder, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var book = new BookCatalog(folder).Current(claim.Upload.BookId);
        await PublishEditionAsync(folder, book, upload: claim, token: token);
    }

    private static async Task MarkUploadReadyAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        Guid id, PublishedBook book, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            WITH ready AS (
                UPDATE numa_reader.personal_uploads
                SET status='private', edition=$3, title=$4, author=$5, reason=NULL, revision=revision+1,
                    worker_claim=NULL, worker_expires=NULL, worker_progress=NULL
                WHERE id=$1 AND book_id=$2 AND status='processing'
                RETURNING owner,book_id
            )
            INSERT INTO numa_reader.account_books(owner,book_id) SELECT owner,book_id FROM ready
            """, connection, tx);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(book.Book.Id);
        command.Parameters.AddWithValue(book.Book.Edition);
        command.Parameters.AddWithValue(book.Book.Title);
        command.Parameters.AddWithValue(book.Metadata.Author ?? book.Book.Author);
        if (await command.ExecuteNonQueryAsync(token) != 1)
            throw new InvalidOperationException("This upload is no longer waiting for a generated book.");
    }

    public async Task RetryUploadAsync(string owner, Guid id, int revision, int aiLimitCents)
    {
        if (aiLimitCents is < 100 or > AiCreditAccess.MaximumImportLimitCents)
            throw new ArgumentOutOfRangeException(nameof(aiLimitCents));
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("""
            UPDATE numa_reader.personal_uploads SET status='processing', reason=NULL, revision=revision+1,
                ai_limit_cents=$3, worker_progress=NULL
            WHERE id=$1 AND owner=$2 AND status='failed' AND $3>=ai_limit_cents AND revision=$4
            """, connection);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(aiLimitCents);
        command.Parameters.AddWithValue(revision);
        if (await command.ExecuteNonQueryAsync() != 1) throw ChangedUpload();
    }

    public Task<IReadOnlyList<PersonalUpload>> MyUploadsAsync(string owner, CancellationToken token = default) =>
        ListUploadsAsync("mine", owner, token);
    public Task<IReadOnlyList<PersonalUpload>> PendingUploadsAsync(string admin, CancellationToken token = default) =>
        ListUploadsAsync("pending", admin, token);

    private const string UploadColumns = $"""
        u.id,u.owner,a.name,u.book_id,u.title,u.author,u.status,u.created,u.reason,u.revision,u.edition,
        u.submitted,u.price_cents,u.ai_limit_cents,u.worker_progress,
        CASE WHEN u.status<>'processing' THEN NULL
             WHEN NOT {UploadClaimVacant} THEN 'active'
             WHEN {UploadCallPending} THEN 'settling'
             WHEN u.worker_expires IS NOT NULL THEN 'expired'
             ELSE 'queued' END
        """;

    private static PersonalUpload ReadUpload(NpgsqlDataReader row) =>
        new(row.GetGuid(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetString(4), row.GetString(5),
            row.GetString(6), row.GetFieldValue<DateTimeOffset>(7), row.IsDBNull(8) ? null : row.GetString(8),
            row.GetInt32(9), row.GetString(10))
        {
            Submitted = row.IsDBNull(11) ? null : row.GetFieldValue<DateTimeOffset>(11),
            PriceCents = row.GetInt32(12), AiLimitCents = row.GetInt32(13),
            Progress = row.IsDBNull(15) ? null : row.GetString(15) switch
            {
                "active" => row.IsDBNull(14) ? "Preparing your book…" : row.GetString(14),
                "settling" => "Waiting for a previous AI request to settle",
                "expired" => "Waiting for a worker to resume",
                _ => "Queued"
            }
        };

    private async Task<IReadOnlyList<PersonalUpload>> ListUploadsAsync(string scope, string reader, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (scope == "pending" && !await IsAdministratorAsync(reader, token))
            throw new UnauthorizedAccessException("Administrator access is required.");
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        var filter = scope switch
        {
            "pending" => """
                u.status='pending' AND u.owner<>$1 AND EXISTS (
                    SELECT 1 FROM numa_reader.accounts WHERE id=$1 AND is_admin)
                ORDER BY u.submitted,u.id
                """,
            _ => "u.owner=$1 ORDER BY u.created DESC,u.id"
        };
        await using var command = new NpgsqlCommand($"""
            SELECT {UploadColumns}
            FROM numa_reader.personal_uploads u JOIN numa_reader.accounts a ON a.id=u.owner
            WHERE {filter}
            """, connection);
        command.Parameters.AddWithValue(reader);
        var result = new List<PersonalUpload>();
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token)) result.Add(ReadUpload(rows));
        return result;
    }

    // Reading rights (including purchases and administrator previews) never grant author access.
    private const string AuthorProject = "owner=$1 AND status IN ('private','pending','declined','approved')";

    public async Task<AuthorProjects> AuthorProjectsAsync(string owner)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand(
            "SELECT book_id,id FROM numa_reader.personal_uploads WHERE " + AuthorProject +
            " UNION ALL SELECT book_id,NULL::uuid FROM numa_reader.catalogue_authors WHERE owner=$1", connection);
        command.Parameters.AddWithValue(owner);
        var uploads = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var catalogue = new HashSet<string>(StringComparer.Ordinal);
        await using var rows = await command.ExecuteReaderAsync();
        while (await rows.ReadAsync())
        {
            if (rows.IsDBNull(1)) catalogue.Add(rows.GetString(0));
            else uploads.Add(rows.GetString(0), rows.GetGuid(1));
        }
        return new(uploads, catalogue);
    }

    public async Task<bool> IsCatalogueAuthorAsync(string owner, string bookId, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS(SELECT 1 FROM numa_reader.catalogue_authors WHERE owner=$1 AND book_id=$2)", connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(bookId);
        return await command.ExecuteScalarAsync(token) is true;
    }

    public async Task<string?> AuthorBookAsync(string owner, Guid project, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = new NpgsqlCommand(
            "SELECT book_id FROM numa_reader.personal_uploads WHERE " + AuthorProject + " AND id=$2", connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(project);
        return await command.ExecuteScalarAsync(token) as string;
    }

    public async Task<bool> CanReadUploadAsync(string? owner, string bookId)
    {
        if (!IsUploadBookId(bookId)) return true;
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("SELECT numa_reader.can_read_upload($1,$2,true)", connection);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)owner ?? DBNull.Value);
        command.Parameters.AddWithValue(bookId);
        return await command.ExecuteScalarAsync() is true;
    }

    private static bool IsUploadBookId(string bookId) => bookId.Length == 39 &&
        bookId.StartsWith("upload-", StringComparison.Ordinal) && Guid.TryParseExact(bookId.AsSpan(7),"N",out _);

    public async Task SubmitUploadAsync(string owner, Guid id, int revision, int priceCents = 0)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("""
            UPDATE numa_reader.personal_uploads
            SET status='pending', submitted=now(), reviewed=NULL, reviewer=NULL, reason=NULL, revision=revision+1, price_cents=$4
            WHERE owner=$1 AND id=$2 AND revision=$3 AND status IN ('private','declined')
            """, connection,tx);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(revision);
        command.Parameters.AddWithValue(priceCents);
        if (await command.ExecuteNonQueryAsync() != 1) throw ChangedUpload();
        await AdvanceCatalogRevisionAsync(connection,tx);
        await tx.CommitAsync();
    }

    public async Task ReviewUploadAsync(string admin, Guid id, int revision, bool approve, string? reason)
    {
        if (!await IsAdministratorAsync(admin)) throw new UnauthorizedAccessException("Administrator access is required.");
        reason = approve ? null : reason?.Trim();
        if (!approve && (string.IsNullOrEmpty(reason) || reason.Length > 1000))
            throw new ArgumentException("Give the author a reason of 1–1,000 characters for declining.");
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("""
            UPDATE numa_reader.personal_uploads
            SET status=$4, reviewed=now(), reviewer=$1, reason=$5, revision=revision+1
            WHERE id=$2 AND revision=$3 AND status='pending' AND owner<>$1
              AND EXISTS(SELECT 1 FROM numa_reader.accounts WHERE id=$1 AND is_admin)
            """, connection, tx);
        command.Parameters.AddWithValue(admin);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(revision);
        command.Parameters.AddWithValue(approve ? "approved" : "declined");
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)reason ?? DBNull.Value);
        if (await command.ExecuteNonQueryAsync() != 1) throw ChangedUpload();
        await AdvanceCatalogRevisionAsync(connection, tx);
        await tx.CommitAsync();
    }

    private static InvalidOperationException ChangedUpload() => new("This upload is unavailable or has changed. Refresh the list and try again.");

    private static async Task DeletePrivateUploadsAsync(NpgsqlConnection connection, NpgsqlTransaction tx, string owner)
    {
        await using var remove = new NpgsqlCommand("""
            WITH archived_inputs AS (
                DELETE FROM numa_reader.upload_inputs i USING numa_reader.personal_uploads u
                WHERE i.upload_id=u.id AND u.owner=$1 AND u.status='approved'
            ), archived_editorial AS (
                DELETE FROM numa_reader.book_files f USING numa_reader.personal_uploads u
                WHERE f.book_id=u.book_id AND f.kind='editorial' AND u.owner=$1 AND u.status='approved'
            ), private AS (
                DELETE FROM numa_reader.personal_uploads WHERE owner=$1 AND status<>'approved' RETURNING book_id
            ), previews AS (
                DELETE FROM numa_reader.readings WHERE book_id IN (SELECT book_id FROM private)
            ), editions AS (
                DELETE FROM numa_reader.book_editions WHERE book_id IN (SELECT book_id FROM private) RETURNING book_id
            )
            SELECT EXISTS (SELECT 1 FROM editions)
            """, connection, tx);
        remove.Parameters.AddWithValue(owner);
        if (await remove.ExecuteScalarAsync() is true) await AdvanceCatalogRevisionAsync(connection,tx);
    }
}
