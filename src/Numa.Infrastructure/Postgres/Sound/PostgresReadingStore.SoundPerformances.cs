using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : ISoundPerformanceStore
{
    private static async Task EnsureSoundPerformancesAsync(NpgsqlConnection connection, NpgsqlTransaction tx)
    {
        await using var command = new NpgsqlCommand($$"""
            DO $$ BEGIN
                IF EXISTS (
                    SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                    WHERE n.nspname='numa_reader' AND c.relname IN ('sound_performances','pending_sound_placements')
                      AND (c.relkind <> 'r' OR c.relpersistence <> 'p'
                        OR c.relowner <> (SELECT oid FROM pg_catalog.pg_roles WHERE rolname=current_user)))
                THEN RAISE EXCEPTION 'Unexpected sound performance table ownership or type'; END IF;
            END $$;
            CREATE TABLE IF NOT EXISTS numa_reader.sound_performances (
                book_id text NOT NULL, edition text NOT NULL, digest text NOT NULL,
                scene_id text NOT NULL, event_key text COLLATE "C" NOT NULL,
                parts jsonb NOT NULL CHECK (jsonb_typeof(parts)='array'
                    AND jsonb_array_length(parts) BETWEEN 1 AND {{SoundPerformanceSheet.MaximumParts}}),
                PRIMARY KEY (book_id, edition, scene_id, event_key),
                FOREIGN KEY (book_id, edition) REFERENCES numa_reader.book_editions ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS sound_performances_scene
                ON numa_reader.sound_performances(digest, scene_id, event_key);
            -- The review follows the target title. Keep only the original
            -- event and its short evidence when the source edition retires.
            CREATE TABLE IF NOT EXISTS numa_reader.pending_sound_placements (
                book_id text NOT NULL, origin_edition text NOT NULL, origin_digest text NOT NULL,
                target_edition text NOT NULL, scene_id text NOT NULL, event_key text COLLATE "C" NOT NULL,
                parts jsonb NOT NULL CHECK (jsonb_typeof(parts)='array'
                    AND jsonb_array_length(parts) BETWEEN 1 AND {{SoundPerformanceSheet.MaximumParts}}),
                evidence text NOT NULL CHECK (char_length(evidence)<=200), reason text NOT NULL,
                PRIMARY KEY (book_id, origin_digest, scene_id, event_key),
                FOREIGN KEY (book_id, target_edition) REFERENCES numa_reader.book_editions ON DELETE CASCADE
            );
            """, connection, tx);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<IReadOnlyList<SoundPerformance>> PerformancesAsync(string digest, string sceneId, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var command = new NpgsqlCommand("""
            SELECT event_key, parts FROM numa_reader.sound_performances
            WHERE digest=$1 AND scene_id=$2 ORDER BY event_key LIMIT $3
            """, connection);
        command.Parameters.AddWithValue(digest);
        command.Parameters.AddWithValue(sceneId);
        command.Parameters.AddWithValue(StorySound.MaximumPassageSounds);
        var result = new List<SoundPerformance>();
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token)) result.Add(new(sceneId, rows.GetString(0), ReadSoundParts(rows, 1)));
        return result;
    }

    private static SoundPart[] ReadSoundParts(NpgsqlDataReader rows, int column) =>
        JsonSerializer.Deserialize<SoundPart[]>(rows.GetString(column), Json)
        ?? throw new InvalidDataException("A saved sound performance has no parts.");

    public async Task SavePerformancesAsync(SoundPerformanceSheet sheet, CancellationToken token,
        SoundPerformanceSheet? expected=null)
    {
        token.ThrowIfCancellationRequested();
        var catalog = new BookCatalog();
        catalog.Replace(await LoadTitleAsync(sheet.BookId,token:token),token);
        var published = catalog.Edition(sheet.BookId,sheet.Edition);
        if (published.Digest!=sheet.Digest) throw new InvalidOperationException("The selected edition changed.");
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockBookPublicationAsync(connection, tx, sheet.BookId, token);
        await using var edition = new NpgsqlCommand("""
            SELECT digest FROM numa_reader.book_editions WHERE book_id=$1 AND edition=$2 FOR SHARE
            """, connection, tx);
        edition.Parameters.AddWithValue(sheet.BookId);
        edition.Parameters.AddWithValue(sheet.Edition);
        if (await edition.ExecuteScalarAsync(token) is not string digest || digest != sheet.Digest)
            throw new InvalidOperationException("The sound sheet does not match the published edition.");
        if (expected!=null)
        {
            expected.Validate(published);
            var current=await ReadPublishedPerformancesAsync(connection,tx,sheet.BookId,sheet.Edition,token);
            var previous=expected.Events.ToDictionary(e=>(e.SceneId,e.Key));
            if (current.Count!=previous.Count || current.Any(e=>!previous.TryGetValue((e.SceneId,e.Key),out var prior) ||
                !prior.Parts.SequenceEqual(e.Parts)))
                throw new InvalidOperationException("Sound direction changed after the review. Refresh the sheet first.");
        }
        await WriteSoundPerformancesAsync(connection, tx, published, sheet, replace: true, token);
        await tx.CommitAsync(token);
    }

    // Callers hold the title's publication lock. Manual sheets replace the
    // complete edition. Carried and author-placed events may only fill a gap.
    private static async Task WriteSoundPerformancesAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        ISoundEdition published, SoundPerformanceSheet sheet, bool replace, CancellationToken token)
    {
        sheet.Validate(published);
        var events = JsonSerializer.Serialize(sheet.Events, Json);

        // Lock each approved take once for the duration of the replacement.
        await using var check = new NpgsqlCommand("""
            WITH requested AS (
                SELECT DISTINCT decode(part->>'recordingId', 'hex') AS id
                FROM jsonb_array_elements($1) AS events(item)
                CROSS JOIN LATERAL jsonb_array_elements(item->'parts') AS parts(part)
            ), approved AS (
                SELECT s.recording_id FROM numa_reader.generated_sounds s
                JOIN requested r ON r.id=s.recording_id WHERE s.approved FOR SHARE OF s
            )
            SELECT (SELECT count(*) FROM requested)=(SELECT count(*) FROM approved)
            """, connection, tx);
        check.Parameters.AddWithValue(NpgsqlDbType.Jsonb, events);
        if (await check.ExecuteScalarAsync(token) is not true)
            throw new InvalidOperationException("Every sound part must reference an approved recording in the sound library.");

        if (replace)
        {
            await using var remove = new NpgsqlCommand(
                "DELETE FROM numa_reader.sound_performances WHERE book_id=$1 AND edition=$2", connection, tx);
            remove.Parameters.AddWithValue(sheet.BookId);
            remove.Parameters.AddWithValue(sheet.Edition);
            await remove.ExecuteNonQueryAsync(token);
        }
        await using var insert = new NpgsqlCommand("""
            INSERT INTO numa_reader.sound_performances(book_id,edition,digest,scene_id,event_key,parts)
            SELECT $1,$2,$3,e."sceneId",e.key,e.parts
            FROM jsonb_to_recordset($4) AS e("sceneId" text, key text, parts jsonb)
            ON CONFLICT DO NOTHING
            """, connection, tx);
        insert.Parameters.AddWithValue(sheet.BookId);
        insert.Parameters.AddWithValue(sheet.Edition);
        insert.Parameters.AddWithValue(sheet.Digest);
        insert.Parameters.AddWithValue(NpgsqlDbType.Jsonb, events);
        if (await insert.ExecuteNonQueryAsync(token) != sheet.Events.Length)
            throw new InvalidOperationException("The selected sound event already has a performance.");
    }
}
