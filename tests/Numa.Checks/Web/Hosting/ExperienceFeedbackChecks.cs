using Numa.Web.Services;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Numa.Checks;

internal static class ExperienceFeedbackChecks
{
    internal static async Task PostgresAsync()
    {
        var connectionString=NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(),Environment.CurrentDirectory);
        await using var store = new PostgresReadingStore(connectionString);
        _ = await store.ImportPriorityAsync(default);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        async Task<long> Total()
        {
            await using var query = new NpgsqlCommand(
                "SELECT coalesce(sum(votes),0)::bigint FROM numa_reader.import_priorities",connection,tx);
            return (long)(await query.ExecuteScalarAsync())!;
        }
        var before = await Total();
        var original = new ExperienceFeedback(Guid.NewGuid(),FeedbackCategory.Feedback,4,"",null);
        foreach (var feedback in new[] { original,original with { ImportTopic="choices" } })
        {
            await using var insert = PostgresReadingStore.FeedbackCommand(connection,feedback);
            await insert.ExecuteNonQueryAsync();
        }
        Check.That(await Total()==before,"no contribution by default or on resubmitting an old receipt");
        var chosen = original with { Id=Guid.NewGuid(), ImportTopic="world" };
        for (int attempt=0;attempt<2;attempt++)
        {
            await using var insert = PostgresReadingStore.FeedbackCommand(connection,chosen);
            await insert.ExecuteNonQueryAsync();
        }
        Check.That(await Total()==before+1,"a chosen import topic contributes once");
        await tx.RollbackAsync();
        Console.WriteLine("Passed Numa PostgreSQL opt-in aggregation, duplicate handling and rollback.");
    }

    internal static void Run()
    {
        var id = Guid.NewGuid().ToString("N");
        Check.That(ExperienceFeedback.Parse(id,"feedback","4","","")?.ImportTopic == null &&
            ExperienceFeedback.Parse(id,"feedback","4","","","choices")?.ImportTopic == "choices" &&
            ExperienceFeedback.Parse(id,"feedback","4","","","text from a reading") == null,
            "future import priorities require an explicit supported category");
        Check.That(ExperienceFeedback.Parse(id, "feedback", "5", "", "") is { Rating: 5, RequiresEmail: false } &&
            ExperienceFeedback.Parse(id, "feedback", "", "Helpful reader controls", "") is { RequiresEmail: false },
            "a rating or general comment is saved without an email delivery");
        Check.That(ExperienceFeedback.Parse(id, "question", "", "Can I continue on another browser?", "reader@example.com") is
            { Category: FeedbackCategory.Question, RequiresEmail: true, ReplyEmail: "reader@example.com" } &&
            ExperienceFeedback.Parse(id, "complaint", "2", "The reader stopped making progress", "") is
            { Category: FeedbackCategory.Complaint, RequiresEmail: true, ReplyEmail: null },
            "questions and complaints are forwarded with an optional reply address");
        Check.That(ExperienceFeedback.Parse(id, "complaint", "3", "  ", "") is null &&
            ExperienceFeedback.Parse(id, "feedback", "6", "Message", "") is null &&
            ExperienceFeedback.Parse(id, "question", "", "Question", "<reader@example.com>") is null &&
            ExperienceFeedback.Parse(id, "question", "", "Question", "reader@example.com\r\nBcc: other@example.com") is null,
            "invalid support requests, ratings and mail addresses are rejected before storage");
        Console.WriteLine("Passed Numa experience feedback validation and email routing rules.");
    }
}
