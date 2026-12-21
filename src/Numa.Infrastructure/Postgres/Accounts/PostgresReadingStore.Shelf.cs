using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IBookshelfStore
{
    public async Task<IReadOnlyList<ShelfEntry>> ShelfEntriesAsync(string owner)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await EnsureFeedbackTablesAsync(connection);
        // The last moment is in the head in both storage formats. Never fetch
        // journal rows or transfer a whole save to build the bookshelf.
        await using var command = new NpgsqlCommand("""
            SELECT id, book_id, title, scene_title, updated, ended, opened_at,
                   head #>> '{state,edition}', head #>> '{state,sceneId}', head ->> 'editionDigest',
                   (head #>> '{state,revision}')::int, head #>> '{moments,-1,viewpointId}',
                   left(head #>> '{moments,-1,text}', 180), path_name, (head ->> 'debugSourceId') IS NOT NULL
            FROM (
                SELECT id, book_id, title, scene_title, updated, ended, opened_at, path_name,
                       CASE WHEN jsonb_typeof(save_json)='array' THEN save_json->1 ELSE save_json END AS head
                FROM numa_reader.readings
                WHERE owner = $1 AND numa_reader.can_read_upload(owner,book_id,true)
            ) AS owned
            ORDER BY greatest(updated, opened_at) DESC, id
            """, connection);
        command.Parameters.AddWithValue(owner);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<ShelfEntry>();
        while (await reader.ReadAsync())
        {
            var card = new RunCard(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetFieldValue<DateTimeOffset>(4), reader.GetBoolean(5))
            {
                Opened = reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6),
                Edition = reader.GetString(7),
                Turns = reader.GetInt32(10),
                PathName = reader.IsDBNull(13) ? null : reader.GetString(13),
                IsDebug = reader.GetBoolean(14)
            };
            rows.Add(new(card, reader.GetString(9), reader.GetString(8),
                reader.IsDBNull(11) ? null : reader.GetString(11), reader.IsDBNull(12) ? null : reader.GetString(12)));
        }
        return rows;
    }

    public async Task MarkOpenedAsync(string owner, Guid readingId)
    {
        await using var connection = await OpenAsync();
        await EnsureAccountsAsync(connection);
        await EnsureFeedbackTablesAsync(connection);
        await using var command = new NpgsqlCommand("""
            UPDATE numa_reader.readings SET opened_at = statement_timestamp()
            WHERE owner = $1 AND id = $2 AND numa_reader.can_read_upload(owner,book_id,true)
            """, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(readingId);
        await command.ExecuteNonQueryAsync();
    }
}
