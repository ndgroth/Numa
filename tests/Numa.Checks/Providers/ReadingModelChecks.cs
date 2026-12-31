using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingModelChecks
{
    private sealed class Credits : IAiCreditStore, IAsyncDisposable
    {
        internal List<AiCreditAccess.Authorization> Requests { get; } = [];
        internal int Settled { get; private set; }
        public Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner, Guid operation) =>
            Task.FromResult<IAsyncDisposable?>(this);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<Guid?> ReserveAiCreditsAsync(string owner, Guid operation, int maximumCents,
            int reservationCents, CancellationToken token) => throw new InvalidOperationException("Missing reading limits.");
        public Task<Guid?> ReserveAiCreditsAsync(AiCreditAccess.Authorization authorization, int reservationCents,
            CancellationToken token)
        {
            Check.That(reservationCents > 0 && reservationCents <= authorization.MaximumCents, "Invalid hold.");
            Requests.Add(authorization);
            return Task.FromResult<Guid?>(Guid.NewGuid());
        }
        public Task SettleAiCreditsAsync(Guid reservation, int cents, string? generationId, decimal? providerCostUsd)
        {
            Check.That(cents > 0 && providerCostUsd == 0.001m, "Missing model cost.");
            Settled++;
            return Task.CompletedTask;
        }
    }

    internal static async Task RunAsync()
    {
        const string owner = "model-selection";
        const string localModel = "fixture";
        const string selected = "fixture/analysis";
        var catalog = ProviderAccountingChecks.CreateCatalog();
        var book = catalog.Latest.Single().Book;
        var store = new MemoryStore();
        var account = await store.BookOwnerAsync(owner, book.Id);
        var meter = new Credits();
        var access = new AiCreditAccess(meter);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Numa:Ai:Enabled"] = "true", ["Numa:Ai:ApiKey"] = "fixture",
            ["Numa:Ai:Endpoint"] = "https://numa.invalid/v1",
            ["Numa:Ai:ReadingModels:0:Model"] = "fixture/alternate",
            ["Numa:Ai:ReadingModels:1:Model"] = "openrouter/auto",
            ["Numa:Ai:ReadingModels:2:Model"] = "fixture/draft",
            ["Numa:Ai:LocalModels:Enabled"] = "true", ["Numa:Ai:LocalModels:Reader"] = localModel
        }).Build();
        var models = new Dictionary<StoryTask, ModelTaskSettings>
        {
            [StoryTask.Prose] = new("fixture/draft", "low", null),
            [StoryTask.Reasoning] = new(selected, "high", null),
            [StoryTask.ActionSelection] = new("fixture/draft", "low", null),
            [StoryTask.Image] = new("fixture/canvas", null, "high")
        };
        using var remote = new ProviderStub { Usage = new { cost = 0.001m } };
        using var http = new HttpClient(remote);
        var hosted = new OpenRouterClient(http, config, new TestTaskSettings(models),
            NullLogger<OpenRouterClient>.Instance, creditAccess: access, creditStore: meter);
        using var server = new LocalModelRoutingChecks.Server([localModel]);
        IStoryProvider routes = new LlamaWritingProvider(new(server, config), hosted, false, access);
        var library = new ReaderLibrary(catalog, store, account, new(routes), new(hosted, access), access);
        var offered = await library.ReadingModelsAsync();
        Check.That(offered.Select(o => o.Id).SequenceEqual(["local", "fixture/draft", selected, "fixture/alternate"]) &&
            offered.Single(o => o.Local).Label == localModel && remote.Calls == 0 && server.Calls.Count == 0,
            "Model discovery offered duplicates, a non-text route or triggered inference.");
        var opening = await library.StartAsync(book.Id);
        var settings = new GenerationSettings(GenerationMode.FullyDynamic, 36, 80) { Model = selected };
        var local = settings with { Model = "local", PrepareChoices = true };
        Task<ReadingView> Set(GenerationSettings value) => library.SetGenerationAsync(opening.Id, opening.Revision, value);
        foreach (var invalid in new[] { settings with { Model = "fixture/canvas" }, settings with { Model = "unknown/model" },
            settings with { Model=null, ReconcilePassages=true }, settings with { Model=null, ReviewProfiles=true },
            settings with { Mode=GenerationMode.Hybrid, ReviewProfiles=true },
            settings with { Mode=GenerationMode.Authored, ReconcilePassages=true },
            settings with { PrepareChoices = true }, local with { Mode = GenerationMode.Hybrid }, local with { Explicit = true } })
            await Check.ThrowsAsync<InvalidOperationException>(() => Set(invalid), "Invalid model or preparation consent.");
        server.Remote = true;
        await Check.ThrowsAsync<InvalidOperationException>(() => Set(local), "An unverified local alias was allowed.");
        server.Remote = false;
        var enabled = await Set(settings);
        Check.That(!library.IsLocalWriting(settings) && library.IsLocalWriting(local) &&
            library.IsLocalWriting(GenerationSettings.Authored) && (await library.GetAsync(opening.Id)).Generation == settings,
            "The selected model was lost on reload.");
        var sent = new List<string?>();
        remote.Reply = (instruction, input) =>
        {
            sent.Add(remote.LastModel);
            return input.TryGetProperty("candidatePassage", out _)
                ? WritingQualityChecks.Approval.GetRawText() : """{"passage":"The hatch shut with a soft click."}""";
        };
        Task<ReadingView> Choose(ReadingView view) =>
            library.ChooseAsync(view.Id, view.Revision, view.Choices.Single().Id, view.SubmissionId);
        var result = await Choose(enabled);
        await Choose(enabled);
        Check.That(result.Paragraphs.First() == "The hatch shut with a soft click." &&
            sent.SequenceEqual([selected, selected]) && remote.LastEffort == "high" && server.Calls.Count == 0 &&
            meter.Requests.Count == 2 && meter.Settled == 2 && access.Current == null &&
            meter.Requests.All(a => a.Model == selected && a.ReadingId == opening.Id &&
                a.Operation == enabled.SubmissionId && a.MaximumCents == 36 && a.ReadingLimitCents == 80),
            "Prose and review did not use the same selected model under one replay-safe authorization.");
        var second = await library.StartAsync(book.Id);
        var onDevice = await library.SetGenerationAsync(second.Id, second.Revision, local);
        server.Remote = true;
        var fallback = await Choose(onDevice);
        Check.That(fallback.Generation == local && fallback.Paragraphs.First() == "The hatch clicked shut." &&
            meter.Requests.Count == 2 && remote.Calls == 2, "An unavailable local model sent a paid request.");
        models[StoryTask.Reasoning] = new("fixture/replacement", "medium", null);
        using (access.AuthorizeReading(owner, Guid.NewGuid(), 36, opening.Id, 80, selected))
            Check.That(await routes.AskStoryAsync(StoryTask.Prose, "Test", new { }, 10) == null &&
                meter.Requests.Count == 2 && remote.Calls == 2, "A removed model was dispatched or silently replaced.");
        using (access.AuthorizeReading(owner, Guid.NewGuid(), 36, opening.Id, 80, "local"))
            Check.That(!hosted.Enabled && routes.UsesLocalWriting &&
                await hosted.AskStoryAsync(StoryTask.Reasoning, "Test", new { }, 10) == null &&
                meter.Requests.Count == 2, "Local-only authorization exposed the hosted provider.");
        using (access.AuthorizeReading(owner, Guid.NewGuid(), 36, opening.Id, 80, "fixture/draft"))
            Check.That(await hosted.AskAsync(StoryTask.Reasoning, "Study", new { }, 100) != null &&
                remote.LastModel == "fixture/draft" && remote.LastEffort == "low" && meter.Settled == 3,
                "A passage study ignored the selected model on a hosted-only reader.");
        await DeferredReviewAsync(routes, hosted, access, meter, remote);
    }

    private static async Task DeferredReviewAsync(IStoryProvider routes, IStoryProvider hosted, AiCreditAccess access,
        Credits meter, ProviderStub remote)
    {
        const string owner = "deferred-review";
        const string model = "fixture/draft";
        var catalog = UnmarkedMemoryChecks.Catalog();
        var book = catalog.Latest.Single();
        var store = new MemoryStore();
        var account = await store.BookOwnerAsync(owner, book.Book.Id);
        var library = new ReaderLibrary(catalog, store, account, new(routes), new(hosted, access), access);
        var settings = new GenerationSettings(GenerationMode.FullyDynamic, 32, 90) { Model = model, ReviewMemories = true };
        var baseline = remote.Calls;
        var reservations = meter.Requests.Count;
        var settled = meter.Settled;
        remote.Reply = (instruction, input) =>
        {
            var passage = input.GetProperty("passage").GetString();
            Check.That(remote.LastModel == model && passage == book.Scene("east").Passage &&
                !input.GetRawText().Contains(book.Scene("home").Passage),
                "The memory review changed models or disclosed an unchosen route.");
            return input.TryGetProperty("candidates", out var candidates)
                ? System.Text.Json.JsonSerializer.Serialize(new { relation = "promise-kept",
                    candidate = candidates[0].GetProperty("number").GetInt32(), quote = passage })
                : """{"approved":true}""";
        };
        async Task<ReadingView> Ready()
        {
            var start = await library.StartAsync(book.Book.Id);
            return await library.SetGenerationAsync(start.Id, start.Revision, settings);
        }
        Task<ReadingView> Sail(ReadingView view) =>
            library.WithSnapshot(view).ChooseAsync(view.Id, view.Revision, "sail", view.SubmissionId);
        var ready = await Ready();
        await library.PrepareChoicesAsync(ready, null, null, visible: 15, limit: 4);
        await library.ReviewArrivalAsync(ready, default);
        var first = await Sail(ready);
        var replay = await Sail(ready);
        var loaded = await library.GetAsync(first.Id);
        await library.ReviewArrivalAsync(replay, default);
        await library.ReviewArrivalAsync(loaded, default);
        Check.That(first.Arrival != null && first.Connections.Count == 0 && replay.Arrival == null &&
            loaded.Arrival == null && remote.Calls == baseline && meter.Requests.Count == reservations,
            "A speculative choice, foreground turn, replay or reload started a paid memory review.");
        var result = await library.ReviewArrivalAsync(first, default);
        await library.ReviewArrivalAsync(first, default);
        await library.ReviewArrivalAsync(result, default);
        Check.That(result.Connections is [{ Relation: "promise-kept", EarlierChapter: 1 }] &&
            result.Paragraphs.SequenceEqual(first.Paragraphs) && result.Revision == first.Revision + 1 &&
            result.Choices.SequenceEqual(first.Choices) && result.History.Count == first.History.Count &&
            (await library.GetAsync(first.Id)).Connections is [{ Relation:"promise-kept", EarlierChapter:1 }] &&
            remote.Calls == baseline + 2 && meter.Requests.Count == reservations + 2 && meter.Settled == settled + 2 &&
            meter.Requests.Skip(reservations).All(a => a.Model == model && a.Owner == owner && a.ReadingId == first.Id &&
                a.Operation == ready.SubmissionId && a.MaximumCents == 32 && a.ReadingLimitCents == 90) &&
            access.Current == null, "A deferred comparison must reuse the committed turn's limits exactly once.");
        var stale = await Sail(await Ready());
        await library.SetGenerationAsync(stale.Id, stale.Revision, GenerationSettings.Authored);
        await library.ReviewArrivalAsync(stale, default);
        Check.That(stale.Arrival != null && remote.Calls == baseline + 2 && meter.Requests.Count == reservations + 2,
            "A delayed comparison charged after consent was revoked.");
    }
}
