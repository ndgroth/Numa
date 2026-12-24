using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AutomaticDiscoveryChecks
{
    private const string Actor = "operator";
    private const string Item = "prism disc";
    private const string Evidence = "A quarter turn of the prism disc shifts its indicator from plain to violet.";
    private const string Method = "Rotate the prism disc a quarter turn";
    private const string Outcome = "The indicator on the prism disc turns violet.";
    private const string Future = "The examiner reveals the final score.";
    private const string Private = "The hidden calibration number is 874.";

    private static readonly ConceptRule Rule = new("Prism disc indicator", Evidence, "Plain",
        [new("Plain"), new("Violet")], [new("Plain", Method, "Violet", Outcome, 1)]);

    private sealed class Review(string target = "item-1", bool approve = true, ConceptRule? rule = null,
        AiCreditAccess? access = null) : IStoryProvider
    {
        public bool Enabled => true;
        public List<string> Inputs { get; } = [];
        public List<AiCreditAccess.Authorization> Permissions { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            if (access != null) Permissions.Add(access.Current ?? throw new InvalidOperationException("Unauthorized discovery"));
            Inputs.Add(JsonSerializer.Serialize(input, JsonSerializerOptions.Web));
            Check.That(task == StoryTask.Reasoning && Inputs.Count <= 2,
                "discovery only requests the proposed method and an independent review");
            object response = Inputs.Count == 1 ? new { target, concept = rule ?? Rule } :
                new { grounded = true, safe = approve, consistent = true };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(response, JsonSerializerOptions.Web));
        }
    }

    private static StoryAction Continue(string id, string to) =>
        new() { Id = id, Label = "Continue as Iris", To = to, Passage = "The moment passes." };

    // This older package supplies a real object and a description, with no
    // declared item operations, abilities, world laws or new compilation pass.
    private static PublishedBook Edition(string passage = Evidence, bool disc = true)
    {
        var book = new BookEdition
        {
            Id = "optics", Edition = "1.0", FormatVersion = 7, StartScene = "stairs",
            Title = "After dark", Author = "Writer", Description = "A visit to a workshop.", Cover = "cover.png",
            IncidentalPolicy = new(), NarrativeStyle = new() { Perspective = "Third person", Tense = "Present", Tone = "Quiet" },
            Characters = [new() { Id = Actor, Name = "Iris" }, new() { Id = "examiner", Name = "Lee" }],
            Facts = [new() { Id = "hidden-number", Label = Private, Kind = "knowledge", KnownTo = ["examiner"] }],
            Scenes = [
                new()
                {
                    Id = "stairs", Title = "Arrival", Location = "Stairs", Chapter = 1,
                    ViewpointId = Actor, ViewpointName = "Iris", Passage = "Iris climbs the stairs.",
                    Actions = [Continue("enter", "bench")]
                },
                new()
                {
                    Id = "bench", Title = "In the workshop", Location = "Workbench", Chapter = 2,
                    ViewpointId = Actor, ViewpointName = "Iris", Passage = passage,
                    Possessions = disc ? [new("disc", Item, Actor)] : [],
                    Actions = [Continue("back", "stairs"),
                        new() { Id = "leave", Label = "Leave the workshop", Passage = "Iris steps out.", To = "outside" }]
                },
                new()
                {
                    Id = "outside", Title = "Results", Location = "Landing", Chapter = 3,
                    ViewpointId = "examiner", ViewpointName = "Lee", Passage = Future, Ending = true
                }
            ]
        };
        book.Validate();
        return new(book, new(), "optics-digest", new Dictionary<string, string>());
    }

    private static SavedRun Open(PublishedBook book, bool enabled = true, string freedom = "free")
    {
        var state = book.StartReading(null);
        if (freedom != "free") state = state with { Directives = [new(0, Actor, "freedom", freedom)] };
        var settings = new GenerationSettings(GenerationMode.FullyDynamic, 50, 500) { DiscoverActions = enabled };
        return ReaderTurn.Open(book, state, MenuComposer.Local(book, state)) with { Generation = settings };
    }

    private static Task<SavedRun> Advance(PublishedBook book, SavedRun reading, Review reviewer, string id,
        GenerationMode? mode = GenerationMode.FullyDynamic)
    {
        var writer = new StoryWriter(reviewer);
        var turn = new ReaderTurn(() => writer, (edition, state, _) => Task.FromResult(MenuComposer.Local(edition, state)),
            (_, _, _) => writer);
        var submission = new TurnSubmission(Guid.NewGuid(), reading.State.Revision, id, false, null, null);
        return turn.AdvanceAsync(book, reading, submission, null, mode);
    }

    private static SavedRun Restore(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static void OriginalArrival(SavedRun arrived)
    {
        Check.That(arrived.State is { SceneId: "bench", Revision: 1, Concepts.Count: 0 } &&
            arrived.Moments[^1].Menu!.Any(c => c.Id == "leave") && !arrived.Moments[^1].Text.Contains(Outcome),
            "a skipped or declined proposal preserves the original arrival and onward action");
    }

    internal static async Task RunAsync()
    {
        var book = Edition();
        var reviewer = new Review();
        var start = Open(book);
        Check.That(reviewer.Inputs.Count == 0 && start.State.Concepts.Count == 0 && start.State.Revision == 0,
            "opening a book creates no inferred state");
        var arrived = await Advance(book, start, reviewer, "enter");
        var scene = book.Scene("bench");
        var menu = arrived.Moments[^1].Menu!;
        var choice = menu.Single(c => c.Label == Method);
        Check.That(reviewer.Inputs.Count == 2 && reviewer.Inputs[0].Contains("item-1") &&
            reviewer.Inputs.All(s => s.Contains(Evidence) && !s.Contains(Future) &&
                !s.Contains(Private) && !s.Contains("hidden-number") && !s.Contains("examiner")),
            "proposal and review use only local evidence without private facts or the next viewpoint");
        Check.That(arrived.State is { Revision: 1, SceneId: "bench", Turns: [{ ActionId: "enter" }] } &&
            arrived.State.Concepts is [{ ActorId: Actor, Value: "Plain" }] &&
            ReadingConcepts.Visible(scene, arrived.State).Single().Value == "Plain" &&
            arrived.Moments.Count == 2 && !arrived.Moments[^1].Text.Contains(Outcome) &&
            menu.Count <= StoryEngine.MaximumSuggestions && menu.Any(c => c.Id == "leave") &&
            StoryEngine.MatchAction(StoryEngine.Available(book.Book, arrived.State), Method) == choice.Id,
            "arrival records only the initial state and offers a legal optional method alongside the exit");

        var restored = Restore(arrived);
        var item = restored.State.PersonalItems.Single();
        var lost = restored with { State = restored.State with { PersonalItems = [item with { HolderId = "examiner" }] } };
        Check.That(!StoryEngine.Available(book.Book, lost.State).Any(a => a.Id == choice.Id),
            "the method cannot follow the previous owner after loss of custody");
        await Check.ThrowsAsync<InvalidOperationException>(() => Advance(book, lost, reviewer, choice.Id),
            "a saved menu button cannot restore custody");

        var used = await Advance(book, restored, reviewer, choice.Id);
        Check.That(used.State.Revision == 2 && used.State.Minute == restored.State.Minute + 1 &&
            used.State.Turns[^1].ActionId == choice.Id && used.Moments[^1].Text.Contains(Outcome) &&
            used.State.PersonalItems.SequenceEqual(restored.State.PersonalItems) &&
            used.State.Facts.SequenceEqual(restored.State.Facts) && used.State.SituationHistory.Count == 0 &&
            ReadingConcepts.Visible(scene, Restore(used).State).Single().Value == "Violet" &&
            !StoryEngine.Available(book.Book, used.State).Any(a => a.Id == choice.Id),
            "the saved choice commits its one-minute effect once without a transfer or a new fact");
        var returned = await Advance(book, await Advance(book, used, reviewer, "back"), reviewer, "enter");
        Check.That(reviewer.Inputs.Count == 2 && ReadingConcepts.Visible(scene, returned.State).Single().Value == "Violet" &&
            ReadingConcepts.Visible(scene, arrived.State).Single().Value == "Plain",
            "returning preserves the result without another request or a change to the original branch");

        foreach (var (review, expectedCalls) in new[] { (new Review("item-2"), 1), (new Review(approve: false), 2) })
        {
            var declined = await Advance(book, start, review, "enter");
            OriginalArrival(declined);
            var back = await Advance(book, Restore(declined), review, "back");
            var again = await Advance(book, back, review, "enter");
            Check.That(again.State.Concepts.Count == 0, "returning cannot convert a rejected proposal into a rule");
            Check.That(review.Inputs.Count == expectedCalls,
                "unknown targets fail before review and a declined discovery is never requested twice on one branch");
        }
        var idle = new Review();
        OriginalArrival(await Advance(book, Open(book, enabled: false), idle, "enter"));
        OriginalArrival(await Advance(book, Open(book, freedom: "faithful"), idle, "enter"));
        OriginalArrival(await Advance(book, Open(book, freedom: "guided"), idle, "enter"));
        OriginalArrival(await Advance(book, start with { Generation = null }, idle, "enter", null));
        var hybrid = start with { Generation = new GenerationSettings(GenerationMode.Hybrid, 50, 500) };
        OriginalArrival(await Advance(book, hybrid, idle, "enter", GenerationMode.Hybrid));
        var absent = Edition("Iris turns towards the high windows.");
        OriginalArrival(await Advance(absent, Open(absent), idle, "enter"));
        Check.That(idle.Inputs.Count == 0, "consent, freedom and actual local evidence are required before any call");
        await CheckTechniqueAsync();
        await CheckSavedConsentAsync(book);
        Console.WriteLine("Passed opt-in item discovery, local evidence, menu replay, custody and repeat visits.");
    }

    private static async Task CheckTechniqueAsync()
    {
        const string line = "Iris steadies her pitch by humming in time with her steps.";
        const string action = "Hum in time with my steps";
        var book = Edition(line, disc: false);
        var technique = new ConceptRule("Pitch", line, "Wavering", [new("Wavering"), new("Steady")],
            [new("Wavering", action, "Steady", "Her pitch steadies.", 1)]);
        var provider = new Review("self", rule: technique);
        var arrival = await Advance(book, Open(book), provider, "enter");
        var choice = arrival.Moments[^1].Menu!.Single(c => c.Label == action);
        var after = await Advance(book, Restore(arrival), provider, choice.Id);
        Check.That(after.State.Concepts.Last().Value == "Steady" && provider.Inputs.Count == 2 &&
            after.State.PersonalItems.Count == 0 && after.State.Facts.Count == 0,
            "a self-contained technique needs neither an item registry nor a hardcoded method");
        var invalid = new Review("self", rule: technique with { Steps = [
            technique.Steps[0] with { Action = "Take the examiner's disc" }] });
        OriginalArrival(await Advance(book, Open(book), invalid, "enter"));
        Check.That(invalid.Inputs.Count == 1, "a personal technique cannot acquire an object");
    }

    private static async Task CheckSavedConsentAsync(PublishedBook book)
    {
        const string owner = "mode-reader";
        var catalog = ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(book.Book, JsonSerializerOptions.Web));
        var store = new MemoryStore();
        var account = await store.BookOwnerAsync(owner, book.Book.Id);
        var access = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var mock = new Review(access: access);
        ReaderLibrary Service() => new(catalog, store, account, new(mock), new(mock, access), access);
        var reader = Service();
        var start = await reader.StartAsync(book.Book.Id);
        var settings = new GenerationSettings(GenerationMode.FullyDynamic, 36, 80) { DiscoverActions = true };
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.SetGenerationAsync(start.Id, start.Revision,
            settings with { Mode = GenerationMode.Hybrid }), "discovery requires its own dynamic-mode opt-in");
        var ready = await reader.SetGenerationAsync(start.Id, start.Revision, settings);
        Check.That(mock.Inputs.Count == 0, "changing consent does not spend credits");
        var arrival = await reader.ChooseAsync(start.Id, ready.Revision, "enter", ready.SubmissionId);
        var duplicate = await reader.ChooseAsync(start.Id, ready.Revision, "enter", ready.SubmissionId);
        var resumed = await Service().GetAsync(start.Id);
        Check.That(arrival.Revision == duplicate.Revision && resumed.Generation == settings &&
            resumed.Choices.Any(c => c.Label == Method) && mock.Permissions.Count == 2 &&
            mock.Permissions.All(p => p.ReadingId == start.Id && p.Operation == ready.SubmissionId &&
                p.MaximumCents == 36 && p.ReadingLimitCents == 80), "both passes share consent and a retried submission costs nothing");
        var fork = await reader.ForkAsync(start.Id, 0);
        Check.That(fork.Generation == GenerationSettings.Authored && !fork.Generation.DiscoverActions &&
            fork.Concepts.Count == 0 && mock.Inputs.Count == 2, "an earlier branch has no pending proposal or inherited consent");
    }
}
