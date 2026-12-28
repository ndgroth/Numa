using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    // Bind the proof to the sign-in address as well as the account row. An
    // address change must invalidate a code delivered to the previous owner.
    private static byte[] ResetHash(string login, string code) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{login}\0{code}"));

    public async Task<bool> RequestPasswordResetAsync(ReaderAccount account, string code, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var command = new NpgsqlCommand("""
            UPDATE numa_reader.accounts
            SET reset_code_hash=$4, reset_requested_at=now(), reset_attempts=0
            WHERE id=$1 AND email=$2 AND password_version=$3
              AND (reset_requested_at IS NULL OR reset_requested_at <= now() - interval '1 minute')
            """, connection);
        command.Parameters.AddWithValue(account.Id);
        command.Parameters.AddWithValue(account.Email);
        command.Parameters.AddWithValue(account.PasswordVersion);
        command.Parameters.AddWithValue(ResetHash(account.Email, code));
        return await command.ExecuteNonQueryAsync(token) == 1;
    }

    public async Task<bool> ResetPasswordAsync(ReaderAccount account, string code, string passwordHash, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        // Count guesses separately from login failures. The row stays locked
        // through consumption, even across simultaneous requests on two hosts.
        await using var attempt = new NpgsqlCommand("""
            UPDATE numa_reader.accounts SET reset_attempts=reset_attempts+1
            WHERE id=$1 AND email=$2 AND password_version=$3 AND reset_attempts < 5
              AND reset_code_hash IS NOT NULL AND reset_requested_at > now() - interval '15 minutes'
            RETURNING reset_code_hash
            """, connection, tx);
        attempt.Parameters.AddWithValue(account.Id);
        attempt.Parameters.AddWithValue(account.Email);
        attempt.Parameters.AddWithValue(account.PasswordVersion);
        var stored = await attempt.ExecuteScalarAsync(token) as byte[];
        var valid = stored is not null && CryptographicOperations.FixedTimeEquals(stored, ResetHash(account.Email, code));
        if (valid)
        {
            await using var change = new NpgsqlCommand("""
                UPDATE numa_reader.accounts SET password_hash=$2, password_version=password_version+1,
                    failed_attempts=0, locked_until=NULL, reset_code_hash=NULL, reset_requested_at=NULL, reset_attempts=0
                WHERE id=$1
                """, connection, tx);
            change.Parameters.AddWithValue(account.Id);
            change.Parameters.AddWithValue(passwordHash);
            await change.ExecuteNonQueryAsync(token);
        }
        await tx.CommitAsync(token);
        return valid;
    }
}
