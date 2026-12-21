using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Numa.Core;

namespace Numa.Web.Services;

public sealed record SoundPlacementSummary(string Edition,int Active,int Pending);

public sealed partial class PostgresReadingStore
{
    public async Task<SoundPlacementSummary?> SoundPlacementSummaryAsync(string bookId,CancellationToken token)
    {
        if (IsUploadBookId(bookId)) return null;
        await using var connection=await OpenAsync(token);
        await EnsureCatalogAsync(connection,token);
        await using var command=new NpgsqlCommand("""
            SELECT edition,
                (SELECT count(*)::integer FROM numa_reader.sound_performances s
                 WHERE s.book_id=e.book_id AND s.edition=e.edition),
                (SELECT count(*)::integer FROM numa_reader.pending_sound_placements p WHERE p.book_id=e.book_id)
            FROM numa_reader.book_editions e WHERE book_id=$1
            ORDER BY string_to_array(edition,'.')::integer[] DESC,edition LIMIT 1
            """,connection);
        command.Parameters.AddWithValue(bookId);
        await using var rows=await command.ExecuteReaderAsync(token);
        return await rows.ReadAsync(token) ? new(rows.GetString(0),rows.GetInt32(1),rows.GetInt32(2)) : null;
    }

    private static async Task<IReadOnlyList<SoundPerformance>> ReadPublishedPerformancesAsync(
        NpgsqlConnection connection, NpgsqlTransaction tx, string bookId, string edition, CancellationToken token)
    {
        var events = new List<SoundPerformance>();
        await using var read = new NpgsqlCommand("""
            SELECT s.scene_id, s.event_key, s.parts, s.digest=e.digest
            FROM numa_reader.sound_performances s
            JOIN numa_reader.book_editions e USING (book_id, edition)
            WHERE s.book_id=$1 AND s.edition=$2
            ORDER BY s.scene_id, s.event_key LIMIT $3
            """, connection, tx);
        read.Parameters.AddWithValue(bookId);
        read.Parameters.AddWithValue(edition);
        read.Parameters.AddWithValue(SoundPerformanceSheet.MaximumEvents + 1);
        await using (var rows = await read.ExecuteReaderAsync(token))
        {
            while (await rows.ReadAsync(token))
            {
                if (!rows.GetBoolean(3) || events.Count == SoundPerformanceSheet.MaximumEvents)
                    throw new InvalidDataException("The saved performances do not match the published edition.");
                events.Add(new(rows.GetString(0), rows.GetString(1), ReadSoundParts(rows, 2)));
            }
        }
        return events;
    }

