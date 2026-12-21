using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed record UploadClaim(PersonalUpload Upload, Guid Token);

public sealed class UploadClaimLostException() : InvalidOperationException("The personal upload is owned by another worker.");

public sealed partial class PostgresReadingStore
{
    private const string UploadClaimActive = "status='processing' AND worker_claim=$2 AND worker_expires>statement_timestamp()";
    private const string UploadClaimVacant = "(u.worker_expires IS NULL OR u.worker_expires<=statement_timestamp())";
    private const string UploadCallPending = """
        EXISTS (SELECT 1 FROM numa_reader.ai_credit_calls c
            WHERE c.owner=u.owner AND c.operation=u.id AND c.charged_cents IS NULL AND c.expires>statement_timestamp())
        """;
    private static readonly TimeSpan UploadClaimDuration = TimeSpan.FromMinutes(2);

    public Task<UploadClaim?> TryClaimNextUploadAsync(CancellationToken token) => ClaimUploadAsync(null, token);

    public Task<UploadClaim?> TryClaimUploadAsync(Guid id, CancellationToken token) => ClaimUploadAsync(id, token);

    private async Task<UploadClaim?> ClaimUploadAsync(Guid? id, CancellationToken token)
    {
        var key = Guid.NewGuid();
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand($"""
            WITH available AS (
                SELECT u.id FROM numa_reader.personal_uploads u
                WHERE ($1 IS NULL OR u.id=$1) AND u.status='processing'
                    AND {UploadClaimVacant} AND NOT {UploadCallPending}
                ORDER BY u.created, u.id LIMIT 1
                FOR UPDATE OF u SKIP LOCKED
            ), claimed AS (
                UPDATE numa_reader.personal_uploads u SET worker_claim=$2, worker_expires=statement_timestamp()+$3,
                    worker_progress=NULL
                FROM available a WHERE u.id=a.id RETURNING u.*
            )
            SELECT {UploadColumns} FROM claimed u JOIN numa_reader.accounts a ON a.id=u.owner
            """, connection);
        command.Parameters.AddWithValue(NpgsqlDbType.Uuid, (object?)id ?? DBNull.Value);
        command.Parameters.AddWithValue(key);
        command.Parameters.AddWithValue(UploadClaimDuration);
        await using var row = await command.ExecuteReaderAsync(token);
        return await row.ReadAsync(token) ? new(ReadUpload(row), key) : null;
    }

    public Task<bool> RenewUploadClaimAsync(UploadClaim claim, CancellationToken token, string? progress = null) =>
        UpdateUploadClaimAsync(claim, $"""
            UPDATE numa_reader.personal_uploads SET worker_expires=statement_timestamp()+$3,
                worker_progress=coalesce(left($4,120),worker_progress)
            WHERE id=$1 AND {UploadClaimActive}
            """, token, UploadClaimDuration, (object?)progress ?? DBNull.Value);

    public Task<bool> ReleaseUploadClaimAsync(UploadClaim claim, CancellationToken token) =>
        UpdateUploadClaimAsync(claim, """
            UPDATE numa_reader.personal_uploads SET worker_claim=NULL, worker_expires=NULL, worker_progress=NULL
            WHERE id=$1 AND worker_claim=$2
            """, token);

    public Task<bool> FailUploadAsync(UploadClaim claim, string reason, CancellationToken token) =>
        UpdateUploadClaimAsync(claim, $"""
            UPDATE numa_reader.personal_uploads SET status='failed', reason=left($3,1000), revision=revision+1,
                worker_claim=NULL, worker_expires=NULL, worker_progress=NULL
            WHERE id=$1 AND {UploadClaimActive}
            """, token, reason);

    private async Task<bool> UpdateUploadClaimAsync(UploadClaim claim, string sql, CancellationToken token,
        object? argument = null, object? progress = null)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue(claim.Upload.Id);
        command.Parameters.AddWithValue(claim.Token);
        if (argument is not null) command.Parameters.AddWithValue(argument);
        if (progress is not null) command.Parameters.AddWithValue(NpgsqlDbType.Text, progress);
        return await command.ExecuteNonQueryAsync(token) == 1;
    }
}
