using System.Diagnostics;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MemoryRetrievalBenchmark
{
    private const int RecallLimit = 8;
    private const int RankOffset = 8;

    private sealed record MemoryCase(string Id,Reading State,string Query,CharacterMemory? Expected,
        CharacterMemory[] Forbidden,string? Listener=null,int? BeforeRevision=null);

    // Keep the benchmark independent of any published route. The station crew
    // shares an exchange but has separate observations and two possible histories.
    private static IReadOnlyList<MemoryCase> Cases(PublishedBook book)
    {
        var state=book.StartReading(null);
        var station=book.Scene(state.SceneId);
        var captain=station.ViewpointId;
        var engineer=station.People.Single().Id;
        var messages=new List<CharacterMemory>();
        CharacterMemory Remember(string actor,string subject,string kind,string item)
        {
            state=PhysicalItems.Wait(book.Book,state,"wait 1 minute")!.Value.State;
            var memory=new CharacterMemory(actor,subject,kind,item,state.SceneId,state.Revision);
            messages.Add(memory);
            return memory;
        }
        var beacon=Remember(captain,captain,"observed-detail","The beacon flashed three short green pulses.");
        var hidden=Remember(engineer,engineer,"observed-detail","The auxiliary pump is damaged.");
        var heard=Remember(captain,engineer,"heard-from","We have fuel for one more approach.");
        var said=Remember(captain,engineer,"said-to","Hold position until the signal changes.");
        var open=Remember(captain,captain,"observed-detail","The cargo airlock was still open.");
        var closed=open with {Item="The cargo airlock was sealed."};
        for (int i=1;i<=16;i++) Remember(captain,captain,"observed-detail",$"Navigation check {i} was complete.");
        var first=state with {CharacterMemories=messages};
        var second=state with {CharacterMemories=messages.Select(m=>m==open ? closed : m).ToList()};
        return [
            new("signal-en",first,"What colour and pattern did the beacon show?",beacon,[hidden,closed]),
            new("signal-fr",first,"Quel était le rythme des feux de la balise ?",beacon,[hidden,closed]),
            new("first-branch",first,"Could air escape through the cargo door?",open,[hidden,closed]),
            new("second-branch",second,"Was the freight hatch secure?",closed,[hidden,open]),
            new("private-observation",first,"Did the engineer find a broken pump?",null,[hidden]),
            new("shared-reply",first,"Can we make another pass?",heard,[hidden,open,beacon],engineer),
            new("shared-request",first,"Quand ai-je dit de repartir ?",said,[hidden,open,beacon],engineer),
            new("before-request",first,"Did I tell the engineer to stay here?",null,[hidden,said,beacon],engineer,said.Revision)
        ];
    }

    private static CharacterMemory[] Eligible(Scene scene,MemoryCase test)
    {
        var eligible=CharacterRecall.Candidates(scene,test.State,test.Listener,test.BeforeRevision).ToArray();
        Check.That(!eligible.Intersect(test.Forbidden).Any(),$"{test.Id} excludes forbidden memories before indexing");
        Check.That(test.Expected==null || eligible.Contains(test.Expected),$"{test.Id} retains the expected memory");
        return eligible;
    }

    internal static void VerifyFixture()
    {
        var book=new BookCatalog(Program.Fixture("station")).Current("station-at-dawn");
        foreach (var test in Cases(book))
        {
            var scene=book.Scene(test.State.SceneId);
            var eligible=Eligible(scene,test);
            var ranked=CharacterRecall.Rank(scene,test.State,test.Query,test.Listener,true,test.BeforeRevision);
            Check.That(ranked.All(item=>eligible.Contains(item.Memory)),"Local ranking crossed a memory boundary.");
        }
    }

    internal static async Task RunAsync(BookCatalog catalog, string model)
    {
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            Timeout = TimeSpan.FromMinutes(2)
        };
        LlamaServer.Configure(http);
        var local = await LlamaStoryEmbeddings.InstalledAsync(http, model);

        var book = catalog.Current("station-at-dawn");
        var cases = Cases(book);
        var index = new Dictionary<string, float[]>(StringComparer.Ordinal);
        var results = new List<Result>();
        await LlamaStoryEmbeddings.EmbedAsync(http, local.Name, ["Warm up the local embedding model."]);
        var indexTime = TimeSpan.Zero;
        Console.WriteLine($"{book.Book.Title} {book.Book.Edition}, {local.Name} ({local.Digest}), {cases.Count} queries");
        Console.WriteLine("Case                                Eligible  Current  Dense  Hybrid   Current ms  Hybrid ms");

        foreach (var test in cases)
        {
            var scene = book.Scene(test.State.SceneId);
            var eligible = Eligible(scene,test);
            var forbidden = test.Forbidden.Select(memory => memory.Item).ToHashSet(StringComparer.Ordinal);
            var missing = eligible.Select(IncidentalActions.MemoryDescription).Distinct(StringComparer.Ordinal)
                .Where(text => !index.ContainsKey(text)).ToArray();
            var start = Stopwatch.GetTimestamp();
            foreach (var batch in missing.Chunk(16))
            {
                var vectors = await LlamaStoryEmbeddings.EmbedAsync(http, local.Name, batch);
                for (var i = 0; i < batch.Length; i++) index.Add(batch[i], vectors[i]);
            }
            indexTime += Stopwatch.GetElapsedTime(start);

            start = Stopwatch.GetTimestamp();
            var baseline = CharacterRecall.Rank(scene, test.State, test.Query, test.Listener, true, test.BeforeRevision);
            var currentTime = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var current = baseline.Select(row => row.Memory).ToArray();

            start = Stopwatch.GetTimestamp();
            var query = (await LlamaStoryEmbeddings.EmbedAsync(http, local.Name, [test.Query]))[0];
            var embeddingTime = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            start = Stopwatch.GetTimestamp();
            var dense = CharacterRecall.Candidates(scene, test.State, test.Listener, test.BeforeRevision)
                .Reverse().DistinctBy(Key)
                .Select(memory => (Memory: memory, Score: LlamaStoryEmbeddings.Similarity(query, index[IncidentalActions.MemoryDescription(memory)])))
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
        Console.WriteLine($"Disclosure failures: 0 across {cases.Count(test => test.Forbidden.Length > 0)} cases with forbidden memories.");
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
