using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IReadingStorageMetrics
{
    // This optional inspection must never initialize the database. A fresh
    // installation may have no personal notes table until its first mark.
    private const string StorageLayout = """
        SELECT c.oid IS NOT NULL, s.oid IS NOT NULL, f.oid IS NOT NULL
        FROM pg_catalog.pg_proc p
        LEFT JOIN pg_catalog.pg_class c ON c.oid=pg_catalog.to_regclass('numa_reader.personal_notes')
        LEFT JOIN pg_catalog.pg_class s ON s.oid=pg_catalog.to_regclass('numa_reader.reading_private_state')
        LEFT JOIN pg_catalog.pg_class f ON f.oid=pg_catalog.to_regclass('numa_reader.reading_enjoyment')
        WHERE p.oid=pg_catalog.to_regprocedure('numa_reader.can_read_upload(text,text,boolean)')
          AND p.proowner=(SELECT oid FROM pg_catalog.pg_roles WHERE rolname=current_user)
          AND p.provolatile='s' AND NOT p.prosecdef
          AND (c.oid IS NULL OR c.relowner=p.proowner AND c.relkind='r' AND c.relpersistence='p')
          AND (s.oid IS NULL OR s.relowner=p.proowner AND s.relkind='r' AND s.relpersistence='p')
          AND (f.oid IS NULL OR f.relowner=p.proowner AND f.relkind='r' AND f.relpersistence='p')
        """;

    private const string NoteSizes = """
        (SELECT COALESCE(sum(pg_column_size(n.kind)+pg_column_size(n.subject)+pg_column_size(n.body)),0)
         FROM numa_reader.personal_notes n WHERE n.reading_id=h.id)
        """;

    private const string PrivateSizes = """
        (SELECT COALESCE(sum(pg_column_size(s.payload)),0)
         FROM numa_reader.reading_private_state s WHERE s.reading_id=h.id)
        """;
    private const string FeedbackSizes = """
        (SELECT COALESCE(sum(pg_column_size(f.turn_index)+pg_column_size(f.chapter)+pg_column_size(f.scope)
             +pg_column_size(f.rating)+pg_column_size(f.wants_more)),0)
         FROM numa_reader.reading_enjoyment f WHERE f.reading_id=h.id)
        """;

    // The authorized head precedes every dependent lookup. Aggregate columns
    // separately to avoid multiplying journal rows by the number of notes.
    // An older private recipe can remain on disk while its replacement is due.
    private static string StorageQuery(bool notes,bool privateState,bool feedback) => $"""
        WITH head AS MATERIALIZED ({ChapterPlanReading} AND r.revision=$4)
        SELECT pg_column_size(r.save_json)::bigint, j.bytes, j.entries,
               COALESCE(pg_column_size(p.payload),0)::bigint,
               EXISTS (SELECT 1 FROM numa_reader.reading_chapter_work w
                       WHERE w.reading_id=h.id AND w.reading_revision=h.revision),
               {(notes ? NoteSizes : "0::bigint")},
               {(privateState ? PrivateSizes : "0::bigint")},
               {(feedback ? FeedbackSizes : "0::bigint")}
        FROM head h
        JOIN numa_reader.readings r ON r.id=h.id
        LEFT JOIN numa_reader.reading_chapter_plans p
            ON p.reading_id=h.id AND p.edition_digest=$3 AND p.reading_revision<=h.revision
        CROSS JOIN LATERAL (
            SELECT COALESCE(sum(pg_column_size(entry)),0) AS bytes, count(*)::integer AS entries
            FROM numa_reader.reading_journal WHERE reading_id=h.id
        ) j
        """;

    internal static bool ValidStorageRequest(string owner,Guid readingId,string digest,int revision) =>
        readingId != Guid.Empty && revision >= 0 && !string.IsNullOrWhiteSpace(owner) &&
        !string.IsNullOrWhiteSpace(digest);

    public async Task<ReadingStorage?> MeasureAsync(string owner,Guid readingId,string digest,int revision,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!ValidStorageRequest(owner,readingId,digest,revision)) return null;

        await using var connection = await source.OpenConnectionAsync(token);
        await CheckIdentityAsync(connection,token);
        if (!await CheckAccessAndLayoutAsync(connection,token)) return null;
        bool notes,privateState,feedback;
        await using (var layout = new NpgsqlCommand(StorageLayout,connection))
        await using (var tables = await layout.ExecuteReaderAsync(token))
        {
            if (!await tables.ReadAsync(token)) return null;
            notes=tables.GetBoolean(0);
            privateState=tables.GetBoolean(1);
            feedback=tables.GetBoolean(2);
        }
        await using var command = MarkCommand(connection,StorageQuery(notes,privateState,feedback),owner,readingId);
        command.Parameters.AddWithValue(digest);
        command.Parameters.AddWithValue(revision);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token)
            ? new ReadingStorage(reader.GetInt64(0),reader.GetInt64(1),reader.GetInt32(2),
                reader.GetInt64(3),reader.GetBoolean(4),reader.GetInt64(5))
                { PrivateBytes=reader.GetInt64(6),FeedbackBytes=reader.GetInt64(7) }
            : null;
    }
}
