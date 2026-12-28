using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IProfileEstimateStore
{
    private const int EstimateBatchLimit = 512;

    public async Task<IReadOnlyList<ProfileEstimateBatch>> LoadEstimatesAsync(PublishedBook book, string version,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!book.DatabaseBacked || book.UploadStatus != null) return [];
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var command = new NpgsqlCommand("""
            SELECT p.actor_id, p.target_id, p.chapter, p.points
            FROM numa_reader.profile_estimates p
            JOIN numa_reader.book_editions e USING (book_id, edition, digest)
            WHERE p.book_id=$1 AND p.edition=$2 AND p.digest=$3 AND p.analysis_version=$4
                AND NOT EXISTS (SELECT 1 FROM numa_reader.personal_uploads WHERE book_id=$1)
            ORDER BY p.actor_id, p.target_id, p.chapter LIMIT $5
            """, connection);
        EstimateKey(command, book, version);
        command.Parameters.AddWithValue(EstimateBatchLimit);
        var result = new List<ProfileEstimateBatch>();
        await using var rows = await command.ExecuteReaderAsync(token);
        ProfilePointValidator? scope = null;
        while (await rows.ReadAsync(token))
        {
            string target = rows.GetString(1);
            result.Add(ReadEstimate(scope ??= new(book.Book), rows.GetString(0), target.Length == 0 ? null : target,
                rows.GetInt32(2), rows.GetString(3)));
        }
        return result.AsReadOnly();
    }

    public async Task<ProfileEstimateBatch> StoreEstimatesAsync(PublishedBook book, string version,
        ProfileEstimateBatch batch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!book.DatabaseBacked || book.UploadStatus != null)
            throw new InvalidOperationException("Select a published catalogue edition for profile analysis.");
        var scope = new ProfilePointValidator(book.Book);
        scope.ValidateEstimates(batch);
        string payload = JsonSerializer.Serialize(batch.Points, Json);
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        // Count under the publication lock so simultaneous analyses cannot
        // overfill the per-version cache. An existing winner always survives.
        await LockProfileEditionAsync(connection, tx, book, token);
        await using var command = new NpgsqlCommand("""
            WITH added AS (
                INSERT INTO numa_reader.profile_estimates
                    (book_id, edition, digest, analysis_version, actor_id, target_id, chapter, points)
                SELECT $1, $2, $3, $4, $5, $6, $7, $8
                WHERE (SELECT count(*) FROM numa_reader.profile_estimates
                    WHERE book_id=$1 AND edition=$2 AND digest=$3 AND analysis_version=$4) < $9
                ON CONFLICT DO NOTHING RETURNING points
            )
            SELECT COALESCE((SELECT points FROM added),
                (SELECT points FROM numa_reader.profile_estimates
                    WHERE book_id=$1 AND edition=$2 AND digest=$3 AND analysis_version=$4
                        AND actor_id=$5 AND target_id=$6 AND chapter=$7))::text
            """, connection, tx);
        EstimateKey(command, book, version);
        command.Parameters.AddWithValue(batch.ActorId);
        command.Parameters.AddWithValue(batch.TargetId ?? "");
        command.Parameters.AddWithValue(batch.Chapter);
        command.Parameters.AddWithValue(NpgsqlDbType.Jsonb, payload);
        command.Parameters.AddWithValue(EstimateBatchLimit);
        if (await command.ExecuteScalarAsync(token) is not string saved)
            throw new InvalidOperationException("This edition has reached the profile analysis limit.");
        var winner = ReadEstimate(scope, batch.ActorId, batch.TargetId, batch.Chapter, saved);
        await tx.CommitAsync(token);
        return winner;
    }

    private static void EstimateKey(NpgsqlCommand command, PublishedBook book, string version)
    {
        if (string.IsNullOrWhiteSpace(version) || version.Length > 128 || version.Any(char.IsControl))
            throw new InvalidDataException("A short profile analysis version is required.");
        ProfileEditionKey(command, book);
        command.Parameters.AddWithValue(version);
    }

    private static ProfileEstimateBatch ReadEstimate(ProfilePointValidator scope, string actor, string? target,
        int chapter, string json)
    {
        var points = JsonSerializer.Deserialize<ProfilePoint[]>(json, Json)
            ?? throw new InvalidDataException("A saved analysis has no point list.");
        var batch = new ProfileEstimateBatch(actor, target, chapter, Array.AsReadOnly(points));
        scope.ValidateEstimates(batch);
        return batch;
    }
}
