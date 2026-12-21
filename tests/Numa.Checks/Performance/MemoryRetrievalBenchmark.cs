using System.Diagnostics;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MemoryRetrievalBenchmark
{
    private const int RecallLimit = 8;
    private const int RankOffset = 8;

    internal static async Task RunAsync(BookCatalog catalog, string model)
    {
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            BaseAddress = new Uri("http://127.0.0.1:11434"),
            Timeout = TimeSpan.FromMinutes(2)
        };
        var local = await OllamaStoryEmbeddings.InstalledAsync(http, model);

        var book = catalog.Current("gold-rush");
        var cases = await GoldRushMemoryCases.BuildAsync(catalog, book);
        var index = new Dictionary<string, float[]>(StringComparer.Ordinal);
        var results = new List<Result>();
        await OllamaStoryEmbeddings.EmbedAsync(http, local.Name, ["Warm up the local embedding model."]);
        var indexTime = TimeSpan.Zero;
        Console.WriteLine($"Gold Rush {book.Book.Edition}, {local.Name} ({local.Digest}), {cases.Count} queries");
        Console.WriteLine("Case                                Eligible  Current  Dense  Hybrid   Current ms  Hybrid ms");

        foreach (var test in cases)
        {
            var scene = book.Scene(test.State.SceneId);
            var eligible = CharacterRecall.Candidates(scene, test.State, test.Listener, test.BeforeRevision).ToArray();
            var forbidden = test.Forbidden.Select(memory => memory.Item).ToHashSet(StringComparer.Ordinal);
            Check.That(eligible.All(memory => !forbidden.Contains(memory.Item)),
                $"{test.Id}: forbidden memory excluded before indexing");
            Check.That(test.Expected is null || eligible.Contains(test.Expected),
                $"{test.Id}: the expected memory is in the eligible pool");
            var missing = eligible.Select(IncidentalActions.MemoryDescription).Distinct(StringComparer.Ordinal)
                .Where(text => !index.ContainsKey(text)).ToArray();
            var start = Stopwatch.GetTimestamp();
            foreach (var batch in missing.Chunk(16))
            {
                var vectors = await OllamaStoryEmbeddings.EmbedAsync(http, local.Name, batch);
                for (var i = 0; i < batch.Length; i++) index.Add(batch[i], vectors[i]);
            }
            indexTime += Stopwatch.GetElapsedTime(start);

            start = Stopwatch.GetTimestamp();
            var baseline = CharacterRecall.Rank(scene, test.State, test.Query, test.Listener, true, test.BeforeRevision);
            var currentTime = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var current = baseline.Select(row => row.Memory).ToArray();

            start = Stopwatch.GetTimestamp();
            var query = (await OllamaStoryEmbeddings.EmbedAsync(http, local.Name, [test.Query]))[0];
            var embeddingTime = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            start = Stopwatch.GetTimestamp();
            var dense = CharacterRecall.Candidates(scene, test.State, test.Listener, test.BeforeRevision)
                .Reverse().DistinctBy(Key)
                .Select(memory => (Memory: memory, Score: OllamaStoryEmbeddings.Similarity(query, index[IncidentalActions.MemoryDescription(memory)])))
                .OrderByDescending(row => row.Score).Take(RecallLimit).Select(row => row.Memory).ToArray();
            var hybrid = Fuse(current, dense);
            var rankingTime = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var hybridTime = currentTime + embeddingTime + rankingTime;
            Check.That(current.Concat(dense).Concat(hybrid).All(memory =>
                eligible.Contains(memory) && !forbidden.Contains(memory.Item)), $"{test.Id}: returned memory must be eligible");
            var result = new Result(test.Expected is not null, Rank(current, test.Expected), Rank(dense, test.Expected),
                Rank(hybrid, test.Expected), currentTime, embeddingTime, rankingTime, hybridTime);
            results.Add(result);
            Console.WriteLine($"{test.Id,-36} {eligible.Length,7}  {Display(result.Current),7}  {Display(result.Dense),5}  " +
                $"{Display(result.Hybrid),6}   {currentTime,10:F2}  {hybridTime,9:F2}");
        }

        var positive = results.Where(row => row.HasTarget).ToArray();
        foreach (var k in new[] { 1, 4, RecallLimit })
        {
            int Hits(Func<Result, int?> rank) => positive.Count(row => rank(row) is int r && r <= k);
            Console.WriteLine($"Hits@{k} of {positive.Length}: current {Hits(row => row.Current)}, dense {Hits(row => row.Dense)}, hybrid {Hits(row => row.Hybrid)}");
        }
        Console.WriteLine($"Disclosure failures: 0 across {cases.Count(test => test.Forbidden.Count > 0)} cases with forbidden memories.");
        PrintTiming("Current ranker", results.Select(row => row.CurrentMs));
        PrintTiming("Query embedding", results.Select(row => row.EmbeddingMs));
        PrintTiming("Exact vector ranking and fusion", results.Select(row => row.RankingMs));
        PrintTiming("Hybrid total", results.Select(row => row.HybridMs));
        Console.WriteLine($"Embedded {index.Count} unique eligible texts in {indexTime.TotalSeconds:F2} s, outside query timing.");
    }

    private static (string Subject, string Kind, string Item) Key(CharacterMemory memory) =>
        (memory.SubjectId, memory.Kind, memory.Item);

    private static CharacterMemory[] Fuse(CharacterMemory[] current, CharacterMemory[] dense) =>
        current.Select(Weighted).Concat(dense.Select(Weighted))
            .GroupBy(result => Key(result.Memory))
            .OrderByDescending(group => group.Sum(row => row.Weight))
            .Take(RecallLimit).Select(group => group.First().Memory).ToArray();

    private static (CharacterMemory Memory, double Weight) Weighted(CharacterMemory memory, int index) =>
        (memory, 1.0 / (RankOffset + index + 1));

    private static int? Rank(CharacterMemory[] results, CharacterMemory? expected)
    {
        if (expected is null) return null;
        var index = Array.FindIndex(results, memory => Key(memory) == Key(expected));
        return index < 0 ? null : index + 1;
    }

    private static string Display(int? rank) => rank?.ToString() ?? "-";

    private static void PrintTiming(string label, IEnumerable<double> values)
    {
        var ordered = values.Order().ToArray();
        double Percentile(double percentile) => ordered[(int)Math.Ceiling(percentile * ordered.Length) - 1];
        Console.WriteLine($"{label} warm median/p95: {Percentile(.50):F2}/{Percentile(.95):F2} ms.");
    }

    private sealed record Result(bool HasTarget, int? Current, int? Dense, int? Hybrid, double CurrentMs,
        double EmbeddingMs, double RankingMs, double HybridMs);
}
