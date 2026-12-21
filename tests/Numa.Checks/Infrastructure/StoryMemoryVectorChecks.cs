using Npgsql;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StoryMemoryVectorChecks
{
    internal static async Task RunAsync(string connection)
    {
        await using var first = new PostgresReadingStore(connection);
        await using var second = new PostgresReadingStore(connection);
        var indexes = await Task.WhenAll(first.MemoryVectorIndexAsync(default), second.MemoryVectorIndexAsync(default));
        if (indexes is not [{ } index, { } reopened])
            throw new InvalidOperationException("The dedicated Numa database needs an accessible pgvector extension.");
        var model = "recall-check-" + Guid.NewGuid().ToString("N");
        var revisedModel = model + "-revised";
        string[] initial = ["earlier", "callback", "private"];
        float[] query = [1, 0, 0];
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        try
        {
            Check.That((await index.MissingAsync(model, 3, initial, default)).SequenceEqual([0, 1, 2]),
                "a new model has no cached candidates");
            Check.That((await index.RankAsync(model, initial, query, 3, [(0, [0, 1, 0]), (1, [.8f, .6f, 0]), (2, query)],
                default))?.SequenceEqual([2, 1, 0]) == true, "pgvector ranks a batch by cosine similarity");
            string[] eligible = ["earlier", "callback"];
            Check.That((await reopened.MissingAsync(model, 3, eligible, default)).Length == 0 &&
                (await reopened.RankAsync(model, eligible, query, 2, [], default))?.SequenceEqual([1, 0]) == true,
                "a reopened store reuses persisted vectors and excludes a closer memory outside the branch");
            Check.That((await reopened.MissingAsync(revisedModel, 3, eligible, default)).SequenceEqual([0, 1]) &&
                (await reopened.MissingAsync(model, 4, eligible, default)).SequenceEqual([0, 1]),
                "a revised model or vector dimension gets its own entry");
            Check.That(await index.KnownDimensionsAsync(revisedModel, default) is null &&
                await index.StoreAsync(revisedModel, 3, eligible, [(1, query)], default) == 1 &&
                await reopened.KnownDimensionsAsync(revisedModel, default) == 3 &&
                await reopened.StoreAsync(revisedModel, 3, eligible, [(1, [0, 1, 0])], default) == 0 &&
                (await reopened.MissingAsync(revisedModel, 3, eligible, default)).SequenceEqual([0]) &&
                (await reopened.RankAsync(revisedModel, eligible, query, 2, [(0, [0, 1, 0])], default))
                    ?.SequenceEqual([1, 0]) == true,
                "pre-indexed descriptions persist across stores and repeat indexing leaves live vectors intact");
            await using var expire = new NpgsqlCommand("""
                UPDATE numa_reader.story_memory_vectors SET expires_at = statement_timestamp() - interval '1 minute'
                WHERE model_digest = $1 AND content_hash IN ('callback', 'private')
                """, db);
            expire.Parameters.AddWithValue(model);
            await expire.ExecuteNonQueryAsync();
            Check.That((await reopened.MissingAsync(model, 3, eligible, default)).SequenceEqual([1]) &&
                await reopened.RankAsync(model, eligible, query, 2, [], default) is null,
                "an expired vector is a miss rather than a partial result");
            Check.That((await reopened.RankAsync(model, eligible, query, 2, [(1, [0, 1, 0])], default))
                ?.SequenceEqual([0, 1]) == true, "a refreshed vector replaces the expired entry and ties use candidate order");
            await using var remaining = new NpgsqlCommand("""
                SELECT count(*) FROM numa_reader.story_memory_vectors WHERE model_digest = $1
                """, db);
            remaining.Parameters.AddWithValue(model);
            Check.That((long)(await remaining.ExecuteScalarAsync())! == 2, "index writes prune expired embeddings");
        }
        finally
        {
            await using var clean = new NpgsqlCommand("""
                DELETE FROM numa_reader.story_memory_vectors WHERE model_digest = $1 OR model_digest = $2
                """, db);
            clean.Parameters.AddWithValue(model);
            clean.Parameters.AddWithValue(revisedModel);
            await clean.ExecuteNonQueryAsync();
        }
        Console.WriteLine("Passed pgvector persistence, cosine ranking, expiry, model separation and eligibility filtering.");
    }
}
