using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IChapterWorkStore
{
    // Both statements consume only a successful reading-head write. The
    // recovery marker holds neither story text nor authority to call a model.
    private static string QueueChapterWork(bool external) => $"""
        INSERT INTO numa_reader.reading_chapter_work(reading_id,reading_revision,due)
        SELECT id,$3,updated + {(external ? "interval '0 seconds'" : "interval '30 seconds'")} FROM saved
        ON CONFLICT (reading_id) DO UPDATE SET
            reading_revision=EXCLUDED.reading_revision,due=EXCLUDED.due
        """;
    private const string ClearChapterWork = """
        DELETE FROM numa_reader.reading_chapter_work w USING saved WHERE w.reading_id=saved.id
        """;

    // Bound the index walk before checking access. An inaccessible or stale
    // marker cannot prevent later entries from being reached on the next poll.
    private const string ClaimChapterWorkSql = """
        WITH ready AS MATERIALIZED (
            SELECT reading_id,reading_revision,due
            FROM numa_reader.reading_chapter_work
            WHERE due<=statement_timestamp()
            ORDER BY due,reading_id LIMIT $1 FOR UPDATE SKIP LOCKED
        ), leased AS (
            UPDATE numa_reader.reading_chapter_work w
            SET due=statement_timestamp()+interval '2 minutes'
            FROM ready q
            WHERE w.reading_id=q.reading_id AND w.reading_revision=q.reading_revision
            RETURNING w.reading_id,w.reading_revision,q.due
        )
        SELECT r.owner,r.id,r.revision
        FROM leased l JOIN numa_reader.readings r
          ON r.id=l.reading_id AND r.revision=l.reading_revision
        WHERE numa_reader.can_read_upload(r.owner,r.book_id,true)
        ORDER BY l.due,l.reading_id
        """;
    private const string CompleteChapterWorkSql = """
        DELETE FROM numa_reader.reading_chapter_work
        WHERE reading_id=$1 AND reading_revision=$2
        """;

    public async Task<IReadOnlyList<PendingChapterWork>> ClaimChapterWorkAsync(int limit,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (limit<=0) return [];
        await using var connection=await OpenAsync(token);
        await EnsureAccountsAsync(connection,token);
        await using var command=new NpgsqlCommand(ClaimChapterWorkSql,connection);
        command.Parameters.AddWithValue(Math.Min(limit,64));
        await using var reader=await command.ExecuteReaderAsync(token);
        var result=new List<PendingChapterWork>();
        while (await reader.ReadAsync(token))
            result.Add(new(reader.GetString(0),reader.GetGuid(1),reader.GetInt32(2)));
        return result;
    }

    public async Task CompleteChapterWorkAsync(Guid readingId,int revision,CancellationToken token)
    {
        await using var connection=await OpenAsync(token);
        await using var command=new NpgsqlCommand(CompleteChapterWorkSql,connection);
        command.Parameters.AddWithValue(readingId);
        command.Parameters.AddWithValue(revision);
        await command.ExecuteNonQueryAsync(token);
    }
}
