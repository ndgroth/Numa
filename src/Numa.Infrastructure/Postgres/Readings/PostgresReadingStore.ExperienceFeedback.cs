using Npgsql;
using NpgsqlTypes;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    public async Task SaveExperienceFeedbackAsync(ExperienceFeedback feedback, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureFeedbackTablesAsync(connection, token);
        await using var command = FeedbackCommand(connection,feedback);
        await command.ExecuteNonQueryAsync(token);
    }

    internal static NpgsqlCommand FeedbackCommand(NpgsqlConnection connection,ExperienceFeedback feedback)
    {
        if (feedback.ImportTopic != null && !ImportFeedback.Valid(feedback.ImportTopic))
            throw new InvalidDataException("Unknown import feedback topic.");
        var command = new NpgsqlCommand("""
            WITH added AS (
                INSERT INTO numa_reader.experience_feedback(id,category,rating,message,reply_email,email_due)
                VALUES ($1,$2,$3,$4,$5,CASE WHEN $6 THEN now() END) ON CONFLICT(id) DO NOTHING RETURNING 1
            )
            INSERT INTO numa_reader.import_priorities AS totals(topic,votes)
            SELECT $7,1 FROM added WHERE $7 IS NOT NULL
            ON CONFLICT(topic) DO UPDATE SET votes=totals.votes+1
            """, connection);
        command.Parameters.AddWithValue(feedback.Id);
        command.Parameters.AddWithValue(feedback.Category.ToString().ToLowerInvariant());
        command.Parameters.AddWithValue(NpgsqlDbType.Smallint, feedback.Rating is int rating ? (short)rating : DBNull.Value);
        command.Parameters.AddWithValue(feedback.Message);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)feedback.ReplyEmail ?? DBNull.Value);
        command.Parameters.AddWithValue(feedback.RequiresEmail);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)feedback.ImportTopic ?? DBNull.Value);
        return command;
    }

    public async Task<string?> ImportPriorityAsync(CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureFeedbackTablesAsync(connection, token);
        await using var command = new NpgsqlCommand("""
            SELECT topic FROM numa_reader.import_priorities WHERE votes >= 5
            ORDER BY votes DESC,topic LIMIT 1
            """,connection);
        var topic = await command.ExecuteScalarAsync(token) as string;
        return ImportFeedback.Valid(topic) ? topic : null;
    }

    public async Task<FeedbackDelivery?> ClaimFeedbackDeliveryAsync(CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureFeedbackTablesAsync(connection, token);
        await using var command = new NpgsqlCommand("""
            UPDATE numa_reader.experience_feedback
            SET email_due=now() + interval '2 minutes', email_attempts=email_attempts+1
            WHERE id=(SELECT id FROM numa_reader.experience_feedback WHERE email_due<=now()
                      ORDER BY email_due,id LIMIT 1 FOR UPDATE SKIP LOCKED)
            RETURNING id,category,rating,message,reply_email,email_attempts
            """, connection);
        await using var row = await command.ExecuteReaderAsync(token);
        if (!await row.ReadAsync(token)) return null;
        var feedback = new ExperienceFeedback(row.GetGuid(0), Enum.Parse<FeedbackCategory>(row.GetString(1), ignoreCase: true),
            row.IsDBNull(2) ? null : row.GetInt16(2), row.GetString(3), row.IsDBNull(4) ? null : row.GetString(4));
        return new(feedback, row.GetInt32(5));
    }

    public async Task FinishFeedbackDeliveryAsync(FeedbackDelivery delivery, bool sent, CancellationToken token)
    {
        var retry = TimeSpan.FromMinutes(Math.Min(60, 1 << Math.Min(delivery.Attempt - 1, 6)));
        await using var connection = await OpenAsync(token);
        await using var command = new NpgsqlCommand("""
            UPDATE numa_reader.experience_feedback
            SET email_sent=CASE WHEN $3 THEN now() END, email_due=CASE WHEN NOT $3 THEN now() + $4 END
            WHERE id=$1 AND email_attempts=$2 AND email_sent IS NULL
            """, connection);
        command.Parameters.AddWithValue(delivery.Feedback.Id);
        command.Parameters.AddWithValue(delivery.Attempt);
        command.Parameters.AddWithValue(sent);
        command.Parameters.AddWithValue(retry);
        await command.ExecuteNonQueryAsync(token);
    }
}
