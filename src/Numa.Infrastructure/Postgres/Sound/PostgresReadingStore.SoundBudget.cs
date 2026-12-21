using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : ISoundBudget
{
    private static async Task EnsureSoundBudgetAsync(NpgsqlConnection connection, NpgsqlTransaction tx)
    {
        await using var command = new NpgsqlCommand($"""
            CREATE TABLE IF NOT EXISTS numa_reader.sound_budget (
                id boolean PRIMARY KEY CHECK (id),
                credit_limit integer CHECK (credit_limit >= 0),
                month_start date NOT NULL DEFAULT {SoundBudgetLedger.Month},
                spent integer NOT NULL DEFAULT 0 CHECK (spent >= 0)
            );
            INSERT INTO numa_reader.sound_budget (id) VALUES (true) ON CONFLICT (id) DO NOTHING;
            """, connection, tx);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<SoundBudget> GetBudgetAsync(CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        return await new SoundBudgetLedger(connection).GetBudgetAsync(token);
    }

    public async Task SetBudgetAsync(int? limit, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        await new SoundBudgetLedger(connection).SetBudgetAsync(limit, token);
    }

    public async Task<bool> TrySpendAsync(int credits, CancellationToken token)
    {
        // The render holds its own transaction. Commit the reservation on a
        // separate connection before dispatch, even if saving the clip fails.
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        return await new SoundBudgetLedger(connection).TrySpendAsync(credits, token);
    }
}

internal sealed class SoundBudgetLedger(NpgsqlConnection connection, NpgsqlTransaction? tx = null) : ISoundBudget
{
    internal const string Month = "date_trunc('month', statement_timestamp() AT TIME ZONE 'UTC')::date";
    private const string Spent = $"(CASE WHEN month_start = {Month} THEN spent ELSE 0 END)";

    public async Task<SoundBudget> GetBudgetAsync(CancellationToken token)
    {
        await using var command = new NpgsqlCommand($"""
            SELECT credit_limit, {Spent} FROM numa_reader.sound_budget WHERE id
            """, connection, tx);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new InvalidOperationException("The sound budget is unavailable.");
        return new(reader.IsDBNull(0) ? null : reader.GetInt32(0), reader.GetInt32(1));
    }

    public async Task SetBudgetAsync(int? limit, CancellationToken token)
    {
        if (limit is < 0) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var command = new NpgsqlCommand(
            "UPDATE numa_reader.sound_budget SET credit_limit = $1 WHERE id", connection, tx);
        command.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)limit ?? DBNull.Value);
        if (await command.ExecuteNonQueryAsync(token) != 1)
            throw new InvalidOperationException("The sound budget is unavailable.");
    }

    public async Task<bool> TrySpendAsync(int credits, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(credits);
        // PostgreSQL rechecks the predicate after waiting for a competing
        // writer. A request from before midnight must never roll back a month.
        await using var command = new NpgsqlCommand($"""
            UPDATE numa_reader.sound_budget
            SET month_start = {Month}, spent = {Spent} + $1
            WHERE id AND month_start <= {Month}
                AND $1 <= COALESCE(credit_limit, 2147483647) - {Spent}
            """, connection, tx);
        command.Parameters.AddWithValue(credits);
        return await command.ExecuteNonQueryAsync(token) == 1;
    }
}