    // Publication owns the title lock and the transaction. Load the previous
    // text only when there are active events to relocate. Reviews from earlier
    // editions remain pending until an author explicitly places or dismisses them.
    private static async Task CarrySoundPerformancesAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        string previousEdition, PublishedBook current, CancellationToken token)
    {
        var bookId = current.Book.Id;
        var events = await ReadPublishedPerformancesAsync(connection, tx, bookId, previousEdition, token);
        if (events.Count == 0) return;

        var previous = await ReadSoundEditionAsync(connection, tx, bookId, previousEdition, token);
        var result = SoundCarryover.Match(previous.Book, current.Book, events, token);
        if (result.Matched.Length + result.Unresolved.Length != events.Count)
            throw new InvalidDataException("The sound review did not account for every performance.");
        if (result.Matched.Length > 0)
        {
            var sheet = new SoundPerformanceSheet(1, bookId, current.Book.Edition, current.Digest, result.Matched);
            await WriteSoundPerformancesAsync(connection, tx, current, sheet, replace: false, token);
        }
        if (result.Unresolved.Length == 0) return;
        await using var pending = new NpgsqlCommand("""
            INSERT INTO numa_reader.pending_sound_placements
                (book_id,origin_edition,origin_digest,target_edition,scene_id,event_key,parts,evidence,reason)
            SELECT $1,$2,$3,$4,r."event"->>'sceneId',r."event"->>'key',r."event"->'parts',r.evidence,r.reason
            FROM jsonb_to_recordset($5) AS r("event" jsonb, evidence text, reason text)
            """, connection, tx);
        pending.Parameters.AddWithValue(bookId);
        pending.Parameters.AddWithValue(previousEdition);
        pending.Parameters.AddWithValue(previous.Digest);
        pending.Parameters.AddWithValue(current.Book.Edition);
        pending.Parameters.AddWithValue(NpgsqlDbType.Jsonb, JsonSerializer.Serialize(result.Unresolved, Json));
        await pending.ExecuteNonQueryAsync(token);
    }

    private static async Task<PublishedBook> ReadSoundEditionAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        string bookId, string edition, CancellationToken token)
    {
        var catalog = new BookCatalog();
        catalog.Replace(await ReadEditionsAsync(connection, tx, bookId, edition, token), token);
        return catalog.Edition(bookId, edition);
    }

    public async Task<IReadOnlyList<PendingSoundPlacement>> PendingSoundPlacementsAsync(string bookId,
        int offset, int take, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (take is < 1 or > 25) throw new ArgumentOutOfRangeException(nameof(take));
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var select = new NpgsqlCommand("""
            SELECT origin_edition, origin_digest, target_edition, scene_id, event_key, parts, evidence, reason
            FROM numa_reader.pending_sound_placements WHERE book_id=$1
            ORDER BY origin_digest, scene_id, event_key LIMIT $2 OFFSET $3
            """, connection);
        select.Parameters.AddWithValue(bookId);
        select.Parameters.AddWithValue(take);
        select.Parameters.AddWithValue(offset);
        var result = new List<PendingSoundPlacement>(take);
        await using var rows = await select.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token))
        {
            var original = new SoundPerformance(rows.GetString(3), rows.GetString(4), ReadSoundParts(rows, 5));
            result.Add(new(rows.GetString(0), rows.GetString(1), rows.GetString(2),
                new(original, rows.GetString(6), rows.GetString(7))));
        }
        return result;
    }

    public async Task ResolveSoundPlacementAsync(string bookId, string originDigest, string sceneId, string key,
        string targetDigest, string? targetScene, string? targetKey, CancellationToken token)
    {
        if ((targetScene is null) != (targetKey is null))
            throw new InvalidDataException("Select both a target scene and a sound event, or dismiss the placement.");
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockBookPublicationAsync(connection, tx, bookId, token);
        // A stale dismissal cannot discard a newer review. If the requested
        // move fails any check, rollback restores the original pending item.
        await using var claim = new NpgsqlCommand("""
            DELETE FROM numa_reader.pending_sound_placements p USING numa_reader.book_editions e
            WHERE p.book_id=$1 AND p.origin_digest=$2 AND p.scene_id=$3 AND p.event_key=$4
              AND e.book_id=p.book_id AND e.edition=p.target_edition AND e.digest=$5
            RETURNING p.target_edition, p.parts
            """, connection, tx);
        claim.Parameters.AddWithValue(bookId);
        claim.Parameters.AddWithValue(originDigest);
        claim.Parameters.AddWithValue(sceneId);
        claim.Parameters.AddWithValue(key);
        claim.Parameters.AddWithValue(targetDigest);
        string edition;
        SoundPart[] parts;
        await using (var rows = await claim.ExecuteReaderAsync(token))
        {
            if (!await rows.ReadAsync(token))
                throw new InvalidOperationException("The pending sound or edition changed. Reload the sound review.");
            edition = rows.GetString(0);
            parts = ReadSoundParts(rows, 1);
        }
        if (targetScene is not null && targetKey is not null)
        {
            await using var capacity = new NpgsqlCommand("""
                SELECT count(*) < $4 AND count(*) FILTER (WHERE scene_id=$3) < $5
                FROM numa_reader.sound_performances WHERE book_id=$1 AND edition=$2
                """, connection, tx);
            capacity.Parameters.AddWithValue(bookId);
            capacity.Parameters.AddWithValue(edition);
            capacity.Parameters.AddWithValue(targetScene);
            capacity.Parameters.AddWithValue(SoundPerformanceSheet.MaximumEvents);
            capacity.Parameters.AddWithValue(StorySound.MaximumPassageSounds);
            if (await capacity.ExecuteScalarAsync(token) is not true)
                throw new InvalidOperationException("The edition or scene has reached its limit for sound performances.");
            var published = await ReadSoundEditionAsync(connection, tx, bookId, edition, token);
            var sheet = new SoundPerformanceSheet(1, bookId, edition, targetDigest, [new(targetScene, targetKey, parts)]);
            await WriteSoundPerformancesAsync(connection, tx, published, sheet, replace: false, token);
        }
        await tx.CommitAsync(token);
    }
}
