using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IReadingStore, IModelTaskSettings, IModelSettingsRepository, IWorldSearch, IAsyncDisposable
{
    private const string AppRole = "numa_reader_app";
    private const string ProductionDatabase = "numa_reader_prod";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly NpgsqlDataSource source;
    private readonly SemaphoreSlim operationSlots;
    private readonly TimeSpan operationWait;
    private readonly string database;
    public bool SupportsLocalRecovery { get; }
    private readonly SemaphoreSlim ratingLock = new(1, 1);
    private IReadOnlyList<RatingDisplay>? ratingMatrix;
    private readonly IConfiguration? modelConfig;
    private readonly SemaphoreSlim modelLock = new(1, 1);
    private volatile bool modelTableReady;
    private readonly SemaphoreSlim feedbackLock = new(1, 1);
    private volatile bool feedbackTablesReady;

    public PostgresReadingStore(string connectionString, IConfiguration? modelConfig = null)
    {
        this.modelConfig = modelConfig;
        ReviewMode=ReviewWorkers.ForReader(modelConfig);
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database is not ("numa_reader_dev" or "numa_reader_test" or ProductionDatabase) ||
            settings.Username != AppRole)
            throw new InvalidOperationException("Select an explicit Numa reader database and the numa_reader_app login.");

        database = settings.Database;
        SupportsLocalRecovery = database is "numa_reader_dev" or "numa_reader_test" &&
            (string.Equals(settings.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
             System.Net.IPAddress.TryParse(settings.Host, out var address) && System.Net.IPAddress.IsLoopback(address));
        // All application objects are qualified. Resolve functions and operators in the system catalog.
        settings.SearchPath = "pg_catalog";
        settings.NoResetOnClose = false;
        source = NpgsqlDataSource.Create(settings.ConnectionString);
        // A locked turn or media render can call back into the store for a
        // read, credit reservation or settlement. Leave room for those calls.
        var slots = Math.Max(1, settings.MaxPoolSize / 2);
        operationSlots = new(slots, slots);
        operationWait = TimeSpan.FromSeconds(Math.Clamp(settings.Timeout, 1, 15));
    }

    public static IReadOnlyList<string> ProductionConfigurationProblems(string? connection)
    {
        var findings = new List<string>();
        try
        {
            var settings = new NpgsqlConnectionStringBuilder(connection ?? "");
            var host = settings.Host;
            if (string.IsNullOrWhiteSpace(host) || settings.Database != ProductionDatabase || settings.Username != AppRole)
                findings.Add($"Configure a dedicated PostgreSQL host with {ProductionDatabase} and the {AppRole} login.");
            if (!settings.Pooling || settings.MaxPoolSize < 2)
                findings.Add("Enable PostgreSQL pooling with space for a locked operation and a second connection.");
            if (!string.IsNullOrEmpty(host) && settings.SslMode != SslMode.VerifyFull &&
                !host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
                !(System.Net.IPAddress.TryParse(host, out var address) && System.Net.IPAddress.IsLoopback(address)))
                findings.Add("Configure SSL Mode=VerifyFull for remote production PostgreSQL.");
            if (settings.IncludeErrorDetail || settings.LogParameters)
                findings.Add("Disable PostgreSQL error detail and parameter logging in production.");
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        { findings.Add("Check Numa:Database:ConnectionString."); }
        return findings;
    }

    public ValueTask DisposeAsync()
    {
        catalogSchema.Dispose();
        operationSlots.Dispose();
        return source.DisposeAsync();
    }

    private sealed class OperationLease(NpgsqlConnection connection, SemaphoreSlim slots) : IAsyncDisposable
    {
        private int released;
        internal NpgsqlConnection Connection => connection;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref released, 1) != 0) return;
            try { await connection.DisposeAsync(); }
            finally { slots.Release(); }
        }
    }

    private async Task<OperationLease> OpenOperationAsync(CancellationToken token)
    {
        if (!await operationSlots.WaitAsync(operationWait, token))
            throw new TimeoutException("The reader's operation slots are busy. Try again shortly.");
        try { return new(await OpenAsync(token), operationSlots); }
        catch
        {
            operationSlots.Release();
            throw;
        }
    }

    private async Task EnsureFeedbackTablesAsync(NpgsqlConnection connection, CancellationToken token = default)
    {
        if (feedbackTablesReady) return;
        await feedbackLock.WaitAsync(token);
        try
        {
            if (feedbackTablesReady) return;
            await using var tx = await connection.BeginTransactionAsync(token);
            await using var guard = new NpgsqlCommand(
                "SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.book_feedback.v1', 0))", connection, tx);
            await guard.ExecuteNonQueryAsync(token);
            await using var command = new NpgsqlCommand("""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM pg_catalog.pg_class c
                        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                        WHERE n.nspname = 'numa_reader' AND c.relname IN ('book_feedback','favorite_imports','book_reviews','experience_feedback','personal_notes','import_priorities')
                          AND (c.relkind <> 'r' OR c.relpersistence <> 'p'
                            OR c.relowner <> (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user)))
                    THEN RAISE EXCEPTION 'Unexpected book feedback table ownership or type'; END IF;
                END $$;
                CREATE TABLE IF NOT EXISTS numa_reader.book_feedback (
                    owner text NOT NULL,
                    book_id text NOT NULL,
                    favorite boolean NOT NULL DEFAULT false,
                    rating smallint CHECK (rating BETWEEN 1 AND 5),
                    PRIMARY KEY (book_id, owner)
                );
                ALTER TABLE numa_reader.readings ADD COLUMN IF NOT EXISTS opened_at timestamptz;
                ALTER TABLE numa_reader.readings ADD COLUMN IF NOT EXISTS path_name text CHECK (char_length(path_name) BETWEEN 1 AND 80);
                CREATE TABLE IF NOT EXISTS numa_reader.personal_notes (
                    reading_id uuid NOT NULL REFERENCES numa_reader.readings(id) ON DELETE CASCADE,
                    id uuid NOT NULL, turn_index integer NOT NULL CHECK (turn_index >= 0),
                    first_word integer NOT NULL CHECK (first_word >= 0),
                    end_word integer NOT NULL CHECK (end_word > first_word),
                    kind text NOT NULL, subject text NOT NULL CHECK (char_length(subject) <= 160),
                    body text NOT NULL CHECK (char_length(body) <= 2000),
                    changed timestamptz NOT NULL DEFAULT now(),
                    PRIMARY KEY (reading_id, id)
                );
                CREATE INDEX IF NOT EXISTS personal_notes_order ON numa_reader.personal_notes(reading_id, changed DESC, id);
                CREATE INDEX IF NOT EXISTS personal_notes_turn ON numa_reader.personal_notes(reading_id, turn_index, first_word);
                CREATE TABLE IF NOT EXISTS numa_reader.favorite_imports (
                    owner text PRIMARY KEY
                );
                CREATE TABLE IF NOT EXISTS numa_reader.book_reviews (
                    book_id text NOT NULL, owner text NOT NULL,
                    reviewer text NOT NULL CHECK (char_length(reviewer) BETWEEN 1 AND 80),
                    review_text text NOT NULL CHECK (char_length(review_text) BETWEEN 1 AND 4000),
                    updated timestamptz NOT NULL DEFAULT now(),
                    PRIMARY KEY (book_id, owner)
                );
                CREATE INDEX IF NOT EXISTS book_reviews_recent ON numa_reader.book_reviews(book_id, updated DESC, owner);
                CREATE TABLE IF NOT EXISTS numa_reader.experience_feedback (
                    id uuid PRIMARY KEY,
                    category text NOT NULL CHECK (category IN ('feedback','complaint','question')),
                    rating smallint CHECK (rating BETWEEN 1 AND 5),
                    message text NOT NULL CHECK (char_length(message) <= 4000),
                    reply_email text CHECK (char_length(reply_email) <= 254),
                    submitted timestamptz NOT NULL DEFAULT now(),
                    email_due timestamptz,
                    email_attempts integer NOT NULL DEFAULT 0,
                    email_sent timestamptz,
                    CHECK (message <> '' OR (category='feedback' AND rating IS NOT NULL))
                );
                CREATE INDEX IF NOT EXISTS experience_feedback_due ON numa_reader.experience_feedback(email_due,id)
                    WHERE email_due IS NOT NULL;
                CREATE TABLE IF NOT EXISTS numa_reader.import_priorities (
                    topic text PRIMARY KEY CHECK (topic IN ('choices','continuity','characters','world','voice')),
                    votes bigint NOT NULL CHECK (votes > 0)
                );
                """, connection, tx);
            await command.ExecuteNonQueryAsync(token);
            await tx.CommitAsync(token);
            feedbackTablesReady = true;
        }
        finally { feedbackLock.Release(); }
    }

    public async Task<IReadOnlyList<BookFeedback>> BookFeedbackAsync(string owner, IReadOnlyList<string> bookIds)
    {
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await using var command = new NpgsqlCommand("""
            SELECT book_id, bool_or(owner = $1 AND favorite), count(*) FILTER (WHERE favorite),
                   max(rating) FILTER (WHERE owner = $1), avg(rating)::double precision, count(rating)
            FROM numa_reader.book_feedback
            WHERE book_id = ANY($2)
            GROUP BY book_id
            """, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = bookIds.ToArray() });
        var result = new List<BookFeedback>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result.Add(new BookFeedback(reader.GetString(0), reader.GetBoolean(1), reader.GetInt64(2),
                reader.IsDBNull(3) ? null : reader.GetInt16(3), reader.IsDBNull(4) ? null : reader.GetDouble(4), reader.GetInt64(5)));
        return result;
    }

    public async Task SetBookFavoriteAsync(string owner, string bookId, bool favorite)
    {
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await using var command = new NpgsqlCommand("""
            INSERT INTO numa_reader.book_feedback(owner, book_id, favorite) VALUES ($1, $2, $3)
            ON CONFLICT (book_id, owner) DO UPDATE SET favorite = EXCLUDED.favorite
            """, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(bookId);
        command.Parameters.AddWithValue(favorite);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<IReadOnlyDictionary<string, long>> ReviewCountsAsync(IReadOnlyList<string> bookIds)
    {
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await using var command = new NpgsqlCommand("SELECT book_id, count(*) FROM numa_reader.book_reviews WHERE book_id = ANY($1) GROUP BY book_id", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = bookIds.ToArray() });
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) counts.Add(reader.GetString(0), reader.GetInt64(1));
        return counts;
    }

    public async Task<IReadOnlyList<BookReview>> ReviewsAsync(string owner, string bookId, int offset, int limit)
    {
        if (offset < 0 || limit is < 1 or > 10) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await using var command = new NpgsqlCommand("""
            SELECT reviewer, review_text, updated, owner = $1 FROM numa_reader.book_reviews
            WHERE book_id = $2 ORDER BY updated DESC, owner LIMIT $3 OFFSET $4
            """, connection);
        command.Parameters.AddWithValue(owner); command.Parameters.AddWithValue(bookId);
        command.Parameters.AddWithValue(limit); command.Parameters.AddWithValue(offset);
        var reviews = new List<BookReview>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) reviews.Add(new(reader.GetString(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2), reader.GetBoolean(3)));
        return reviews;
    }

    public async Task<BookReview?> OwnReviewAsync(string owner, string bookId)
    {
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await using var command = new NpgsqlCommand("SELECT reviewer, review_text, updated FROM numa_reader.book_reviews WHERE book_id = $1 AND owner = $2", connection);
        command.Parameters.AddWithValue(bookId); command.Parameters.AddWithValue(owner);
        await using var reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync() ? new(reader.GetString(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2), true) : null;
    }

    public async Task SaveReviewAsync(string owner, string bookId, string reviewer, string text)
    {
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await using var command = new NpgsqlCommand("""
            INSERT INTO numa_reader.book_reviews(book_id, owner, reviewer, review_text) VALUES ($1, $2, $3, $4)
            ON CONFLICT (book_id, owner) DO UPDATE SET reviewer = EXCLUDED.reviewer, review_text = EXCLUDED.review_text, updated = now()
            """, connection);
        command.Parameters.AddWithValue(bookId); command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(reviewer); command.Parameters.AddWithValue(text);
        await command.ExecuteNonQueryAsync();
    }

    public async Task SeedDevelopmentFeedbackAsync(string? currentOwner = null)
    {
        if (database != "numa_reader_dev")
            throw new InvalidOperationException("Community sample data is available only in the local development database.");
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        await using var samples = new NpgsqlCommand("""
            INSERT INTO numa_reader.book_feedback(owner, book_id, favorite, rating) VALUES
              ('numa-demo-reader-01','nika',true,5), ('numa-demo-reader-01','the-red-glove',true,4),
              ('numa-demo-reader-02','nika',true,4),
              ('numa-demo-reader-03','nika',false,4), ('numa-demo-reader-03','the-red-glove',true,5),
              ('numa-demo-reader-04','nika',true,NULL),
              ('numa-demo-reader-05','nika',false,3), ('numa-demo-reader-05','the-bookshop-by-the-sea',true,5),
              ('numa-demo-reader-06','nika',true,5),
              ('numa-demo-reader-07','nika',false,NULL), ('numa-demo-reader-07','tom-sawyer',true,3),
              ('numa-demo-reader-08','nika',false,4),
              ('numa-demo-reader-09','nika',true,NULL), ('numa-demo-reader-09','the-bookshop-by-the-sea',false,4)
            ON CONFLICT (book_id, owner) DO NOTHING
            """, connection, tx);
        await samples.ExecuteNonQueryAsync();
        await using var reviewSamples = new NpgsqlCommand("""
            INSERT INTO numa_reader.book_reviews(owner, book_id, reviewer, review_text, updated) VALUES
              ('numa-demo-reader-01','nika','Camille Laurent','The atmosphere drew me in, and the choices made the house feel unsettling.', now() - interval '1 day'),
              ('numa-demo-reader-02','nika','Alex Morgan','I liked discovering details at my own pace. The setting stayed with me.', now() - interval '2 days'),
              ('numa-demo-reader-03','nika','Marie Dubois','A tense beginning with interesting choices and vivid descriptions.', now() - interval '3 days'),
              ('numa-demo-reader-04','nika','Sam Taylor','The gradual build of suspense works well. I am curious to explore another path.', now() - interval '4 days'),
              ('numa-demo-reader-05','nika','Léa Martin','The house is memorable, though I wanted a little more time with the opening.', now() - interval '5 days'),
              ('numa-demo-reader-06','nika','Jordan Reed','Engaging and atmospheric. I enjoyed reading through different decisions.', now() - interval '6 days'),
              ('numa-demo-reader-07','nika','Thomas Petit','The sense of unease builds quietly from the first scene.', now() - interval '7 days'),
              ('numa-demo-reader-08','nika','Sarah Bennett','I appreciated the attention to detail and the different ways to begin.', now() - interval '8 days'),
              ('numa-demo-reader-09','nika','Chloé Bernard','A compelling setting with choices I wanted to revisit.', now() - interval '9 days'),
              ('numa-demo-reader-01','the-red-glove','Camille Laurent','A promising mystery with an intriguing setting.', now() - interval '3 days')
            ON CONFLICT (book_id, owner) DO NOTHING
            """, connection, tx);
        await reviewSamples.ExecuteNonQueryAsync();
        if (currentOwner is not null)
        {
            await using var mine = new NpgsqlCommand("""
                INSERT INTO numa_reader.book_feedback(owner, book_id, rating) VALUES ($1, 'nika', 5)
                ON CONFLICT (book_id, owner) DO UPDATE SET rating = EXCLUDED.rating
                WHERE numa_reader.book_feedback.rating IS NULL
                """, connection, tx);
            mine.Parameters.AddWithValue(currentOwner);
            await mine.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task SetBookRatingAsync(string owner, string bookId, int rating)
    {
        if (rating is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(rating));
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await using var command = new NpgsqlCommand("""
            INSERT INTO numa_reader.book_feedback(owner, book_id, rating) VALUES ($1, $2, $3)
            ON CONFLICT (book_id, owner) DO UPDATE SET rating = EXCLUDED.rating
            """, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(bookId);
        command.Parameters.AddWithValue((short)rating);
        await command.ExecuteNonQueryAsync();
    }

    public async Task ImportBookFavoritesAsync(string owner, IReadOnlyList<string> bookIds)
    {
        await using var connection = await OpenAsync();
        await EnsureFeedbackTablesAsync(connection);
        await using var tx = await connection.BeginTransactionAsync();
        await using var marker = new NpgsqlCommand("""
            INSERT INTO numa_reader.favorite_imports(owner) VALUES ($1)
            ON CONFLICT (owner) DO NOTHING RETURNING owner
            """, connection, tx);
        marker.Parameters.AddWithValue(owner);
        if (await marker.ExecuteScalarAsync() is not null && bookIds.Count > 0)
        {
            await using var import = new NpgsqlCommand("""
                INSERT INTO numa_reader.book_feedback(owner, book_id, favorite)
                SELECT $1, book_id, true FROM unnest($2::text[]) AS book_id
                ON CONFLICT (book_id, owner) DO NOTHING
                """, connection, tx);
            import.Parameters.AddWithValue(owner);
            import.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = bookIds.ToArray() });
            await import.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task<ModelTaskSettings> GetAsync(StoryTask task, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(task)) throw new ArgumentOutOfRangeException(nameof(task));
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureModelTableAsync(connection, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT model, reasoning_effort, image_quality, adult_model, adult_reasoning_effort, adult_image_quality
            FROM numa_reader.model_task_settings WHERE task = $1;
            """, connection);
        command.Parameters.AddWithValue(task.ToString());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("The model task setting is missing.");
        return ReadModelSettings(reader,0);
    }

    private static ModelTaskSettings ReadModelSettings(NpgsqlDataReader reader, int first)
    {
        string? Optional(int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
        return new(reader.GetString(first), Optional(first+1), Optional(first+2))
        {
            AdultModel = Optional(first+3),
            AdultReasoningEffort = Optional(first+4),
            AdultImageQuality = Optional(first+5)
        };
    }

    public async Task<IReadOnlyDictionary<StoryTask, ModelTaskSettings>> GetAllModelSettingsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureModelTableAsync(connection, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT task, model, reasoning_effort, image_quality, adult_model, adult_reasoning_effort, adult_image_quality
            FROM numa_reader.model_task_settings WHERE task = ANY($1)
            """, connection);
        command.Parameters.AddWithValue(Enum.GetNames<StoryTask>());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new Dictionary<StoryTask, ModelTaskSettings>();
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!Enum.TryParse<StoryTask>(reader.GetString(0), out var task) || !Enum.IsDefined(task))
                throw new InvalidOperationException("The model settings contain an unknown task.");
            result.Add(task, ReadModelSettings(reader,1));
        }
        if (result.Count != Enum.GetValues<StoryTask>().Length)
            throw new InvalidOperationException("The model settings are incomplete.");
        return result;
    }

    private async Task EnsureModelTableAsync(NpgsqlConnection connection, CancellationToken token)
    {
        if (modelTableReady) return;
        await modelLock.WaitAsync(token);
        try
        {
            if (modelTableReady) return;
            await using var tx = await connection.BeginTransactionAsync(token);
            await using var guard = new NpgsqlCommand("SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.model_task_settings.v1', 0))", connection, tx);
            await guard.ExecuteNonQueryAsync(token);
            await using var command = new NpgsqlCommand("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_catalog.pg_class c
                        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                        WHERE n.nspname = 'numa_reader' AND c.relname = 'model_task_settings'
                          AND (c.relkind <> 'r' OR c.relpersistence <> 'p'
                            OR c.relowner <> (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user)))
                    THEN RAISE EXCEPTION 'Unexpected model settings table ownership or type'; END IF;
                END $$;
                CREATE TABLE IF NOT EXISTS numa_reader.model_task_settings (
                    task text PRIMARY KEY,
                    model text NOT NULL CHECK (length(trim(model)) BETWEEN 1 AND 200),
                    reasoning_effort text CHECK (reasoning_effort IN ('none','minimal','low','medium','high','xhigh')),
                    image_quality text CHECK (image_quality IN ('auto','low','medium','high','xhigh','max'))
                );
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint
                        WHERE conrelid = 'numa_reader.model_task_settings'::regclass
                          AND conname = 'model_task_settings_task_v4') THEN
                        ALTER TABLE numa_reader.model_task_settings DROP CONSTRAINT IF EXISTS model_task_settings_task_check;
                        ALTER TABLE numa_reader.model_task_settings DROP CONSTRAINT IF EXISTS model_task_settings_task_v2;
                        ALTER TABLE numa_reader.model_task_settings DROP CONSTRAINT IF EXISTS model_task_settings_task_v3;
                        ALTER TABLE numa_reader.model_task_settings ADD CONSTRAINT model_task_settings_task_v4
                            CHECK (task IN ('ActionSelection','Reasoning','Prose','Image','VoiceAnalysis','TextToSpeech','SoundEffects'));
                    END IF;
                    IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint
                        WHERE conrelid = 'numa_reader.model_task_settings'::regclass
                          AND conname = 'model_task_settings_adult_v3') THEN
                        ALTER TABLE numa_reader.model_task_settings
                            ADD COLUMN IF NOT EXISTS adult_model text,
                            ADD COLUMN IF NOT EXISTS adult_reasoning_effort text,
                            ADD COLUMN IF NOT EXISTS adult_image_quality text;
                        -- Retain both earlier names so a previous reader skips its more restrictive migration.
                        ALTER TABLE numa_reader.model_task_settings
                            DROP CONSTRAINT IF EXISTS model_task_settings_adult_v1,
                            DROP CONSTRAINT IF EXISTS model_task_settings_adult_v2;
                        ALTER TABLE numa_reader.model_task_settings
                            ADD CONSTRAINT model_task_settings_adult_v1 CHECK (adult_model IS NULL OR
                                (adult_model = trim(adult_model) AND length(adult_model) BETWEEN 1 AND 200)),
                            ADD CONSTRAINT model_task_settings_adult_v2 CHECK (adult_model IS NOT NULL OR
                                (adult_reasoning_effort IS NULL AND adult_image_quality IS NULL)),
                            ADD CONSTRAINT model_task_settings_adult_v3 CHECK (adult_model IS NULL OR
                                (task IN ('ActionSelection','Reasoning','Prose')
                                    AND adult_image_quality IS NULL AND (adult_reasoning_effort IS NULL OR
                                        adult_reasoning_effort IN ('none','minimal','low','medium','high','xhigh'))) OR
                                (task = 'Image' AND adult_reasoning_effort IS NULL
                                    AND (adult_image_quality IS NULL OR
                                        adult_image_quality IN ('auto','low','medium','high','xhigh','max'))) OR
                                (task IN ('TextToSpeech','SoundEffects')
                                    AND adult_reasoning_effort IS NULL AND adult_image_quality IS NULL));
                    END IF;
                END $$;
                """, connection, tx);
            await command.ExecuteNonQueryAsync(token);
            foreach (var task in Enum.GetValues<StoryTask>())
            {
                var defaults = task switch
                {
                    StoryTask.ActionSelection => new ModelTaskSettings("openai/gpt-6.2-sol", "low", null),
                    StoryTask.Reasoning => new ModelTaskSettings("openai/gpt-6.2-astra", "medium", null),
                    StoryTask.Prose => new ModelTaskSettings("anthropic/claude-opus-4.6", "low", null),
                    StoryTask.Image => new ModelTaskSettings("openai/gpt-image-2.6-sunburst", null, "high"),
                    StoryTask.VoiceAnalysis => new ModelTaskSettings("anthropic/claude-opus-5.5", "high", null),
                    StoryTask.TextToSpeech => new ModelTaskSettings("google/gemini-2.5-flash-tts", null, null),
                    StoryTask.SoundEffects => new ModelTaskSettings(ContextSoundEffects.DefaultModel, null, null),
                    _ => throw new ArgumentOutOfRangeException(nameof(task))
                };
                var prefix = $"Numa:Ai:Tasks:{task}:";
                var model = modelConfig?[prefix + "Model"];
                var audio = task is StoryTask.TextToSpeech or StoryTask.SoundEffects;
                var legacy = task is StoryTask.Image or StoryTask.VoiceAnalysis || audio ? null : modelConfig?["Numa:Ai:Model"];
                var effort = audio ? null : modelConfig?[prefix + "ReasoningEffort"];
                var quality = audio ? null : modelConfig?[prefix + "Quality"];
                await using var seed = new NpgsqlCommand("""
                    INSERT INTO numa_reader.model_task_settings(task, model, reasoning_effort, image_quality)
                    VALUES ($1, $2, $3, $4) ON CONFLICT (task) DO NOTHING
                    """, connection, tx);
                seed.Parameters.AddWithValue(task.ToString());
                seed.Parameters.AddWithValue(string.IsNullOrWhiteSpace(model) ? (string.IsNullOrWhiteSpace(legacy) ? defaults.Model : legacy) : model);
                seed.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text,
                    Value = (object?)(string.IsNullOrWhiteSpace(effort) ? (string.IsNullOrWhiteSpace(model) && !string.IsNullOrWhiteSpace(legacy) ? null : defaults.ReasoningEffort) : effort) ?? DBNull.Value });
                seed.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text,
                    Value = (object?)(string.IsNullOrWhiteSpace(quality) ? defaults.ImageQuality : quality) ?? DBNull.Value });
                await seed.ExecuteNonQueryAsync(token);
            }
            await tx.CommitAsync(token);
            modelTableReady = true;
        }
        finally { modelLock.Release(); }
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var connection = await source.OpenConnectionAsync(cancellationToken);
        try
        {
            await CheckIdentityAsync(connection, cancellationToken);
            if (!await CheckAccessAndLayoutAsync(connection, cancellationToken))
                await InitializeTablesAsync(connection, cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private async Task CheckIdentityAsync(NpgsqlConnection connection, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("SELECT current_database(), current_user, session_user", connection);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token) || reader.GetString(0) != database ||
            reader.GetString(1) != AppRole || reader.GetString(2) != AppRole)
            throw new InvalidOperationException("PostgreSQL reported a different database or login. No schema was inspected.");
    }

    private static async Task<bool> CheckAccessAndLayoutAsync(NpgsqlConnection connection, CancellationToken token,
        NpgsqlTransaction? transaction = null)
    {
        const string sql = """
            SELECT r.rolcanlogin AND NOT (r.rolsuper OR r.rolcreaterole OR r.rolcreatedb OR r.rolreplication OR r.rolbypassrls)
                   AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_auth_members m WHERE m.member = r.oid)
                   AND NOT pg_catalog.has_database_privilege(r.oid, current_database(), 'CREATE'),
                   COALESCE(n.nspowner = r.oid, false)
                   AND NOT EXISTS (
                       SELECT 1 FROM pg_catalog.aclexplode(COALESCE(n.nspacl, pg_catalog.acldefault('n', n.nspowner))) acl
                       WHERE acl.grantee <> r.oid AND acl.privilege_type = 'CREATE')
                   AND NOT EXISTS (
                       SELECT 1 FROM pg_catalog.pg_namespace other
                       WHERE other.nspname <> 'numa_reader' AND other.nspname !~ '^pg_'
                         AND pg_catalog.has_schema_privilege(r.oid, other.oid, 'CREATE')),
                   (t.oid IS NULL OR (t.relowner = r.oid AND t.relkind = 'r' AND t.relpersistence = 'p'))
                   AND (idx.oid IS NULL OR (idx.relowner = r.oid AND idx.relkind = 'i' AND i.indrelid = t.oid))
                   AND (j.oid IS NULL OR (j.relowner = r.oid AND j.relkind = 'r' AND j.relpersistence = 'p'))
                   AND (p.oid IS NULL OR (p.relowner = r.oid AND p.relkind = 'r' AND p.relpersistence = 'p'))
                   AND (w.oid IS NULL OR (w.relowner = r.oid AND w.relkind = 'r' AND w.relpersistence = 'p'))
                   AND (wx.oid IS NULL OR (wx.relowner = r.oid AND wx.relkind = 'i' AND wi.indrelid = w.oid)),
                   t.oid IS NOT NULL AND idx.oid IS NOT NULL AND j.oid IS NOT NULL AND p.oid IS NOT NULL
                   AND w.oid IS NOT NULL AND wx.oid IS NOT NULL
            FROM pg_catalog.pg_roles r
            LEFT JOIN pg_catalog.pg_namespace n ON n.nspname = 'numa_reader'
            LEFT JOIN pg_catalog.pg_class t ON t.relnamespace = n.oid AND t.relname = 'readings'
            LEFT JOIN pg_catalog.pg_class idx ON idx.relnamespace = n.oid AND idx.relname = 'readings_shelf'
            LEFT JOIN pg_catalog.pg_index i ON i.indexrelid = idx.oid
            LEFT JOIN pg_catalog.pg_class j ON j.relnamespace = n.oid AND j.relname = 'reading_journal'
            LEFT JOIN pg_catalog.pg_class p ON p.relnamespace = n.oid AND p.relname = 'reading_chapter_plans'
            LEFT JOIN pg_catalog.pg_class w ON w.relnamespace = n.oid AND w.relname = 'reading_chapter_work'
            LEFT JOIN pg_catalog.pg_class wx ON wx.relnamespace = n.oid AND wx.relname = 'reading_chapter_work_due'
            LEFT JOIN pg_catalog.pg_index wi ON wi.indexrelid = wx.oid
            WHERE r.rolname = session_user
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token) || !reader.GetBoolean(0))
            throw new InvalidOperationException("The Numa login must have no elevated role flags, role memberships or database CREATE privilege.");
        if (!reader.GetBoolean(1))
            throw new InvalidOperationException("Provision numa_reader as the app-owned schema; only that login may create there and it must not create in other user schemas.");
        if (reader.IsDBNull(2) || !reader.GetBoolean(2))
            throw new InvalidOperationException("Existing Numa persistence objects must belong to numa_reader_app and have the expected table and index identities.");
        return reader.GetBoolean(3);
    }

    private async Task InitializeTablesAsync(NpgsqlConnection connection, CancellationToken token)
    {
        await using var tx = await connection.BeginTransactionAsync(token);
        // DDL is transactional. The database-scoped lock protects two fresh app instances starting together.
        await using var serialize = new NpgsqlCommand(
            "SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.readings.v1', 0))",
            connection, tx);
        await serialize.ExecuteNonQueryAsync(token);
        if (!await CheckAccessAndLayoutAsync(connection, token, tx))
        {
            var sql = $"""
                CREATE TABLE IF NOT EXISTS numa_reader.readings (
                    id uuid PRIMARY KEY, owner text NOT NULL, revision integer NOT NULL,
                    updated timestamptz NOT NULL, book_id text NOT NULL, title text NOT NULL,
                    scene_title text NOT NULL, ended boolean NOT NULL, save_json jsonb NOT NULL
                );
                CREATE INDEX IF NOT EXISTS readings_shelf ON numa_reader.readings(owner, updated DESC, id);
                CREATE TABLE IF NOT EXISTS numa_reader.reading_journal (
                    reading_id uuid NOT NULL REFERENCES numa_reader.readings(id) ON DELETE CASCADE,
                    turn_no integer NOT NULL CHECK (turn_no > 0),
                    entry bytea NOT NULL,
                    PRIMARY KEY (reading_id, turn_no)
                );
                CREATE TABLE IF NOT EXISTS numa_reader.reading_chapter_plans (
                    reading_id uuid PRIMARY KEY REFERENCES numa_reader.readings(id) ON DELETE CASCADE,
                    edition_digest text NOT NULL,
                    reading_revision integer NOT NULL CHECK (reading_revision >= 0),
                    version uuid NOT NULL,
                    payload bytea NOT NULL CHECK (octet_length(payload) BETWEEN 1 AND {StoredChapterPlan.MaximumBytes})
                );
                CREATE TABLE IF NOT EXISTS numa_reader.reading_chapter_work (
                    reading_id uuid PRIMARY KEY REFERENCES numa_reader.readings(id) ON DELETE CASCADE,
                    reading_revision integer NOT NULL CHECK (reading_revision >= 0),
                    due timestamptz NOT NULL
                );
                CREATE INDEX IF NOT EXISTS reading_chapter_work_due ON numa_reader.reading_chapter_work(due,reading_id);
                """;
            await using var create = new NpgsqlCommand(sql, connection, tx);
            await create.ExecuteNonQueryAsync(token);
        }
        await tx.CommitAsync(token);
    }

    public async Task<IReadOnlyList<RatingDisplay>> RatingMatrixAsync()
    {
        await ratingLock.WaitAsync();
        try
        {
            if (ratingMatrix is not null) return ratingMatrix;
            ratingMatrix = await LoadRatingMatrixAsync();
            return ratingMatrix;
        }
        finally { ratingLock.Release(); }
    }

    private async Task<IReadOnlyList<RatingDisplay>> LoadRatingMatrixAsync()
    {
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var serialize = new NpgsqlCommand(
            "SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.rating_display.v1', 0))",
            connection, transaction);
        await serialize.ExecuteNonQueryAsync();
        await using var command = new NpgsqlCommand("""
            DO $$
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM pg_catalog.pg_class c
                    JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'numa_reader' AND c.relname = 'rating_display'
                      AND (c.relkind <> 'r' OR c.relpersistence <> 'p'
                           OR c.relowner <> (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user))
                ) THEN
                    RAISE EXCEPTION 'Unexpected rating display table ownership or type';
                END IF;
            END $$;
            CREATE TABLE IF NOT EXISTS numa_reader.rating_display (
                country text NOT NULL CHECK (country ~ '^[A-Z]{2}$'),
                minimum_age integer NOT NULL CHECK (minimum_age BETWEEN 0 AND 120),
                label text NOT NULL CHECK (length(label) BETWEEN 1 AND 12),
                badge_style text NOT NULL CHECK (badge_style IN ('standard', 'fr', 'us')),
                PRIMARY KEY (country, minimum_age)
            );
            INSERT INTO numa_reader.rating_display(country, minimum_age, label, badge_style)
            SELECT country, age, age::text || '+',
                   CASE country WHEN 'FR' THEN 'fr' WHEN 'US' THEN 'us' ELSE 'standard' END
            FROM unnest(string_to_array('AD AL AM AT AZ BA BE BG BY CH CY CZ DE DK EE ES FI FR GB GE GR HR HU IE IS IT LI LT LU LV MC MD ME MK MT NL NO PL PT RO RS RU SE SI SK SM TR UA US VA XK', ' ')) AS country
            CROSS JOIN generate_series(0, 120) AS age
            ON CONFLICT (country, minimum_age) DO NOTHING;
            UPDATE numa_reader.rating_display
            SET label = '-' || minimum_age::text
            WHERE country = 'FR' AND minimum_age IN (10, 12, 16, 18)
              AND label = minimum_age::text || '+' AND badge_style = 'fr';
            SELECT country, minimum_age, label, badge_style
            FROM numa_reader.rating_display;
            """, connection, transaction);
        var result = new List<RatingDisplay>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                result.Add(new RatingDisplay(reader.GetString(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3)));
        }
        await transaction.CommitAsync();
        return result;
    }

    public async Task DeleteAsync(string owner, Guid id, CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await using var command = new NpgsqlCommand("DELETE FROM numa_reader.readings WHERE owner = $1 AND id = $2", connection);
        command.Parameters.Add(new NpgsqlParameter { Value = owner });
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        if (await command.ExecuteNonQueryAsync(token) != 1)
            throw new KeyNotFoundException("This reading is unavailable.");
    }

    public async Task<IReadOnlyList<RunCard>> ListAsync(string owner)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("""
            SELECT id, book_id, title, scene_title, updated, ended FROM numa_reader.readings
            WHERE owner = $1 AND numa_reader.can_read_upload(owner,book_id,true) ORDER BY updated DESC, id
            """, connection);
        command.Parameters.Add(new NpgsqlParameter { Value = owner });
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<RunCard>();
        while (await reader.ReadAsync())
            rows.Add(new RunCard(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetFieldValue<DateTimeOffset>(4), reader.GetBoolean(5)));
        return rows;
    }
}
