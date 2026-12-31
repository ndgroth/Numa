using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ArrivalProfileChecks
{
    private const string Owner = "arrival-profile-reader";
    private const string Repair = "Sol fixes the winch with a pin from the broken compass.";

    private static BookCatalog Catalog()
    {
        var harbour = ProfileMemoryChecks.Room();
        var pier = harbour.Scenes[0];
        pier.Actions[0] = new() { Id = "repair", Label = "Repair the winch", Passage = Repair, Minutes = 1 };
        // Keep the approved outcome verbatim so only the observation can use
        // the selected model. Other menu entries are never evidence.
        var source = JsonSerializer.SerializeToNode(harbour, JsonSerializerOptions.Web)!;
        source["cover"] = "cover.png";
        source["scenes"]![0]!["direction"] = JsonSerializer.SerializeToNode(
            new SceneDirection(pier.Passage, new Dictionary<string, string> { ["detail"] = "authored only" }),
            JsonSerializerOptions.Web);
        return ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(source));
    }

    private sealed class Model(AiCreditAccess credit) : IStoryProvider, IConductReader
    {
        internal List<AiCreditAccess.Authorization> Calls { get; } = [];
        public bool Enabled => credit.Current?.Model == ReadingModelOption.LocalId;
        public bool UsesLocalWriting => true;
        public string LocalWritingModel => "profile-fixture";
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new(ReadingModelOption.LocalId, LocalWritingModel, true)]);

        public Task<IReadOnlyList<ConductCue>?> ReadAsync(ConductSample sample, CancellationToken token) =>
            throw new NotSupportedException("Deferred conduct also invoked the inline profile reader.");

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(credit.Current ?? throw new InvalidOperationException("Missing authorization."));
            var data = (JsonElement)input;
            var sample = data.GetProperty("deliveredConduct");
            Check.That(task == StoryTask.Reasoning && data.EnumerateObject().Count() == 1 &&
                sample.GetProperty("actor").GetString() == "Sol" && !sample.GetProperty("public").GetBoolean() &&
                sample.GetProperty("target").ValueKind == JsonValueKind.Null &&
                sample.GetProperty("passage").EnumerateObject().Single().Value.GetString() == Repair,
                "Only the delivered action may supply conduct evidence.");
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
            {
                scores = new[] { new { performer = "Sol", line = 1, trait = "resourcefulness", value = 90, confidence = 92 } }
            }));
        }
    }

    internal static async Task RunAsync()
    {
        var catalog = Catalog();
        var book = catalog.Latest.Single().Book;
        var store = new MemoryStore();
        var access = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var model = new Model(access);
        var account = await store.BookOwnerAsync(Owner, book.Id);
        var library = new ReaderLibrary(catalog, store, account, new(model), new(model, access), access,
            conductReader: model);
        var settings = new GenerationSettings(GenerationMode.FullyDynamic, 24, 80)
            { Model = ReadingModelOption.LocalId, PrepareChoices = true, ReviewProfiles = true };
        async Task<ReadingView> Ready()
        {
            var opening = await library.StartAsync(book.Id);
            return await library.WithSnapshot(opening).SetGenerationAsync(opening.Id, opening.Revision, settings);
        }
        Task<ReadingView> Choose(ReadingView v, string id = "repair") =>
            library.WithSnapshot(v).ChooseAsync(v.Id, v.Revision, v.Choices.Single(c => c.Id == id).Id, v.SubmissionId);
        static Reading State(ReadingView v) => v.Snapshot!.Save.State;
        string[] Eligible(ReadingView v) => StoryEngine.Available(book, State(v)).Select(a => a.Id).Order().ToArray();
        IReadOnlyList<ProfileAssessment> Evidence(ReadingView v) => ProfileTimeline.RecentAssessments(book, State(v));

        var ready = await Ready();
        await library.PrepareChoicesAsync(ready, null, null, visible: 15, limit: 4);
        await library.ReviewArrivalAsync(ready, default);
        var committed = await Choose(ready);
        var replay = await Choose(ready);
        var loaded = await library.GetAsync(committed.Id);
        await library.ReviewArrivalAsync(replay, default);
        await library.ReviewArrivalAsync(loaded, default);
        Check.That(committed.CanReviewArrival && !loaded.CanReviewArrival && !replay.CanReviewArrival &&
            loaded.Paragraphs.Any(p => p.Contains(Repair, StringComparison.Ordinal)) &&
            Evidence(loaded).Count == 0 && model.Calls.Count == 0,
            "Only a newly committed, delivered choice may authorize a deferred profile review.");

        var reviewed = await library.ReviewArrivalAsync(committed, default);
        await library.ReviewArrivalAsync(committed, default);
        await library.ReviewArrivalAsync(reviewed, default);
        var restored = await library.GetAsync(reviewed.Id);
        Check.That(model.Calls is [{ Owner: Owner, Model: ReadingModelOption.LocalId, MaximumCents: 24,
                ReadingLimitCents: 80 } permit] && permit.Operation == ready.SubmissionId && permit.ReadingId == ready.Id &&
            access.Current == null && !reviewed.CanReviewArrival && reviewed.Revision == committed.Revision + 1 &&
            restored.Revision == reviewed.Revision && Evidence(restored) is
                [{ Revision: 1, ActorId: "sol", Kind: "decision", Status: "rated",
                    Cues: [{ Trait: "resourcefulness", Value: 90, Confidence: 92, Evidence: Repair }] }],
            "One profile observation must survive reload under the original submission's authority.");
        Check.That(State(restored).Revision == State(loaded).Revision && restored.Minute == loaded.Minute &&
            restored.History.SequenceEqual(loaded.History) && restored.Paragraphs.SequenceEqual(loaded.Paragraphs) &&
            restored.Choices.SequenceEqual(loaded.Choices) && Eligible(restored).SequenceEqual(Eligible(loaded)),
            "Review changed story time, text, history, offered choices or the eligible pool.");

        var later = await Choose(restored, "w2");
        var before = await library.ForkAsync(later.Id, 0);
        var after = await library.ForkAsync(later.Id, 1);
        Check.That(before.Generation == GenerationSettings.Authored && after.Generation == GenerationSettings.Authored &&
            Evidence(before).Count == 0 && Evidence(await library.GetAsync(after.Id)) is
                [{ Revision: 1, Cues: [{ Evidence: Repair }] }] && model.Calls.Count == 1,
            "A fork may retain evidence only for a choice on its own history.");

        var stale = await Choose(await Ready());
        await library.WithSnapshot(stale).SetGenerationAsync(stale.Id, stale.Revision, GenerationSettings.Authored);
        await library.ReviewArrivalAsync(stale, default);
        Check.That(stale.CanReviewArrival && model.Calls.Count == 1 && Evidence(await library.GetAsync(stale.Id)).Count == 0,
            "A withdrawn permission still triggered a profile review.");
    }
}
