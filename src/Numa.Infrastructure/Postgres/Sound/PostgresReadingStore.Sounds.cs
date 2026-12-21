using System.Buffers.Binary;
using System.Security.Cryptography;
using Numa.Core;
using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IGeneratedSoundCache,IReadingSoundPlanCache
{
    private static async Task EnsureGeneratedSoundsAsync(NpgsqlConnection connection,NpgsqlTransaction tx)
    {
        await using var command = new NpgsqlCommand($$"""
            CREATE TABLE IF NOT EXISTS numa_reader.generated_sound_prompts (
                context_hash bytea PRIMARY KEY CHECK (octet_length(context_hash)=32),
                prompt text NOT NULL CHECK (length(trim(prompt)) BETWEEN 1 AND 1000),
                revision bigint NOT NULL DEFAULT 1 CHECK (revision>0)
            );
            CREATE OR REPLACE FUNCTION numa_reader.revise_generated_sound_prompt() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog AS $fn$
                BEGIN
                    IF OLD.prompt IS DISTINCT FROM NEW.prompt THEN NEW.revision := OLD.revision + 1;
                    ELSE NEW.revision := OLD.revision; END IF;
                    RETURN NEW;
                END;
                $fn$;
            CREATE OR REPLACE TRIGGER revise_generated_sound_prompt
                BEFORE UPDATE ON numa_reader.generated_sound_prompts
                FOR EACH ROW EXECUTE FUNCTION numa_reader.revise_generated_sound_prompt();
            CREATE TABLE IF NOT EXISTS numa_reader.generated_sounds (
                recording_id bytea PRIMARY KEY CHECK (octet_length(recording_id)=32),
                context_hash bytea NOT NULL REFERENCES numa_reader.generated_sound_prompts(context_hash) ON DELETE CASCADE,
                prompt_revision bigint NOT NULL CHECK (prompt_revision>0),
                prompt text NOT NULL,
                model text NOT NULL,
                content_hash bytea NOT NULL CHECK (octet_length(content_hash)=32),
                content bytea NOT NULL,
                created timestamptz NOT NULL DEFAULT now(),
                UNIQUE(context_hash,prompt_revision)
            );
            -- Legacy clips remain available for listening and manual assignment.
            -- Their original duration and loop requirement cannot be inferred.
            DO $$ BEGIN
                IF (SELECT count(*) FROM pg_catalog.pg_attribute
                    WHERE attrelid='numa_reader.generated_sounds'::regclass AND NOT attisdropped
                    AND attname IN ('duration_seconds','loop','match_hash','approved')) < 4 THEN
                    ALTER TABLE numa_reader.generated_sounds
                        ADD COLUMN IF NOT EXISTS duration_seconds smallint,
                        ADD COLUMN IF NOT EXISTS loop boolean,
                        ADD COLUMN IF NOT EXISTS match_hash bytea CHECK (octet_length(match_hash)=32),
                        ADD COLUMN IF NOT EXISTS approved boolean NOT NULL DEFAULT false;
                END IF;
                -- Older catalogues used the provider limits (30 s and 2 MiB).
                -- Install both checks atomically, once, without rewriting takes.
                IF NOT EXISTS (SELECT FROM pg_catalog.pg_constraint
                    WHERE conrelid='numa_reader.generated_sounds'::regclass
                    AND conname='generated_sounds_catalogue_bounds_v2') THEN
                    ALTER TABLE numa_reader.generated_sounds
                        DROP CONSTRAINT IF EXISTS generated_sounds_content_check,
                        DROP CONSTRAINT IF EXISTS generated_sounds_duration_seconds_check,
                        ADD CONSTRAINT generated_sounds_catalogue_bounds_v2 CHECK (
                            octet_length(content) BETWEEN 12 AND {{StoryRecording.MaximumBytes}}
                            AND (duration_seconds IS NULL OR duration_seconds BETWEEN 1 AND {{StoryRecording.MaximumCatalogueSeconds}}));
                END IF;
            END $$;
            CREATE INDEX IF NOT EXISTS generated_sounds_catalogue
                ON numa_reader.generated_sounds(created DESC,recording_id DESC);
            CREATE INDEX IF NOT EXISTS generated_sounds_reusable
                ON numa_reader.generated_sounds(match_hash,created,recording_id) WHERE approved;
            CREATE TABLE IF NOT EXISTS numa_reader.generated_sound_plans (
                context_hash bytea PRIMARY KEY CHECK (octet_length(context_hash)=32),
                plan jsonb NOT NULL
            );
            """,connection,tx);
        await command.ExecuteNonQueryAsync();
        await EnsureSoundSearchAsync(connection,tx);
    }

    public async Task<SoundPlaylist?> FindSoundPlanAsync(byte[] key,CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("SELECT plan FROM numa_reader.generated_sound_plans WHERE context_hash=$1",connection);
        command.Parameters.AddWithValue(key);
        return await command.ExecuteScalarAsync(token) is string plan ? System.Text.Json.JsonSerializer.Deserialize<SoundPlaylist>(plan,Json) : null;
    }

    public async Task<SoundPlaylist> SaveSoundPlanAsync(byte[] key,SoundPlaylist plan,CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        await using var command = new NpgsqlCommand("""
            INSERT INTO numa_reader.generated_sound_plans(context_hash,plan) VALUES($1,$2)
            ON CONFLICT (context_hash) DO UPDATE SET plan=generated_sound_plans.plan
            RETURNING plan
            """,connection);
        command.Parameters.AddWithValue(key);
        command.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Jsonb,System.Text.Json.JsonSerializer.Serialize(plan,Json));
        var stored = (string)(await command.ExecuteScalarAsync(token))!;
        return System.Text.Json.JsonSerializer.Deserialize<SoundPlaylist>(stored,Json)
            ?? throw new InvalidDataException("The saved sound plan is unavailable.");
    }

    public async Task<byte[]?> ResolveSoundAsync(byte[] context, string prompt,
        Func<string,CancellationToken,Task<GeneratedSound?>>? create, CancellationToken token, SoundFormat? format = null)
    {
        if (context.Length != 32) throw new ArgumentException("Expected a SHA-256 sound context.",nameof(context));
        await using var operation = await OpenOperationAsync(token);
        var connection = operation.Connection;
        await EnsureAccountsAsync(connection,token);
        var existing = await SoundVersionAsync(connection,null,context,token);
        if (existing?.Recording is { } hit) return hit;
        if (create is null)
            return format is null ? null : await MatchAsync(connection,null,format.MatchHash(existing?.Prompt ?? prompt),token);

        await using var tx = await connection.BeginTransactionAsync(token);
        await using var guard = new NpgsqlCommand("SELECT pg_catalog.pg_advisory_xact_lock($1,$2)",connection,tx);
        guard.Parameters.AddWithValue(BinaryPrimitives.ReadInt32BigEndian(context));
        guard.Parameters.AddWithValue(BinaryPrimitives.ReadInt32BigEndian(context.AsSpan(4)));
        await guard.ExecuteNonQueryAsync(token);
        var version = await SoundVersionAsync(connection,tx,context,token);
        if (version is null)
        {
            await using var seed = new NpgsqlCommand("""
                INSERT INTO numa_reader.generated_sound_prompts(context_hash,prompt) VALUES($1,$2)
                ON CONFLICT (context_hash) DO NOTHING
                """,connection,tx);
            seed.Parameters.AddWithValue(context);
            seed.Parameters.AddWithValue(prompt);
            await seed.ExecuteNonQueryAsync(token);
            version = await SoundVersionAsync(connection,tx,context,token) ??
                throw new InvalidOperationException("The generated sound prompt is unavailable.");
        }
        if (version.Recording is { } completed)
        {
            await tx.CommitAsync(token);
            return completed;
        }

        var match = format?.MatchHash(version.Prompt);
        if (match is not null && await MatchAsync(connection,tx,match,token) is { } shared)
        {
            await tx.CommitAsync(token);
            return shared;
        }
        var clip = await create(version.Prompt,token);
        if (clip is null)
        {
            await tx.CommitAsync(token);
            return null;
        }
        var recording = RandomNumberGenerator.GetBytes(32);
        using var settlement = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var insert = new NpgsqlCommand("""
            INSERT INTO numa_reader.generated_sounds(recording_id,context_hash,prompt_revision,prompt,model,content_hash,content,
                duration_seconds,loop,match_hash) VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10)
            """,connection,tx);
        insert.Parameters.AddWithValue(recording);
        insert.Parameters.AddWithValue(context);
        insert.Parameters.AddWithValue(version.Revision);
        insert.Parameters.AddWithValue(version.Prompt);
        insert.Parameters.AddWithValue(clip.Model);
        insert.Parameters.AddWithValue(SHA256.HashData(clip.Audio));
        insert.Parameters.AddWithValue(clip.Audio);
        insert.Parameters.AddWithValue(NpgsqlDbType.Smallint,format is null ? DBNull.Value : checked((short)format.Seconds));
        insert.Parameters.AddWithValue(NpgsqlDbType.Boolean,format is null ? DBNull.Value : format.Loop);
        insert.Parameters.AddWithValue(NpgsqlDbType.Bytea,(object?)match ?? DBNull.Value);
        await insert.ExecuteNonQueryAsync(settlement.Token);
        await tx.CommitAsync(settlement.Token);
        return recording;
    }

    private static async Task<byte[]?> MatchAsync(NpgsqlConnection connection,NpgsqlTransaction? tx,
        byte[] match,CancellationToken token)
    {
        await using var find = new NpgsqlCommand("""
            SELECT recording_id FROM numa_reader.generated_sounds
            WHERE approved AND match_hash=$1 ORDER BY created,recording_id LIMIT 1
            """,connection,tx);
        find.Parameters.AddWithValue(match);
        return (byte[]?)await find.ExecuteScalarAsync(token);
    }

    private sealed record SoundVersion(string Prompt,long Revision,byte[]? Recording);

    private static async Task<SoundVersion?> SoundVersionAsync(NpgsqlConnection connection,NpgsqlTransaction? tx,
        byte[] context,CancellationToken token)
    {
        const string query = """
            SELECT p.prompt,p.revision,s.recording_id FROM numa_reader.generated_sound_prompts p
            LEFT JOIN numa_reader.generated_sounds s ON s.context_hash=p.context_hash AND s.prompt_revision=p.revision
            WHERE p.context_hash=$1
            """;
        await using var command = new NpgsqlCommand(tx is null ? query : query + " FOR SHARE OF p",connection,tx);
        command.Parameters.AddWithValue(context);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return null;
        return new(reader.GetString(0),reader.GetInt64(1),reader.IsDBNull(2) ? null : reader.GetFieldValue<byte[]>(2));
    }

    public Task<byte[]?> SoundAsync(byte[] hash,CancellationToken token) => ReadSoundAsync(hash,false,token);

    public Task<byte[]?> ApprovedAudioAsync(byte[] id,CancellationToken token) => ReadSoundAsync(id,true,token);

    private async Task<byte[]?> ReadSoundAsync(byte[] hash,bool approvedOnly,CancellationToken token)
    {
        if (hash.Length != 32) return null;
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection,token);
        await using var command = new NpgsqlCommand("""
            SELECT content,content_hash FROM numa_reader.generated_sounds WHERE recording_id=$1 AND (NOT $2 OR approved)
            """,connection);
        command.Parameters.AddWithValue(hash);
        command.Parameters.AddWithValue(approvedOnly);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return null;
        var bytes = reader.GetFieldValue<byte[]>(0);
        return SHA256.HashData(bytes).AsSpan().SequenceEqual(reader.GetFieldValue<byte[]>(1)) ? bytes : null;
    }
}
