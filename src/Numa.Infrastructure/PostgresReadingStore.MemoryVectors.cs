using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private readonly SemaphoreSlim memoryIndexLock = new(1, 1);
    private volatile StoryMemoryVectorIndex? memoryIndex;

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

        internal async Task<int[]?> RankAsync(string modelDigest, string[] keys, float[] query, int limit,
            IReadOnlyList<(int Index, float[] Vector)> added, CancellationToken token)
        {
            await using var connection = await store.OpenAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            if (added.Count > 0)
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
                    insert.Parameters.AddWithValue(query.Length);
                    insert.Parameters.AddWithValue(keys[index]);
                    insert.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Real, vector);
                    batch.BatchCommands.Add(insert);
                }
                await batch.ExecuteNonQueryAsync(token);
            }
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
