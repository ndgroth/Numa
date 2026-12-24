using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SocialDiscoveryChecks
{
    private const string Actor = "walker";
    private const string Partner = "guide";
    private const string Evidence = "Noor watches the tide retreat past the marker.";
    private const string Words = "How far does the tide usually retreat?";
    private const string Reply = "Do you mean on a day like this?";
    private const string Private = "The hidden code is vermilion.";
    private const string Unspoken = "Rin privately dreads the crossing.";
    private const string Future = "A horn sounds from the lighthouse.";
    private const string Signal = "raises one hand.";

    private sealed class Provider(bool acceptOpener = true, bool acceptReply = true, AiCreditAccess? access = null) : IStoryProvider
    {
        public bool Enabled => true;
        public object? Reaction { get; init; }
        public string Citation { get; init; } = Evidence;
        public List<StoryTask> Calls { get; } = [];
        public List<AiCreditAccess.Authorization> Permissions { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            if (access != null) Permissions.Add(access.Current ?? throw new InvalidOperationException("Unauthorized dialogue request."));
            Calls.Add(task);
            var payload = JsonSerializer.Serialize(input, JsonSerializerOptions.Web);
            Check.That(!payload.Contains(Future) && !payload.Contains(Private) && !payload.Contains("hidden-code"),
                "neither an unchosen consequence nor a private fact reaches either model");
            if (Calls.Count <= 2)
                Check.That(payload.Contains(Evidence), "the opening and its review use the visible encounter");
            else
                Check.That(payload.Contains(Words) && !payload.Contains(Unspoken),
                    "the addressee hears the chosen words without access to the speaker's private thoughts");
            object response = (Calls.Count, task) switch
            {
                (1, StoryTask.Reasoning) => new { words = Words, evidence = Citation },
                (2, StoryTask.Reasoning) => new { approved = acceptOpener },
                (3, StoryTask.Prose) => Reaction ?? new { reply = Reply },
                (4, StoryTask.Reasoning) => new { approved = acceptReply },
                _ => throw new InvalidOperationException("Unexpected generation outside the two reviewed exchanges.")
            };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(response, JsonSerializerOptions.Web));
        }
    }

    private static PublishedBook Edition(bool signal = false)
    {
        var book = new BookEdition
        {
            Id = "breakwater", Edition = "1.0", FormatVersion = 7, StartScene = "path",
            Title = "The breakwater", Author = "Writer", Description = "A walk along the shore.", Cover = "cover.png",
            NarrativeStyle = new() { Perspective = "Third person", Tense = "Present", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Characters = [new() { Id = Actor, Name = "Rin" }, new() { Id = Partner, Name = "Noor" }],
            Facts = [new() { Id = "hidden-code", Label = Private, Kind = "knowledge", KnownTo = [Partner] }],
            Scenes = [
                new()
                {
                    Id = "path", Title = "Approach", Chapter = 1, Location = "Footpath",
                    ViewpointId = Actor, ViewpointName = "Rin", Passage = "Rin walks down the path.",
                    Actions = [new() { Id = "arrive", Label = "Continue as Rin", Passage = "The moment passes.", To = "shore" }]
                },
                new()
                {
                    Id = "shore", Title = "Low water", Chapter = 2, Location = "Shore",
                    ViewpointId = Actor, ViewpointName = "Rin", Passage = Evidence + " " + Unspoken,
                    Communication=signal ? new()
                    {
                        [Partner]=new() { Speaks=["Coastal"], Signal=Signal },
                        [Actor]=new() { Speaks=["Coastal"] }
                    } : null,
                    People = [new() { Id = Partner, Name = "Noor", SubjectName = "Rin",
                        CanConverse = true, HearsSpeech = true, ObservesActions = true }],
                    Actions = [new() { Id = "leave", Label = "Return to the path", Passage = Future, To = "path" }]
                }
            ]
        };
        book.Validate();
        return new(book, new(), "breakwater-digest", new Dictionary<string, string>());
    }

    private static SavedRun Open(PublishedBook book, bool optIn = true)
    {
        var state = book.StartReading(null);
        return ReaderTurn.Open(book, state, MenuComposer.Local(book, state)) with
        {
            Generation = new GenerationSettings(GenerationMode.FullyDynamic, 50, 500) { DiscoverActions = optIn }
        };
    }

    private static Task<SavedRun> Advance(PublishedBook book, SavedRun reading, Provider? provider,
        string? id = "arrive", string? request = null)
    {
        StoryWriter? writer = provider == null ? null : new(provider);
        var turn = new ReaderTurn(() => writer, (edition, state, _) => Task.FromResult(MenuComposer.Local(edition, state)),
            (_, _, _) => writer);
        var submission = new TurnSubmission(Guid.NewGuid(), reading.State.Revision, id, false, null, null);
        return turn.AdvanceAsync(book, reading, submission, request, provider == null ? null : GenerationMode.FullyDynamic);
    }

    private static SavedRun Restore(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static void OfferedOnly(SavedRun arrived)
    {
        var current = arrived.Moments[^1];
        Check.That(arrived.State is { Revision: 1, SceneId: "shore", Turns: [{ ActionId: "arrive" }] } &&
            arrived.Moments.Count == 2 && !current.Text.Contains(Words) && !current.Text.Contains(Reply) &&
            !arrived.State.CharacterMemories.Any(m => m.Kind is "said-to" or "heard-from" or "sent-signal" or "observed-signal") &&
            current.Menu is { Count: <= StoryEngine.MaximumSuggestions } && current.Menu.Any(c => c.Id == "leave"),
            "proposing a question preserves the exit and does not speak, answer or create a memory");
    }

    private static void Transcript(SavedRun saved, string words, bool answered)
    {
        var turn = saved.State.Turns[^1];
        var heard = saved.State.CharacterMemories.Where(m => m.Revision == turn.Revision).ToArray();
        bool Once(string speaker, string listener, string text) =>
            heard.Count(m => m.CharacterId == speaker && m.SubjectId == listener && m.Kind == "said-to" && m.Item == text) == 1 &&
            heard.Count(m => m.CharacterId == listener && m.SubjectId == speaker && m.Kind == "heard-from" && m.Item == text) == 1;
        Check.That(saved.State.Revision == 2 && saved.State.Turns.Count == 2 && saved.Moments.Count == 3 &&
            saved.State.SceneId == "shore" && Once(Actor, Partner, words) &&
            saved.Moments[^1].Text.Split(words, StringSplitOptions.None).Length == 2 &&
            saved.Moments[^1].Text.Split(Reply, StringSplitOptions.None).Length == (answered ? 2 : 1) &&
            (answered ? Once(Partner, Actor, Reply) : !heard.Any(m => m.Item == Reply)) &&
            saved.State.Facts.Count == 0 && saved.State.SituationHistory.Count == 0,
            "the selected exchange occupies one turn with exactly the speech each participant could hear");
    }

    private static async Task CheckSavedConsentAsync(PublishedBook book)
    {
        const string owner = "mode-reader";
        var catalog = ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(book.Book, JsonSerializerOptions.Web));
        var store = new MemoryStore();
        var account = await store.BookOwnerAsync(owner, book.Book.Id);
        var access = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var provider = new Provider(access: access);
        ReaderLibrary Service() => new(catalog, store, account, new(provider), new(provider, access), access);
        Task<ReadingView> Click(ReadingView view, string id) =>
            Service().ChooseAsync(view.Id, view.Revision, id, view.SubmissionId);
        var start = await Service().StartAsync(book.Book.Id);
        var settings = new GenerationSettings(GenerationMode.FullyDynamic, 36, 80) { DiscoverActions = true };
        var ready = await Service().SetGenerationAsync(start.Id, start.Revision, settings);
        Check.That(provider.Calls.Count == 0, "starting and opting into social discovery are free");

        var arrived = await Click(ready, "arrive");
        var retried = await Click(ready, "arrive");
        var resumed = await Service().GetAsync(start.Id);
        var question = resumed.Choices.Single(c => c.Label.Contains(Words));
        Check.That(arrived.Revision == retried.Revision && resumed.Revision == arrived.Revision &&
            arrived.Choices.SequenceEqual(resumed.Choices) && resumed.Generation == settings &&
            provider.Calls.Count == 2 && access.Current == null, "the arrival receipt preserves the reviewed question without a second charge");
        OfferedOnly((await store.GetAsync(owner, start.Id)).Save);

        var answered = await Click(resumed, question.Id);
        var repeated = await Click(resumed, question.Id);
        var restored = await Service().GetAsync(start.Id);
        Check.That(answered.Revision == repeated.Revision && restored.Revision == answered.Revision &&
            answered.Paragraphs.SequenceEqual(restored.Paragraphs) &&
            restored.Passage.Count(b => b.Speaker == "Noor" && b.Text[..b.VoicedLength].Contains(Reply)) == 1,
            "a replayed reply appears once in the listener's voice");
        Transcript((await store.GetAsync(owner, start.Id)).Save, Words, true);

        var fork = await Service().ForkAsync(start.Id, resumed.History.Count - 1);
        var branch = (await store.GetAsync(owner, fork.Id)).Save;
        OfferedOnly(branch);
        Check.That(fork.Generation == GenerationSettings.Authored && fork.Choices.Any(c => c.Id == question.Id && c.Label == question.Label) &&
            !fork.Paragraphs.Any(p => p.Contains(Reply)) && !branch.State.SocialHistory.Any(s => s.Detail?.Contains(Reply) == true),
            "the branch keeps the unasked question without the reply or the parent's spending permission");
        Check.That(provider.Calls.Count == 4 && provider.Permissions.Count == 4 && access.Current == null &&
            provider.Permissions.All(p => p.Owner == owner && p.ReadingId == start.Id &&
                p.MaximumCents == settings.TurnLimitCents && p.ReadingLimitCents == settings.ReadingLimitCents) &&
            provider.Permissions.Select(p => p.Operation).SequenceEqual(
                new[] { ready.SubmissionId, ready.SubmissionId, resumed.SubmissionId, resumed.SubmissionId }),
            "each proposal and review shares its own submission credit scope, with no calls for retries, reloads or forks");
    }

    internal static async Task RunAsync()
    {
        var book = Edition();
        await CheckSavedConsentAsync(book);
        foreach (bool signal in new[] { true, false })
        {
            var known = Edition(signal);
            var reviewer = new Provider { Reaction = signal ? new { signal=true } : new { silent=true } };
            var arrival = await Advance(known,Open(known),reviewer);
            var question = arrival.Moments[^1].Menu!.Single(c => c.Label.Contains(Words));
            var after = Restore(await Advance(known,arrival,reviewer,question.Id));
            var response = SocialDynamics.Transcript(after.State);
            Check.That(reviewer.Calls.Count == 4 && response is { Speech:null } &&
                response.Response == (signal ? "reviewed-signal" : "reviewed-silence") &&
                after.State.CharacterMemories.Any(m => m.Kind == "observed-signal" && m.Item == Signal) == signal &&
                !after.State.CharacterMemories.Any(m => m.CharacterId == Partner && m.Kind == "said-to") &&
                after.Moments[^1].Text.Contains(Signal) == signal, "reviewed silence and gestures replace provisional speech");
        }
        var invented = new Provider { Reaction=new { signal=true } };
        var reached = await Advance(book,Open(book),invented);
        var kept = await Advance(book,reached,invented,reached.Moments[^1].Menu!.Single(c => c.Label.Contains(Words)).Id);
        Check.That(invented.Calls.Count == 3 && SocialDynamics.Transcript(kept.State)?.Response == "Ask",
            "a provider cannot invent a new gesture or remove the local response");
        var unsupported = new Provider { Citation=Future };
        var unchanged = await Advance(book,Open(book),unsupported);
        Check.That(unsupported.Calls.Count == 1 && unchanged.State.Turns[^1].Starter == null,
            "a future citation is refused before review");
        foreach (var (typed, approve) in new[] { (false, true), (true, true), (false, false) })
        {
            var provider = new Provider(acceptReply: approve);
            var arrived = await Advance(book, Open(book), provider);
            OfferedOnly(arrived);
            var card = arrived.Moments[^1].Menu!.Single(c => c.Label.Contains(Words));
            var restored = Restore(arrived);
            Check.That(provider.Calls.Count == 2 &&
                restored.Moments[^1].Menu!.Any(c => c.Id == card.Id && c.Label == card.Label),
                "the reviewed question is a saved choice before any reply is commissioned");
            var result = typed ? await Advance(book, restored, provider, null, card.Label)
                : await Advance(book, restored, provider, card.Id);
            Transcript(Restore(result), Words, approve);
            Check.That(provider.Calls.Count == 4, "only the selected question requests a reply and one review");
            OfferedOnly(arrived);
        }

        var declined = new Provider(acceptOpener: false);
        var fallback = await Advance(book, Open(book), declined);
        var idle = new Provider();
        var optedOut = await Advance(book, Open(book, optIn: false), idle);
        var offline = await Advance(book, Open(book), null);
        foreach (var saved in new[] { fallback, optedOut, offline })
        {
            OfferedOnly(saved);
            var local = StoryEngine.Available(book.Book, saved.State)
                .First(a => a.Interaction?.Target == Partner && saved.Moments[^1].Menu!.Any(c => c.Id == a.Id));
            Check.That(!saved.Moments[^1].Menu!.Any(c => c.Label.Contains(Words)),
                "rejection or opt-out keeps the independent local opener");
            Transcript(await Advance(book, Restore(saved), null, local.Id), local.Interaction!.Words, false);
        }
        Check.That(declined.Calls.Count == 2 && idle.Calls.Count == 0, "offline and opted-out arrivals never request suggestions");
        Console.WriteLine("Passed reviewed social discovery, typed and clicked exchanges, local fallback and replay.");
    }
}
