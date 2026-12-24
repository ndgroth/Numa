using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MemoryReviewChecks
{
    private const string Quote = "At dawn her brother set the repaired timepiece on her desk.";
    private const string Passage = Quote + "\nThe hands moved again.";
    private const string Proposal = """{"candidate":2,"relation":"promise-kept","excerpt":1}""";
    private const string Approved = """{"approved":true}""";
    private static readonly MemoryCandidate[] Entries =
    [
        new(8093,"glassworks","The west furnace would be cold by morning.",null),
        new(9187,"watch repair","Her brother promised to mend her watch by morning.","She entrusted it to him.")
    ];

    private sealed class ReviewProvider(params object[] replies) : IStoryProvider
    {
        public bool Enabled { get; init; } = true;
        public List<JsonElement> Inputs { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Connection reviews must use the interactive writing route.");

        public Task<JsonElement?> AskStoryAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Check.That(task == StoryTask.Reasoning && maxTokens is > 0 and <= 500 && Inputs.Count < 2,
                "a connection needs at most two bounded reasoning calls");
            var reply = replies[Inputs.Count];
            Inputs.Add(JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web));
            if (reply is Exception error) throw error;
            return Task.FromResult<JsonElement?>(JsonSerializer.Deserialize<JsonElement>((string)reply));
        }
    }

    internal static async Task RunAsync()
    {
        var provider = new ReviewProvider(Proposal,Approved);
        var match = await new StoryWriter(provider).ReviewConnectionAsync(Passage,Entries);
        Check.That(match == new MemoryMatch(9187,"promise-kept",Quote) && provider.Inputs.Count == 2,
            "a reviewed match maps the provider's position back to the original decision");
        var first = provider.Inputs[0];
        var second = provider.Inputs[1];
        var candidates = first.GetProperty("candidates");
        var excerpts = first.GetProperty("passage");
        Check.That(first.EnumerateObject().Count() == 2 && excerpts.GetArrayLength() == 2 &&
            excerpts[0].GetProperty("text").GetString() == Quote && excerpts[1].GetProperty("text").GetString() == "The hands moved again." &&
            candidates.GetArrayLength() == 2 && candidates[0].GetProperty("number").GetInt32() == 1 &&
            candidates[1].GetProperty("number").GetInt32() == 2 &&
            candidates[1].GetProperty("decision").GetString() == Entries[1].Decision &&
            candidates.EnumerateArray().All(item => item.EnumerateObject().Count() == 4 &&
                item.TryGetProperty("cue",out _) && item.TryGetProperty("evidence",out _)) &&
            !first.GetRawText().Contains("8093") && !first.GetRawText().Contains("9187"),
            "only one-based positions and this character’s evidence reach the selector");
        Check.That(second.EnumerateObject().Count() == 4 && second.GetProperty("passage").GetString() == Passage &&
            second.GetProperty("candidate").GetRawText() == candidates[1].GetRawText() &&
            second.GetProperty("relation").GetString() == "promise-kept" && second.GetProperty("quote").GetString() == Quote &&
            !second.GetRawText().Contains("glassworks"),
            "the independent review gets the full passage and only the selected evidence");

        foreach (var reply in new object[]
        {
            "null", "[]", """{"decline":true}""", new TimeoutException(),
            Proposal.Replace("candidate\":2","candidate\":0"), Proposal.Replace("candidate\":2","candidate\":3"),
            Proposal.Replace("candidate\":2","candidate\":\"2\""), Proposal.Replace("candidate\":2","candidate\":1.5"),
            Proposal.Replace("promise-kept","grant-access"), Proposal.Replace("excerpt\":1","quote\":\"He returned her watch.\""),
            Proposal.Replace("promise-kept","alias"), Proposal.Replace("promise-kept","cause"),
            Proposal.Replace("promise-kept",@"\uDEAD"),
            Proposal.Replace("excerpt\":1","excerpt\":0"), Proposal.Replace("excerpt\":1","excerpt\":3"),
            Proposal.Replace("{","{\"candidate\":1,"), Proposal.Replace("{","{\"outcome\":\"new fact\",")
        })
        {
            var rejected = new ReviewProvider(reply);
            Check.That(await new StoryWriter(rejected).ReviewConnectionAsync(Passage,Entries) == null &&
                rejected.Inputs.Count == 1,"an unsupported proposal cannot spend a second call");
        }

        foreach (var reply in new object[]
        {
            "null", """{"approved":false}""", """{"approved":"yes"}""", """{"approved":true,"quote":"changed"}""",
            """{"approved":false,"approved":true}""", new TimeoutException()
        })
        {
            var rejected = new ReviewProvider(Proposal,reply);
            Check.That(await new StoryWriter(rejected).ReviewConnectionAsync(Passage,Entries) == null &&
                rejected.Inputs.Count == 2,"ambiguous or unavailable review leaves no connection");
        }

        const string refused = "He refused to repair it and returned the pieces.";
        const string broken = $$$"""{"candidate":2,"relation":"promise-broken","quote":"{{{refused}}}"}""";
        const string supported = """{"approved":true,"basis":"refusal"}""";
        foreach (var verdict in new[] { Approved, supported, """{"approved":true,"basis":"open"}""" })
        {
            var reviewer = new StoryWriter(new ReviewProvider(broken,verdict));
            Check.That((await reviewer.ReviewConnectionAsync(refused,Entries) != null) == (verdict == supported),
                "a broken promise requires an explicit basis beyond an unfinished task");
        }
        var drift = new ReviewProvider(broken.Replace(refused,"He refused to repair the watch."));
        Check.That(await new StoryWriter(drift).ReviewConnectionAsync(refused,Entries) == null && drift.Inputs.Count == 1,
            "an approximate quotation cannot support a comparison");
        var repeat = Proposal.Replace("promise-kept","same-detail");
        const string references = """{"approved":true,"earlier":"her watch","later":"repaired timepiece"}""";
        foreach (var verdict in new[] { Approved, references, references.Replace("her watch","a watch"),
            references.Replace("repaired timepiece","her repaired watch"),
            references.Replace("her watch",@"\uDEAD"), references.Replace("{","{\"approved\":false,") })
        {
            var reviewer = new StoryWriter(new ReviewProvider(repeat,verdict));
            Check.That((await reviewer.ReviewConnectionAsync(Passage,Entries) != null) == (verdict == references),
                "a recurring detail needs an identifying phrase from each citation");
        }
        var disabled = new StoryWriter(new ReviewProvider { Enabled=false });
        var unused = new StoryWriter(new ReviewProvider());
        Check.That(await disabled.ReviewConnectionAsync(Passage,Entries) == null &&
            await unused.ReviewConnectionAsync(Passage,[]) == null &&
            await unused.ReviewConnectionAsync(new string('x',MemoryMatch.PassageLimit+1),Entries) == null &&
            await unused.ReviewConnectionAsync(Passage,Enumerable.Repeat(Entries[0],MemoryMatch.CandidateLimit+1).ToArray()) == null &&
            await unused.ReviewConnectionAsync(Passage,[Entries[0] with { Decision=new string('x',901) }]) == null,
            "offline or oversized reviews never start provider work");

        var cancelled = new StoryWriter(new ReviewProvider(Proposal,new OperationCanceledException(new CancellationToken(true))));
        await Check.ThrowsAsync<OperationCanceledException>(() => cancelled.ReviewConnectionAsync(Passage,Entries),
            "caller cancellation during review still aborts the request");
        Console.WriteLine("Passed bounded semantic memory selection, private evidence, strict verdicts and refusal.");
    }
}
