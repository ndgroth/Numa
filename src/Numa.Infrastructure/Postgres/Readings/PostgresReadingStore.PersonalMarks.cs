using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IPersonalMarkStore
{
    // Ownership follows the reading, including during guest account conversion.
    // Neither marks nor names are part of the save, its revision, or the AI input.
    private const string OwnedReading = "r.owner=$1 AND r.id=$2 AND numa_reader.can_read_upload(r.owner,r.book_id,true)";

    private async Task<NpgsqlConnection> OpenMarksAsync(CancellationToken token)
    {
        var connection = await OpenAsync(token);
        try
        {
            await EnsureAccountsAsync(connection, token);
            await EnsureFeedbackTablesAsync(connection, token);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static NpgsqlCommand MarkCommand(NpgsqlConnection connection, string sql, string owner, Guid reading)
    {
        var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(reading);
        return command;
    }

    public async Task<IReadOnlyList<PersonalMark>> PersonalMarksAsync(string owner, Guid reading, int offset,
        PersonalMarkKind? kind, string query, CancellationToken token)
    {
        await using var connection = await OpenMarksAsync(token);
        await using var command = MarkCommand(connection, $"""
            SELECT n.id, n.turn_index, n.first_word, n.end_word, n.kind, n.subject, n.body
            FROM numa_reader.personal_notes n JOIN numa_reader.readings r ON n.reading_id=r.id
            WHERE {OwnedReading} AND ($3='' OR n.kind=$3)
                AND ($4='' OR strpos(lower(n.subject),lower($4))>0 OR strpos(lower(n.body),lower($4))>0)
            ORDER BY n.changed DESC, n.id LIMIT $5 OFFSET $6
            """, owner, reading);
        command.Parameters.AddWithValue(kind?.ToString() ?? "");
        command.Parameters.AddWithValue(query);
        command.Parameters.AddWithValue(ReaderLibrary.MarksPerPage + 1);
        command.Parameters.AddWithValue(offset);
        var marks = new List<PersonalMark>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
            marks.Add(new(reader.GetGuid(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3),
                Enum.Parse<PersonalMarkKind>(reader.GetString(4)), reader.GetString(5), reader.GetString(6)));
        return marks;
    }

    public async Task<IReadOnlyList<HighlightRange>> HighlightsAsync(string owner, Guid reading, int turn, CancellationToken token)
    {
        await using var connection = await OpenMarksAsync(token);
        await using var command = MarkCommand(connection, $"""
            SELECT lower(span), upper(span) FROM (
                SELECT unnest(range_agg(int4range(n.first_word,n.end_word))) AS span
                FROM numa_reader.personal_notes n JOIN numa_reader.readings r ON n.reading_id=r.id
                WHERE {OwnedReading} AND n.turn_index=$3 AND n.kind='Highlight'
            ) AS merged
            """, owner, reading);
        command.Parameters.AddWithValue(turn);
        var ranges = new List<HighlightRange>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) ranges.Add(new(reader.GetInt32(0), reader.GetInt32(1)));
        return ranges;
    }

    public async Task SaveMarkAsync(string owner, Guid reading, int revision, PersonalMark mark, CancellationToken token)
    {
        await using var connection = await OpenMarksAsync(token);
        await using var command = MarkCommand(connection, $"""
            INSERT INTO numa_reader.personal_notes AS n(reading_id,id,turn_index,first_word,end_word,kind,subject,body)
            SELECT r.id,$3,$4,$5,$6,$7,$8,$9 FROM numa_reader.readings r
            WHERE {OwnedReading} AND r.revision=$10
            ON CONFLICT (reading_id,id) DO UPDATE SET subject=EXCLUDED.subject, body=EXCLUDED.body, changed=now()
            WHERE (n.turn_index,n.first_word,n.end_word,n.kind) =
                (EXCLUDED.turn_index,EXCLUDED.first_word,EXCLUDED.end_word,EXCLUDED.kind)
            """, owner, reading);
        command.Parameters.AddWithValue(mark.Id);
        command.Parameters.AddWithValue(mark.Turn);
        command.Parameters.AddWithValue(mark.Start);
        command.Parameters.AddWithValue(mark.End);
        command.Parameters.AddWithValue(mark.Kind.ToString());
        command.Parameters.AddWithValue(mark.Subject);
        command.Parameters.AddWithValue(mark.Body);
        command.Parameters.AddWithValue(revision);
        await RequireChangeAsync(command, token);
    }

    public async Task DeleteMarkAsync(string owner, Guid reading, Guid mark, CancellationToken token)
    {
        await using var connection = await OpenMarksAsync(token);
        await using var command = MarkCommand(connection, $"""
            DELETE FROM numa_reader.personal_notes n USING numa_reader.readings r
            WHERE {OwnedReading} AND n.reading_id=r.id AND n.id=$3
            """, owner, reading);
        command.Parameters.AddWithValue(mark);
        await RequireChangeAsync(command, token);
    }

    public async Task NamePathAsync(string owner, Guid reading, string name, CancellationToken token)
    {
        await using var connection = await OpenMarksAsync(token);
        await using var command = MarkCommand(connection, $"""
            UPDATE numa_reader.readings r SET path_name=nullif($3,'') WHERE {OwnedReading}
            """, owner, reading);
        command.Parameters.AddWithValue(name);
        await RequireChangeAsync(command, token);
    }

    private static async Task RequireChangeAsync(NpgsqlCommand command, CancellationToken token)
    {
        if (await command.ExecuteNonQueryAsync(token) != 1)
            throw new InvalidOperationException("The saved reading has changed. Reopen it and try again.");
    }
}
