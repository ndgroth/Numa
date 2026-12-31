using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IChapterPlanStore
{
    // The parent reading owns the plan, including on account conversion. Check
    // the saved edition directly without fetching any journal rows or prose.
    private const string ChapterPlanReading = $"""
        SELECT r.id,r.revision
        FROM numa_reader.readings r
        WHERE {OwnedReading}
          AND CASE WHEN jsonb_typeof(r.save_json)='object' THEN r.save_json->>'editionDigest'
                   WHEN jsonb_typeof(r.save_json)='array' AND r.save_json->>0='2'
                       THEN r.save_json->1->>'editionDigest' END = $3
        """;

    private const string LoadChapterPlanSql = $"""
        SELECT p.version,p.reading_revision,p.payload
        FROM ({ChapterPlanReading}) r
        JOIN numa_reader.reading_chapter_plans p ON p.reading_id=r.id
        WHERE p.edition_digest=$3 AND p.reading_revision<=r.revision
          AND octet_length(p.payload) BETWEEN 1 AND $4
        """;

    // Lock only the validated reading for this statement. A concurrent turn,
    // deletion or ownership transfer cannot pass between the check and the
    // plan write. A missing version means insert-only, never an upsert.
    private const string ChapterPlanTarget =
        $"WITH target AS ({ChapterPlanReading} AND r.revision=$4 FOR NO KEY UPDATE)\n";
    private const string CreateChapterPlanSql = ChapterPlanTarget + """
        INSERT INTO numa_reader.reading_chapter_plans(reading_id,edition_digest,reading_revision,version,payload)
        SELECT id,$3,revision,$5,$6 FROM target
        ON CONFLICT (reading_id) DO NOTHING
        """;
    private const string ReplaceChapterPlanSql = ChapterPlanTarget + """
        UPDATE numa_reader.reading_chapter_plans p
        SET reading_revision=t.revision,version=$5,payload=$6
        FROM target t
        WHERE p.reading_id=t.id AND p.edition_digest=$3 AND p.version=$7 AND p.reading_revision<=t.revision
        """;

    public async Task<StoredChapterPlan?> LoadChapterPlanAsync(string owner, Guid readingId, string editionDigest,
        CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand(LoadChapterPlanSql,connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(readingId);
        command.Parameters.AddWithValue(editionDigest);
        command.Parameters.AddWithValue(StoredChapterPlan.MaximumBytes);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token)
            ? new StoredChapterPlan(reader.GetGuid(0),reader.GetInt32(1),reader.GetFieldValue<byte[]>(2))
            : null;
    }

    public async Task<bool> SaveChapterPlanAsync(string owner, Guid readingId, string editionDigest,
        int expectedReadingRevision, Guid? previousVersion, StoredChapterPlan updated, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (expectedReadingRevision<0 || updated.Revision!=expectedReadingRevision ||
            updated.Version==Guid.Empty || updated.Version==previousVersion ||
            updated.Data is not { Length: >0 and <= StoredChapterPlan.MaximumBytes }) return false;

        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection,token);
        await using var command = new NpgsqlCommand(previousVersion.HasValue ? ReplaceChapterPlanSql : CreateChapterPlanSql,connection);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(readingId);
        command.Parameters.AddWithValue(editionDigest);
        command.Parameters.AddWithValue(expectedReadingRevision);
        command.Parameters.AddWithValue(updated.Version);
        command.Parameters.AddWithValue(updated.Data);
        if (previousVersion is Guid previous) command.Parameters.AddWithValue(previous);
        return await command.ExecuteNonQueryAsync(token)==1;
    }
}
