using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StoryMemoryExperienceChecks
{
    private const string Owner = "reader-a";
    private const string Reflection = "Think back to how the gardener let me finish on my own";
    private const string Question = "Where did I say I had hidden the means of getting in?";
    private const string Statement = "The spare key is under the flowerpot.";
    private const string Reply = "You said you’d left it beneath the flowerpot.";
    private const string ReflectionText = "He remembered how the weight came off the catch after Graham moved his hand.";

    internal static async Task RunAsync(BookCatalog catalog, bool localEmbeddings = false, string? connection = null)
    {
        var book = catalog.Current("gold-rush");
        var knowledge = book.Book.Facts.Single(fact => fact.Id == "max-can-manage-gate").Label;
        var privateMemory = book.Book.Rules.Single(rule => rule.Action.Id == "make-light-of-gate-lesson")
            .Action.EmotionalEffect!.Memory;
        var provider = new CallbackProvider(knowledge, privateMemory);
        var services = new ServiceCollection().AddLogging();
        services.AddStoryWriter(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Numa:Ai:SemanticRecall:Enabled"] = localEmbeddings.ToString()
        }).Build(), development: false);
        services.AddSingleton<IStoryProvider>(provider);
        if (connection is not null) services.AddSingleton(_ => new PostgresReadingStore(connection));
        await using var container = services.BuildServiceProvider();
        var ranker = new RecordingRanker(knowledge, privateMemory, container.GetService<IStoryMemoryRanker>());
        var writer = new StoryWriter(provider, memoryRanker: ranker);
        var store = new MemoryStore();
        var reader = new ReaderLibrary(catalog, store, new TestIdentity(Owner, registered: true), writer, new MenuComposer(provider));
        var run = await reader.StartAsync(book.Book.Id);
        async Task Act(string request) => run = await reader.CustomAsync(run.Id, run.Revision, request);
        foreach (var request in new[] { "open-gate", "take-room", "ask Graham about the latch" }) await Act(request);
        var beforeLesson = run;
        await Act("try-latch-yourself");
        await Act("make-light-of-gate-lesson");
        await Act("back-to-back-steps");
        var beforeReflection = run;
        var checkpoint = (await store.GetAsync(Owner,run.Id)).Save;
        await Act(Reflection);
        Check.That(run.Paragraphs.Contains(ReflectionText) && provider.DraftSawCallback && provider.ReviewedCallback &&
            run.KnownFacts.SequenceEqual(beforeReflection.KnownFacts) && run.Inventory.SequenceEqual(beforeReflection.Inventory),
            "a reviewed callback reaches the reader without altering the branch's facts or inventory");
        var preview = await PreviewNavigation.AdvanceAsync(book, checkpoint, null, Reflection, () => writer.WithProgress(_ => { }));
        Check.That(preview.Moments[^1].Text == ReflectionText, "Book Studio preview uses the same recall and review path");
        var resumed = await reader.GetAsync(run.Id);
        Check.That(resumed.Paragraphs.Contains(ReflectionText) &&
            resumed.Choices is [{ Label: "Return to the story" }], "the reviewed callback survives a reload with its authored return");
        run = resumed;
        await Act("return");
        Check.That(run.SceneTitle == beforeReflection.SceneTitle, "the reader returns to the same scene after a recollection");

        run = await reader.ForkAsync(beforeLesson.Id, beforeLesson.History.Count - 1);
        await Act("leave-latch-to-graham");
        await Act("back-to-back-steps");
        var inquiriesBefore = provider.RejectedCallbacks;
        await Check.ThrowsAsync<UnmatchedAction>(() => reader.CustomAsync(run.Id, run.Revision, Reflection),
            "the independent review rejects the same invented callback on the other branch");
        Check.That(provider.RejectedCallbacks > inquiriesBefore && (await reader.GetAsync(run.Id)).Revision == run.Revision,
            "a rejected callback is never committed");

        run = await reader.ForkAsync(beforeLesson.Id, beforeLesson.History.Count - 1);
        await Act("try-latch-yourself");
        await Act("make-light-of-gate-lesson");
        await Say(Statement);
        for (var i = 1; i <= 10; i++) await Say($"The tally was {i}.");
        var prior = (await store.GetAsync(Owner,run.Id)).Save.State;
        Check.That(CharacterRecall.For(book.Scene(prior.SceneId), prior, Question, "graham-pike")
            .All(text => !text.Contains(Statement, StringComparison.Ordinal)), "the lexical fallback misses this paraphrase");
        await Say(Question);
        Check.That(run.Paragraphs.Any(text => text.Contains(Reply, StringComparison.Ordinal)) && provider.ReviewedReply,
            "a paraphrased question recovers earlier shared words and receives a reviewed reply");
        Check.That(ranker.Calls >= 3, "the reader exercised semantic ranking");
        if (connection is not null)
        {
            var shared = ranker.SharedCandidate ?? throw new InvalidOperationException("No shared memory reached ranking.");
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync();
            await using var command = new NpgsqlCommand("""
                SELECT EXISTS (SELECT 1 FROM numa_reader.story_memory_vectors
                               WHERE content_hash = $1 AND expires_at > statement_timestamp())
                """,db);
            command.Parameters.AddWithValue(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(shared))));
            Check.That((bool)(await command.ExecuteScalarAsync())!, "a shared speech memory reached the real PostgreSQL index");
        }
        Console.WriteLine("Passed Gold Rush callbacks through generation, review, reload, a fork and shared dialogue.");

        async Task Say(string words) => run = await reader.SpeakAsync(run.Id, run.Revision, "graham-pike", words);
    }

    private sealed class RecordingRanker(string knowledge, string privateMemory, IStoryMemoryRanker? inner) : IStoryMemoryRanker
    {
        internal int Calls { get; private set; }
        internal string? SharedCandidate { get; private set; }

        public async Task<IReadOnlyList<int>> RankAsync(string request, IReadOnlyList<string> candidates, int limit,
            CancellationToken cancellationToken)
        {
            Calls++;
            Check.That(candidates.All(text => !text.Contains(privateMemory, StringComparison.Ordinal)),
                "another character's private reaction never reaches the ranker");
            if (request == Question)
            {
                Check.That(candidates.All(text => !text.Contains(knowledge, StringComparison.Ordinal) &&
                    !text.Contains(Question, StringComparison.Ordinal)), "dialogue excludes private facts and the current utterance");
                SharedCandidate = candidates.Single(text => text.Contains(Statement, StringComparison.Ordinal));
            }
            if (inner is not null)
            {
                var ranks = await inner.RankAsync(request, candidates, limit, cancellationToken);
                Check.That(ranks.Count > 0, "the local model returned a ranking");
                return ranks;
            }
            var target = request == Question ? Statement : knowledge;
            return Enumerable.Range(0, candidates.Count).Where(i => candidates[i].Contains(target, StringComparison.Ordinal)).Take(limit).ToArray();
        }
    }

    private sealed class CallbackProvider(string knowledge, string privateMemory) : IStoryProvider
    {
        public bool Enabled => true;
        internal bool DraftSawCallback { get; private set; }
        internal bool ReviewedCallback { get; private set; }
        internal bool ReviewedReply { get; private set; }
        internal int RejectedCallbacks { get; private set; }

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            var data = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
            Check.That(!data.GetRawText().Contains(privateMemory, StringComparison.Ordinal),
                "another character's private reaction never reaches prose or review");
            if (instruction.Contains("Assess the feasibility", StringComparison.Ordinal))
            {
                var evidence = data.GetProperty("evidence")[0].GetString()!;
                return Answer(new { local = true, evidence = evidence[..Math.Min(evidence.Length,60)].Trim() });
            }
            if (instruction.Contains("optional side scene", StringComparison.Ordinal) &&
                data.TryGetProperty("request",out var request) && request.GetString() == Reflection)
            {
                var match = data.GetProperty("memories").EnumerateArray().FirstOrDefault(candidate =>
                    candidate.GetProperty("text").GetString()!.Contains(knowledge, StringComparison.Ordinal));
                DraftSawCallback |= match.ValueKind == JsonValueKind.Object;
                var memory = match.ValueKind == JsonValueKind.Object ? match.GetProperty("id").GetInt32() : 1;
                return Answer(new { accepted = true, title = "The first try", passage = ReflectionText, memory });
            }
            if (instruction.Contains("Check continuity of a proposed side scene", StringComparison.Ordinal))
            {
                var supported = data.GetProperty("context").GetProperty("memory").GetString()!.Contains(knowledge, StringComparison.Ordinal);
                ReviewedCallback |= supported;
                if (!supported) RejectedCallbacks++;
                return Answer(new { opening = supported });
            }
            if (instruction.Contains("Compose the addressee", StringComparison.Ordinal))
                return data.GetProperty("words").GetString() == Question && Has(data, "sharedMemories", Statement)
                    ? Answer(new { reply = Reply }) : Answer(new { silent = true });
            if (instruction.Contains("Review one proposed spoken reply", StringComparison.Ordinal))
            {
                ReviewedReply = data.GetProperty("proposedReply").GetString() == Reply && Has(data, "sharedMemories", Statement);
                return Answer(new { approved = ReviewedReply });
            }
            return Answer(new { });
        }

        private static bool Has(JsonElement data, string field, string text) => data.GetProperty(field).EnumerateArray()
            .Any(entry => entry.GetString()!.Contains(text, StringComparison.Ordinal));

        private static Task<JsonElement?> Answer(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web));
    }
}
