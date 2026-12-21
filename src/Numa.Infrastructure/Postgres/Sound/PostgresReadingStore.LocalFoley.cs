using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private void RequireLocalFoleyDatabase()
    {
        var host = new NpgsqlConnectionStringBuilder(source.ConnectionString).Host;
        if (!MirrorDevelopmentPackages || host is not ("127.0.0.1" or "localhost" or "::1"))
            throw new InvalidOperationException("Private sound packs require a local Numa development database.");
    }

    private static async Task<int> SyncLocalRecordingsAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        FoleyPackIndex index, CancellationToken token)
    {
        // Compare metadata in one pass. Repeat imports don't fetch, upload or
        // overwrite any audio. A change of content or rights needs a new ID.
        var changes = new List<(FoleyPackClip Clip, bool Insert)>();
        await using (var diff = new NpgsqlCommand("""
            SELECT item->>'id', saved.recording_id IS NULL,
                saved.content_hash IS DISTINCT FROM decode(item->>'hash','hex')
                    OR (saved.shared_id IS NOT NULL) <> (item->>'sharedEligible')::boolean,
                shared.recording_id IS NOT NULL
            FROM jsonb_array_elements($1) item
            LEFT JOIN numa_reader.local_foley_recordings saved ON saved.recording_id=decode(item->>'id','hex')
            LEFT JOIN numa_reader.generated_sounds shared ON shared.recording_id=decode(item->>'id','hex')
            WHERE saved.clip IS DISTINCT FROM item OR saved.ucs_version IS DISTINCT FROM $2
            """, connection, tx))
        {
            diff.Parameters.AddWithValue(NpgsqlDbType.Jsonb, JsonSerializer.Serialize(index.Clips, Json));
            diff.Parameters.AddWithValue(index.UcsVersion);
            await using var reader = await diff.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
            {
                var clip = index.Find(reader.GetString(0))!;
                var insert = reader.GetBoolean(1);
                if (!insert && reader.GetBoolean(2) || reader.GetBoolean(3) != clip.SharedEligible)
                    throw new InvalidDataException("A local recording changed identity or sharing policy.");
                changes.Add((clip, insert));
            }
        }

        var privateAdded = 0;
        foreach (var (clip, insert) in changes)
        {
            token.ThrowIfCancellationRequested();
            await using var save = new NpgsqlCommand(insert ? """
                INSERT INTO numa_reader.local_foley_recordings
                    (recording_id, ucs_version, clip, content_hash, shared_id, private_audio)
                VALUES ($1,$2,$3,$4,$5,$6)
                """ : """
                UPDATE numa_reader.local_foley_recordings SET ucs_version=$2, clip=$3 WHERE recording_id=$1
                """, connection, tx);
            var id = Convert.FromHexString(clip.Id);
            save.Parameters.AddWithValue(id);
            save.Parameters.AddWithValue(index.UcsVersion);
            save.Parameters.AddWithValue(NpgsqlDbType.Jsonb, JsonSerializer.Serialize(clip, Json));
            if (insert)
            {
                save.Parameters.AddWithValue(Convert.FromHexString(clip.Hash));
                save.Parameters.AddWithValue(NpgsqlDbType.Bytea, clip.SharedEligible ? id : DBNull.Value);
                save.Parameters.AddWithValue(NpgsqlDbType.Bytea, clip.SharedEligible
                    ? DBNull.Value : await index.ReadAudioAsync(clip, token));
                if (!clip.SharedEligible) privateAdded++;
            }
            if (await save.ExecuteNonQueryAsync(token) != 1)
                throw new InvalidDataException("The local catalogue changed during sound import.");
        }
        return privateAdded;
    }

    // Book Studio reads only metadata during search. The reader and the
    // semantic ranker have no lookup path into the private audio column.
    public async Task<FoleyPackIndex?> LocalFoleyIndexAsync(CancellationToken token)
    {
        RequireLocalFoleyDatabase();
        await using var connection = await OpenAsync(token);
        await using var exists = new NpgsqlCommand(
            "SELECT to_regclass('numa_reader.local_foley_recordings') IS NOT NULL", connection);
        if (await exists.ExecuteScalarAsync(token) is not true) return null;
        await using var list = new NpgsqlCommand("""
            SELECT l.ucs_version, l.clip, g.keywords
            FROM numa_reader.local_foley_recordings l
            LEFT JOIN numa_reader.generated_sounds g ON g.recording_id=l.shared_id
            ORDER BY l.clip->>'pack', l.clip->>'archive', l.clip->>'member', (l.clip->>'take')::int
            LIMIT 20001
            """, connection);
        var clips = new List<FoleyPackClip>();
        var versions = new HashSet<string>();
        await using var reader = await list.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            versions.Add(reader.GetString(0));
            var clip = JsonSerializer.Deserialize<FoleyPackClip>(reader.GetString(1), Json)
                ?? throw new InvalidDataException("Missing local recording metadata.");
            clips.Add(reader.IsDBNull(2) ? clip : clip with { Keywords = reader.GetString(2) });
        }
        if (clips.Count == 0) return null;
        var result = new FoleyPackIndex(versions.Count == 1 ? versions.Single() : "mixed", [.. clips], ReadLocalAudioAsync);
        if (result.Error is not null) throw new InvalidDataException(result.Error);
        return result;
    }

    private async Task<byte[]> ReadLocalAudioAsync(FoleyPackClip clip, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = new NpgsqlCommand("""
            SELECT COALESCE(l.private_audio,g.content) FROM numa_reader.local_foley_recordings l
            LEFT JOIN numa_reader.generated_sounds g ON g.recording_id=l.shared_id
            WHERE l.recording_id=$1 AND l.content_hash=$2
            """, connection);
        command.Parameters.AddWithValue(Convert.FromHexString(clip.Id));
        command.Parameters.AddWithValue(Convert.FromHexString(clip.Hash));
        return await command.ExecuteScalarAsync(token) as byte[]
            ?? throw new InvalidDataException("Local recording unavailable.");
    }
}
