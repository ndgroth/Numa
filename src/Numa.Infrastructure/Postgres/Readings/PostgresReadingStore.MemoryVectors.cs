using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private readonly SemaphoreSlim memoryIndexLock = new(1, 1);
    private volatile StoryMemoryVectorIndex? memoryIndex;

    internal async Task<string[]> SharedFoleyDescriptionsAsync(CancellationToken token)
    {
        if (!MirrorDevelopmentPackages) return [];
        await using var connection = await OpenAsync(token);
        // Only confirmed, shareable pack entries. Never include a draft, a
        // generated performance, private pack metadata or an audio payload.
        await using var command = new NpgsqlCommand("""
            SELECT g.keywords, g.prompt
            FROM numa_reader.foley_pack_sources s JOIN numa_reader.generated_sounds g USING (recording_id)
            WHERE s.licence = 'CC0' AND s.source_fingerprint IS NOT NULL
            ORDER BY s.recording_id LIMIT 20000
            """, connection);
        var descriptions = new HashSet<string>(StringComparer.Ordinal);
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token))
            descriptions.Add($"{rows.GetString(0)} {rows.GetString(1)}".Trim());
        return descriptions.ToArray();
    }

    internal async Task<StoryMemoryVectorIndex?> MemoryVectorIndexAsync(CancellationToken cancellationToken)
    {
        if (memoryIndex is { } ready) return ready;
        await memoryIndexLock.WaitAsync(cancellationToken);
        try
        {
            if (memoryIndex is { } initialized) return initialized;
            await using var connection = await OpenAsync(cancellationToken);
            await using var extension = new NpgsqlCommand("""
                SELECT n.nspname
                FROM pg_catalog.pg_extension e JOIN pg_catalog.pg_namespace n ON n.oid = e.extnamespace
                WHERE e.extname = 'vector'
                  AND pg_catalog.has_schema_privilege(n.oid, 'USAGE')
                  AND NOT pg_catalog.has_schema_privilege(n.oid, 'CREATE')
                """, connection);
            if (await extension.ExecuteScalarAsync(cancellationToken) is not string schema) return null;
            using var identifiers = new NpgsqlCommandBuilder();
            var qualified = identifiers.QuoteIdentifier(schema);

            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using var guard = new NpgsqlCommand("""
                SELECT pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('numa_reader.story_memory_vectors.v1', 0))
                """, connection, transaction);
            await guard.ExecuteNonQueryAsync(cancellationToken);
            await using var create = new NpgsqlCommand($"""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM pg_catalog.pg_class c
                        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                        WHERE n.nspname = 'numa_reader' AND c.relname = 'story_memory_vectors'
                          AND (c.relkind <> 'r' OR c.relpersistence <> 'p'
                            OR c.relowner <> (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user)))
                    THEN RAISE EXCEPTION 'Unexpected story memory vector table ownership or type'; END IF;
                END $$;
                CREATE TABLE IF NOT EXISTS numa_reader.story_memory_vectors (
                    model_digest text NOT NULL,
                    dimensions integer NOT NULL,
                    content_hash text NOT NULL,
                    embedding {qualified}.vector NOT NULL CHECK ({qualified}.vector_dims(embedding) = dimensions),
                    expires_at timestamptz NOT NULL DEFAULT (now() + interval '7 days'),
                    PRIMARY KEY (model_digest, dimensions, content_hash)
                );
                CREATE INDEX IF NOT EXISTS story_memory_vectors_expiry ON numa_reader.story_memory_vectors(expires_at);
                """, connection, transaction);
            await create.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return memoryIndex = new(this, qualified);
        }
        finally { memoryIndexLock.Release(); }
    }

    internal sealed class StoryMemoryVectorIndex(PostgresReadingStore store, string vectorSchema)
    {
        internal async Task<bool> HasFoleyCatalogueAsync(CancellationToken token)
        {
            if (!store.MirrorDevelopmentPackages) return false;
            await using var connection = await store.OpenAsync(token);
            await using var command = new NpgsqlCommand(
                "SELECT to_regclass('numa_reader.foley_pack_sources') IS NOT NULL", connection);
            return await command.ExecuteScalarAsync(token) is true;
        }

        internal async Task<IReadOnlyList<FoleyMatch>[]> MatchFoleyAsync(string digest, float[][] queries,
            CancellationToken token)
        {
            if (queries.Length is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(queries));
            var matches = queries.Select(_ => new List<FoleyMatch>()).ToArray();
            if (!store.MirrorDevelopmentPackages) return matches;
            // Only the bounded ordinals and parameter positions are generated.
            // Group identical descriptions before scoring so a bank of alternate
            // takes cannot crowd other relevant sounds out of the shortlist.
            var inputs = string.Join(", ", Enumerable.Range(0, queries.Length)
                .Select(i => $"({i}, ${i + 4}::{vectorSchema}.vector)"));
            await using var connection = await store.OpenAsync(token);
            await using var command = new NpgsqlCommand($"""
                WITH requests(ordinal, embedding) AS MATERIALIZED (VALUES {inputs}),
                descriptions AS (
                    SELECT upper(encode(sha256(convert_to(btrim(g.keywords || ' ' || g.prompt), 'UTF8')), 'hex')) AS content_hash,
                           (array_agg(g.recording_id ORDER BY g.recording_id))[1] AS recording_id
                    FROM numa_reader.foley_pack_sources s JOIN numa_reader.generated_sounds g USING (recording_id)
                    WHERE s.licence='CC0' AND s.source_fingerprint IS NOT NULL AND g.approved
                      AND NOT starts_with(g.model, $3)
                    GROUP BY 1
                ), eligible AS MATERIALIZED (
                    SELECT d.recording_id, v.embedding
                    FROM descriptions d JOIN numa_reader.story_memory_vectors v USING (content_hash)
                    WHERE v.model_digest=$1 AND v.dimensions=$2 AND v.expires_at > statement_timestamp()
                )
                SELECT r.ordinal, encode(hit.recording_id,'hex'), 1.0 - hit.distance
                FROM requests r CROSS JOIN LATERAL (
                    SELECT e.recording_id, e.embedding OPERATOR({vectorSchema}.<=>) r.embedding AS distance
                    FROM eligible e ORDER BY distance, e.recording_id LIMIT 32
                ) hit
                WHERE hit.distance <= 1.0
                ORDER BY r.ordinal, hit.distance, hit.recording_id
                """, connection);
            command.Parameters.AddWithValue(digest);
            command.Parameters.AddWithValue(queries[0].Length);
            command.Parameters.AddWithValue(SoundClip.CastModel);
            foreach (var query in queries)
                command.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Real, query);
            await using var rows = await command.ExecuteReaderAsync(token);
            while (await rows.ReadAsync(token))
                matches[rows.GetInt32(0)].Add(new(rows.GetString(1), Math.Clamp(rows.GetDouble(2), 0, 1)));
            return matches;
        }

        internal async Task<int?> KnownDimensionsAsync(string modelDigest, CancellationToken token)
        {
            await using var connection = await store.OpenAsync(token);
            await using var command = new NpgsqlCommand("""
                SELECT CASE WHEN min(dimensions) = max(dimensions) THEN min(dimensions) END
                FROM numa_reader.story_memory_vectors WHERE model_digest = $1
                """, connection);
            command.Parameters.AddWithValue(modelDigest);
            return await command.ExecuteScalarAsync(token) as int?;
        }

        internal async Task<int[]> MissingAsync(string modelDigest, int dimensions, string[] keys, CancellationToken token)
        {
            await using var connection = await store.OpenAsync(token);
            await using var command = new NpgsqlCommand("""
                SELECT (candidate.position - 1)::integer
                FROM pg_catalog.unnest($3::text[]) WITH ORDINALITY AS candidate(content_hash, position)
                WHERE NOT EXISTS (
                    SELECT 1 FROM numa_reader.story_memory_vectors stored
                    WHERE stored.model_digest = $1 AND stored.dimensions = $2 AND stored.content_hash = candidate.content_hash
                      AND stored.expires_at > statement_timestamp())
                ORDER BY candidate.position
                """, connection);
            command.Parameters.AddWithValue(modelDigest);
            command.Parameters.AddWithValue(dimensions);
            command.Parameters.AddWithValue(keys);
            var missing = new List<int>();
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) missing.Add(reader.GetInt32(0));
            return missing.ToArray();
        }

        internal async Task<int> StoreAsync(string modelDigest, int dimensions, string[] keys,
            IReadOnlyList<(int Index, float[] Vector)> added, CancellationToken token)
        {
            if (added.Count == 0) return 0;
            await using var connection = await store.OpenAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            var count = await UpsertAsync(connection, transaction, modelDigest, dimensions, keys, added, token);
            await transaction.CommitAsync(token);
            await PruneAsync(connection, token);
            return count;
        }

        private async Task<int> UpsertAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string modelDigest,
            int dimensions, string[] keys, IReadOnlyList<(int Index, float[] Vector)> added, CancellationToken token)
        {
            await using var batch = new NpgsqlBatch(connection, transaction);
            foreach (var (index, vector) in added.OrderBy(entry => keys[entry.Index], StringComparer.Ordinal))
            {
                var insert = new NpgsqlBatchCommand($"""
                    INSERT INTO numa_reader.story_memory_vectors(model_digest, dimensions, content_hash, embedding)
                    VALUES ($1, $2, $3, $4::{vectorSchema}.vector)
                    ON CONFLICT (model_digest, dimensions, content_hash) DO UPDATE
                    SET embedding = EXCLUDED.embedding, expires_at = EXCLUDED.expires_at
                    WHERE story_memory_vectors.expires_at <= statement_timestamp()
                    """);
                insert.Parameters.AddWithValue(modelDigest);
                insert.Parameters.AddWithValue(dimensions);
                insert.Parameters.AddWithValue(keys[index]);
                insert.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Real, vector);
                batch.BatchCommands.Add(insert);
            }
            return await batch.ExecuteNonQueryAsync(token);
        }

        internal async Task<int[]?> RankAsync(string modelDigest, string[] keys, float[] query, int limit,
            IReadOnlyList<(int Index, float[] Vector)> added, CancellationToken token)
        {
            await using var connection = await store.OpenAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            if (added.Count > 0)
                await UpsertAsync(connection, transaction, modelDigest, query.Length, keys, added, token);
            await using var command = new NpgsqlCommand($"""
                WITH eligible AS MATERIALIZED (
                    SELECT (candidate.position - 1)::integer AS ordinal, stored.embedding
                    FROM pg_catalog.unnest($3::text[]) WITH ORDINALITY AS candidate(content_hash, position)
                    JOIN numa_reader.story_memory_vectors stored ON stored.content_hash = candidate.content_hash
                    WHERE stored.model_digest = $1 AND stored.dimensions = $2 AND stored.expires_at > statement_timestamp()
                )
                SELECT ARRAY(
                    SELECT ordinal FROM eligible
                    ORDER BY embedding OPERATOR({vectorSchema}.<=>) $4::{vectorSchema}.vector, ordinal
                    LIMIT $5
                ), (SELECT count(*)::integer FROM eligible)
                """, connection, transaction);
            command.Parameters.AddWithValue(modelDigest);
            command.Parameters.AddWithValue(query.Length);
            command.Parameters.AddWithValue(keys);
            command.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Real, query);
            command.Parameters.AddWithValue(limit);
            int[]? ranked;
            await using (var reader = await command.ExecuteReaderAsync(token))
            {
                ranked = await reader.ReadAsync(token) && reader.GetInt32(1) == keys.Length
                    ? reader.GetFieldValue<int[]>(0) : null;
            }
            await transaction.CommitAsync(token);
            if (added.Count > 0) await PruneAsync(connection, token);
            return ranked;
        }

        private static async Task PruneAsync(NpgsqlConnection connection, CancellationToken token)
        {
            await using var prune = new NpgsqlCommand("""
                WITH expired AS (
                    SELECT model_digest, dimensions, content_hash FROM numa_reader.story_memory_vectors
                    WHERE expires_at <= statement_timestamp() ORDER BY expires_at LIMIT 256 FOR UPDATE SKIP LOCKED
                )
                DELETE FROM numa_reader.story_memory_vectors stored USING expired
                WHERE stored.model_digest = expired.model_digest AND stored.dimensions = expired.dimensions
                  AND stored.content_hash = expired.content_hash
                """, connection);
            await prune.ExecuteNonQueryAsync(token);
        }
    }
}
