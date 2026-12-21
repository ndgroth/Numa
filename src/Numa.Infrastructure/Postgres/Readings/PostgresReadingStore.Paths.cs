using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IReadingPathStore
{
    public async Task<IReadOnlyList<ReadingPathHead>> PathHeadsAsync(
        string owner, Guid reading, int limit, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await EnsureFeedbackTablesAsync(connection, token);
        // Both inline saves and the versioned journal keep the links in their
        // head. No journal entries or source passages are needed for the tree.
        await using var command = new NpgsqlCommand("""
            WITH saves AS (
                SELECT id, scene_title, updated, path_name,
                       CASE WHEN jsonb_typeof(save_json)='object' THEN save_json
                            WHEN save_json->>0='2' THEN save_json->1 END AS head
                FROM numa_reader.readings
                WHERE owner=$1 AND book_id = (
                    SELECT book_id FROM numa_reader.readings
                    WHERE owner=$1 AND id=$2 AND numa_reader.can_read_upload(owner,book_id,true)
                )
            ), heads AS (
                SELECT id, scene_title, updated, path_name, head->>'editionDigest' AS digest,
                       (head->>'parentId')::uuid AS parent_id, (head->>'parentTurn')::int AS parent_turn,
                       (head#>>'{state,revision}')::int AS turns, head#>>'{moments,-1,title}' AS action
                FROM saves
            )
            SELECT h.id, h.parent_id, h.parent_turn, h.turns, h.scene_title, h.action, h.path_name
            FROM heads h JOIN heads active ON active.id=$2
                AND h.digest=active.digest
            ORDER BY (h.id=$2) DESC, (h.id=active.parent_id) DESC NULLS LAST,
                     (h.parent_id=$2) DESC NULLS LAST, h.updated DESC, h.id
            LIMIT $3
            """, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(reading);
        command.Parameters.AddWithValue(Math.Clamp(limit, 1, ReadingPaths.Limit + 1));
        var results = new List<ReadingPathHead>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
            results.Add(new(reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.IsDBNull(2) ? null : reader.GetInt32(2), reader.GetInt32(3),
                reader.GetString(4), reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6)));
        return results;
    }
}
