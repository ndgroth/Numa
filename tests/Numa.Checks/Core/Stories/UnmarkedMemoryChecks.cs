using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class UnmarkedMemoryChecks
{
    private const string Earlier = "Mira promised to mend the lighthouse beacon.";
    private const string Current = "The coastal tower lit up again after Mira repaired its shattered lamp.";
    private const string Unread = "The coastal surveyor denied the report.";
    private const string Hidden = "The keeper secretly plans to sell the island.";
    private const string Owner = "mode-reader";
    private const string Refusal = "Mira turned down a place on the rescue launch.";
    private const string Explanation = "Mira explained she had stayed ashore to watch for the missing child.";
    private const string Reversal = "Mira requested a berth aboard the evacuation ferry.";

    // A pre-literary edition. The reader has neither marked a phrase nor
    // created a side scene, and nothing in the edition connects these passages.
    internal static BookCatalog Catalog(bool otherViewpoint = false, string? history = null, string later = Current,
        string earlier = Earlier)
    {
        var actor = otherViewpoint ? "keeper" : "pilot";
        var name = otherViewpoint ? "Paz" : "Sol";
        var book = new BookEdition
        {
            Id = "southbank", Edition = "1.0", Title = "Southbank", Author = "Writer", Cover = "cover.png",
            FormatVersion = BookEdition.HistoryFormat, StartScene = "west", Description = "A coastal watch.",
            NarrativeStyle = new() { Perspective = "Third person", Tense = "Past", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Characters = [new() { Id = "pilot", Name = "Sol" }, new() { Id = "keeper", Name = "Paz" }],
            Facts = [new() { Id = "auction", Kind = "knowledge", Label = Hidden, KnownTo = ["keeper"] }],
            Scenarios = [new() { Id = "coast", Title = "The coast", Scene = "west", InitialFacts = ["auction"] }],
            Scenes = [
                new()
                {
                    Id = "west", Title = "Morning", Chapter = 1, Location = "Harbour",
                    ViewpointId = "pilot", ViewpointName = "Sol", Passage = earlier,
                    Actions = [
                        new() { Id = "sail", Label = "Continue as " + name, Passage = "The moment passes.", To = "east" },
                        new() { Id = "stop", Label = "Stay ashore", Passage = "The boat left.", To = "home" }
                    ]
                },
                new()
                {
                    Id = "east", Title = "Evening", Chapter = 8, Location = "Channel", HistoryScope = history,
                    ViewpointId = actor, ViewpointName = name, Passage = later,
                    Actions = [new() { Id = "land", Label = "End the watch", Passage = "The bell rang.", To = "jetty" }]
                },
                new()
                {
                    Id = "jetty", Title = "Night", Chapter = 9, Location = "Jetty", HistoryScope = history,
                    ViewpointId = actor, ViewpointName = name, Passage = Unread, Ending = true
                },
                new()
                {
                    Id = "home", Title = "A closed door", Chapter = 2, Location = "Harbour",
                    ViewpointId = "pilot", ViewpointName = "Sol", Passage = "The harbour fell silent.", Ending = true
                }
            ]
        };
        return ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
    }

    private sealed record Interpretation(string Passage, BehaviorReading Draft, string? OtherKind = null,
        string? OtherBasis = null, bool Invalid = false, string? ReviewerEvidence = null);

    private sealed class Review(AiCreditAccess credit, bool approve, Interpretation? interpretation = null) : IStoryProvider
    {
        public bool Enabled => true;
        internal List<AiCreditAccess.Authorization> Calls { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(credit.Current ?? throw new InvalidOperationException("Unapproved memory review."));
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var wire = data.GetRawText();
            Check.That(Calls.Count <= 2 && task == StoryTask.Reasoning &&
                data.GetProperty("passage").GetString() == (interpretation?.Passage ?? Current) &&
                !wire.Contains(Unread) && !wire.Contains(Hidden) && !wire.Contains("auction") && !wire.Contains("west"),
                "unmarked comparisons share only observed evidence, with no future, private knowledge or scene keys");
            if (interpretation != null)
                return Task.FromResult<JsonElement?>(AssessBehavior(data,interpretation));
            Check.That(!data.TryGetProperty("considerBehavior",out _),
                "a commitment alone retains its specific promise and deadline checks");
            var item = Calls.Count == 1 ? data.GetProperty("candidates").EnumerateArray().Single() : data.GetProperty("candidate");
            Check.That(item.GetProperty("evidence").GetString() == Earlier,
                "the proposal and its independent review use the actual unmarked promise");
            object reply = Calls.Count == 1
                ? new { relation = "promise-kept", candidate = item.GetProperty("number").GetInt32(), quote = Current }
                : new { approved = approve };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(reply,JsonSerializerOptions.Web));
        }

        private JsonElement AssessBehavior(JsonElement data, Interpretation trial)
        {
            var behavior = trial.Draft;
            var schema = WritingContract.Schema(StoryTask.Reasoning,data);
            Check.That(schema != null && schema.Value.GetProperty("properties").TryGetProperty(
                Calls.Count == 1 ? "candidate" : "evidence",out _),
                "schema-enabled providers can constrain both behavior responses");
            if (Calls.Count == 1)
            {
                var earlier = data.GetProperty("candidates").EnumerateArray().Single();
                Check.That(earlier.GetProperty("number").GetInt32() == 1 &&
                    earlier.GetProperty("evidence").GetString() == Refusal,
                    "the writer receives the earlier action from this character's actual route");
                return JsonSerializer.SerializeToElement(new { relation = behavior.Kind, candidate = 1, excerpt = 1, behavior.Basis,
                    behavior.EarlierAnchor, behavior.LaterAnchor, behavior.Explanation, alternative = behavior.Alternative ?? "" },
                    JsonSerializerOptions.Web);
            }
            Check.That(data.EnumerateObject().Select(p => p.Name).ToHashSet().SetEquals(
                ["earlier","later","passage","earlierAnchor","laterAnchor","explanation","alternative"]) &&
                data.GetProperty("earlier").GetString() == Refusal && data.GetProperty("later").GetString() == trial.Passage &&
                data.GetProperty("earlierAnchor").GetString() == behavior.EarlierAnchor &&
                data.GetProperty("laterAnchor").GetString() == behavior.LaterAnchor &&
                data.GetProperty("explanation").GetString() == behavior.Explanation &&
                data.GetProperty("alternative").GetString() == behavior.Alternative,
                "the independent reviewer receives only the selected evidence and commentary, with no kind or basis");
            return JsonSerializer.SerializeToElement(new
            {
                evidence = trial.ReviewerEvidence ?? behavior.LaterAnchor, approved = approve,
                kind = trial.OtherKind ?? behavior.Kind, basis = trial.OtherBasis ?? behavior.Basis
            });
        }
    }

    internal static async Task RunAsync()
    {
        var catalog = Catalog();
        var settings = new GenerationSettings(GenerationMode.FullyDynamic,32,90) { ReviewMemories = true };
        await ThroughLibraryAsync(catalog,settings,approve:true);
        await ThroughLibraryAsync(catalog,settings,approve:false);
        await ThroughLibraryAsync(catalog,settings with { DiscoverActions = true },approve:true);
        await ThroughLibraryAsync(catalog,settings with { ReviewMemories = false },approve:true);
        await ThroughLibraryAsync(catalog,settings with { ReviewMemories = false, DiscoverActions = true },approve:true);
        await BoundariesAsync(catalog.Latest.Single(),settings);
        await RecurringWordsAsync();
        await BehaviorAsync(settings);
        Console.WriteLine("Passed automatic memory consent, unmarked passages, rejection, privacy, replay and forks.");
    }

    private static async Task BehaviorAsync(GenerationSettings settings)
    {
        // Only the name is distinctive in both passages. No link is precompiled.
        var stated = new Interpretation(Explanation,new("purpose-revealed","stated","turned down a place",
            "watch for the missing child","Mira says she stayed ashore to look for the child.",null));
        var inferred = new Interpretation(Reversal,new("changed-mind","inferred","turned down a place",
            "requested a berth","Mira may have reconsidered leaving by sea.",
            "The ferry may have offered a safer crossing than the launch."));
        Task Read(Interpretation trial,bool approve = true) =>
            ThroughLibraryAsync(Catalog(later:trial.Passage,earlier:Refusal),settings,approve,trial);
        await Read(stated);
        await Read(inferred);
        await Read(stated,approve:false);
        await Read(inferred with { OtherKind = "changed-circumstances" });
        await Read(inferred with { OtherBasis = "stated" });
        await Read(stated with { ReviewerEvidence = "words not found in either passage" });
        await Read(inferred with { Draft = inferred.Draft with { Alternative = null }, Invalid = true });
        await Read(stated with { Draft = stated.Draft with { EarlierAnchor = "boarded the boat" }, Invalid = true });
        var leak = stated.Draft with { Explanation = stated.Draft.Explanation + " " + Hidden };
        Check.That(leak.SupportedBy(Refusal,Explanation), "the private sentence must reach the local disclosure check");
        await Read(stated with { Draft = leak, Invalid = true });
        await Read(inferred with { Draft = inferred.Draft with { Alternative = "Mira feared the launch. " + Hidden },
            Invalid = true });
        Console.WriteLine("Passed independently reviewed conduct, uncertainty, disclosure checks and offline replay.");
    }

    private static async Task RecurringWordsAsync()
    {
        const string wording = "The beacon on the roof of the lighthouse was dark again.";
        foreach (var (test,expected) in new[]
        {
            (Catalog(later:wording),true),
            (Catalog(otherViewpoint:true,later:wording),false),
            (Catalog(history:"different",later:wording),false),
            (Catalog(later:"The beacon on the roof of the old mill was dark again."),false),
            (Catalog(later:wording+" Beside the lighthouse stood a second beacon."),false)
        })
        {
            var book = test.Latest.Single();
            var state = book.StartReading(null);
            var original = ReaderTurn.Open(book,state,MenuComposer.Local(book,state));
            var turn = new ReaderTurn(() => null,(b,r,_) => Task.FromResult(MenuComposer.Local(b,r)),(_,_,_) => null);
            var result = await turn.AdvanceAsync(book,original,new(Guid.NewGuid(),0,"sail",false,null,null),null);
            var current = result.Moments[^1];
            Check.That(expected ? current.Connections is [{ Relation:"wording",Earlier:Earlier,Current:wording }] :
                current.Connections == null,
                "repeated words require one distinctive pair from the same route, never a shared word or competing matches");
            var ordinary = StoryEngine.Apply(book.Book,state,"sail");
            Check.That(current.Text.Contains(book.Scene(result.State.SceneId).Passage,StringComparison.Ordinal) &&
                !current.Text.Contains(Earlier,StringComparison.Ordinal) &&
                result.State.CharacterMemories.SequenceEqual(ordinary.CharacterMemories) &&
                result.State.Facts.SequenceEqual(ordinary.Facts) && result.State.Directives.Count == 0,
                "an offline observation is separate from prose, directives and character knowledge");
        }
    }

    // Measure real selection and review separately from the mocked consent
    // tests. The expected relationship is never sent as input.
    internal static async Task LocalAsync(StoryWriter writer)
    {
        const string unrelated = "A distant river pilot switched on a reading light in his cabin.";
        foreach (var passage in new[] { Current, unrelated })
        {
            var book = Catalog(later:passage).Latest.Single();
            var state = book.StartReading(null);
            var settings = new GenerationSettings(GenerationMode.FullyDynamic,32,90) { ReviewMemories = true };
            var start = ReaderTurn.Open(book,state,MenuComposer.Local(book,state)) with { Generation = settings };
            var turn = new ReaderTurn(() => writer,(b,s,_) => Task.FromResult(MenuComposer.Local(b,s)),(_,_,_) => null);
            var after = await turn.AdvanceAsync(book,start,new(Guid.NewGuid(),0,"sail",false,null,null),
                null,GenerationMode.FullyDynamic);
            var match = after.Moments[^1].Connections?.SingleOrDefault();
            Check.That(after.State.Directives.Count == 0 && after.State.Turns[0].ObservedPassage &&
                (match == null || match.Earlier == Earlier && passage.Contains(match.Current,StringComparison.Ordinal)),
                "local automatic review uses only the witnessed passages");
            var expected = passage == Current ? "promise-kept" : "no match";
            Console.WriteLine($"Southbank · expected {expected} · observed {match?.Relation ?? "no match"}");
        }
    }

    private static async Task ThroughLibraryAsync(BookCatalog catalog,GenerationSettings settings,bool approve,
        Interpretation? interpretation = null)
    {
        var book = catalog.Latest.Single();
        var store = new MemoryStore();
        var account = await store.BookOwnerAsync(Owner,book.Book.Id);
        var credit = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var provider = new Review(credit,approve,interpretation);
        ReaderLibrary Service() => new(catalog,store,account,new(provider),new(provider,credit),credit);
        Task<ReadingView> Sail(ReadingView view) => Service().ChooseAsync(view.Id,view.Revision,"sail",view.SubmissionId);

        var opening = await Service().StartAsync(book.Book.Id);
        if (interpretation == null && settings.ReviewMemories && approve && !settings.DiscoverActions)
            foreach (var mode in new[] { GenerationMode.Authored, GenerationMode.Hybrid })
                await Check.ThrowsAsync<InvalidOperationException>(() =>
                    Service().SetGenerationAsync(opening.Id,opening.Revision,settings with { Mode = mode }),
                    "memory review requires explicit fully dynamic generation");
        var ready = await Service().SetGenerationAsync(opening.Id,opening.Revision,settings);
        Check.That(provider.Calls.Count == 0 && ready.Connections.Count == 0,
            "opening, settings and menu display do no memory analysis");
        var first = await Sail(ready);
        var replay = await Sail(ready);
        var loaded = await Service().GetAsync(first.Id);
        var saved = (await store.GetAsync(Owner,first.Id)).Save;
        var state = saved.State;
        var ordinary = StoryEngine.Apply(book.Book,book.StartReading(null),"sail");
        Check.That(state.Revision == 1 && state.Turns is [{ ActionId:"sail", ObservedPassage:true }] &&
            saved.Moments.Count == 2 && saved.Moments[0].Connections is not { Count:>0 } &&
            saved.Moments[1].Text == (interpretation?.Passage ?? Current) &&
            state.Directives.Count == 0 && state.Minute == ordinary.Minute &&
            state.Facts.SequenceEqual(ordinary.Facts) && state.PersonalItems.SequenceEqual(ordinary.PersonalItems) &&
            state.CharacterMemories.SequenceEqual(ordinary.CharacterMemories) && state.CharacterBeliefs.SequenceEqual(ordinary.CharacterBeliefs) &&
            saved.Moments[1].Menu!.SequenceEqual(MenuComposer.Local(book,ordinary)),
            "unmarked comparisons leave the passage, menu, world and turn count intact");
        if (!settings.ReviewMemories || !approve || interpretation is { Invalid:true } or { OtherKind:not null }
            or { OtherBasis:not null } or { ReviewerEvidence:not null })
            Check.That(first.Connections.Count == 0, "an unapproved or disputed interpretation stays off the page");
        else if (interpretation != null)
        {
            Check.That(first.Connections is [{ EarlierChapter:1, Earlier:Refusal, Relation:"behavior" } connection] &&
                connection.Current == interpretation.Passage && connection.Behavior == interpretation.Draft,
                "the optional explanation retains both anchors, its basis and any alternative reading");
            var old = state with { Turns = [state.Turns[0] with { ObservedPassage = false }] };
            Check.That(LiteraryMemory.ForReview(book.Book,old,book.Scene(old.SceneId)).Count == 0,
                "a legacy turn without a witnessed passage cannot support a retrospective explanation");
        }
        else
            Check.That(first.Connections is [{ EarlierChapter:1, Earlier:Earlier, Current:Current, Relation:"promise-kept" }],
                "a separately approved comparison appears only under the new permission");
        Check.That(first.Revision == replay.Revision && loaded.Revision == first.Revision &&
            first.Connections.SequenceEqual(replay.Connections) && first.Connections.SequenceEqual(loaded.Connections) &&
            first.Connections.SequenceEqual(saved.Moments[1].Connections ?? []) &&
            first.Choices.SequenceEqual(loaded.Choices), "a repeated submission and a serialized reload preserve the passive result");

        var fork = await Service().ForkAsync(loaded.Id,1);
        var earlier = await Service().ForkAsync(loaded.Id,0);
        var replayedEarlier = await Sail(earlier);
        Check.That(fork.Generation == GenerationSettings.Authored && fork.Connections.SequenceEqual(first.Connections) &&
            earlier.Connections.Count == 0 && replayedEarlier.Connections.Count == 0,
            "a fork keeps only prior comparisons, never the consent or an unread future result");
        var expectedCalls = !settings.ReviewMemories ? 0 : interpretation?.Invalid == true ? 1 : 2;
        Check.That(provider.Calls.Count == expectedCalls && credit.Current == null &&
            provider.Calls.All(p => p.Owner == Owner && p.Operation == ready.SubmissionId && p.ReadingId == opening.Id &&
                p.MaximumCents == settings.TurnLimitCents && p.ReadingLimitCents == settings.ReadingLimitCents),
            "only opted-in arrival receives the two checks within a single credit scope");
    }

    private static async Task BoundariesAsync(PublishedBook book,GenerationSettings settings)
    {
        PublishedBook Window(string scene,string action,PublishedBook? source = null) => (source ?? book) with { Metadata = new()
        {
            ChoiceWindows = new Dictionary<string,IReadOnlyDictionary<string,ChoiceWindow>>
            {
                [scene] = new Dictionary<string,ChoiceWindow> { [action] = new(1) }
            }
        } };
        var provider = new Review(new AiCreditAccess(new ReadingGenerationChecks.Meter()),approve:true);
        var turn = new ReaderTurn(() => new(provider),
            (b,s,_) => Task.FromResult(MenuComposer.Local(b,s)),(_,_,_) => null);
        async Task Withheld(PublishedBook edition,ChoicePage? page = null)
        {
            var start = edition.StartReading(null);
            var ready = ReaderTurn.Open(edition,start,MenuComposer.Local(edition,start)) with { Generation = settings };
            var result = await turn.AdvanceAsync(edition,ready,new(Guid.NewGuid(),0,"sail",false,null,null),
                null,GenerationMode.FullyDynamic,page);
            Check.That(result.Moments[^1].Connections is not { Count:>0 } &&
                (page == null || !result.State.Turns[^1].ObservedPassage),
                "a partial departure, windowed arrival, other viewpoint or changed history withholds the connection");
        }
        await Withheld(Window("west","stop"),new(0,2));
        await Withheld(Window("east","land"));
        await Withheld(Catalog(otherViewpoint:true).Latest.Single());
        await Withheld(Catalog(history:"island").Latest.Single());
        var conduct = Catalog(later:Explanation,earlier:Refusal).Latest.Single();
        await Withheld(Window("west","stop",conduct),new(0,2));
        await Withheld(Catalog(otherViewpoint:true,later:Explanation,earlier:Refusal).Latest.Single());
        await Withheld(Catalog(history:"island",later:Explanation,earlier:Refusal).Latest.Single());

        // A saved or later cancelled phrase belongs to the explicit tool.
        // The separate unmarked review cannot quietly select it again.
        var state = book.StartReading(null);
        var opening = ReaderTurn.Open(book,state,MenuComposer.Local(book,state));
        var marked = await turn.AdvanceAsync(book,opening,new(Guid.NewGuid(),0,null,false,null,null),"notice: lighthouse beacon");
        var cancelled = await turn.AdvanceAsync(book,marked,new(Guid.NewGuid(),1,null,false,null,null),"cancel intention 1");
        foreach (var run in new[] { marked, cancelled })
        {
            var arrived = await turn.AdvanceAsync(book,run with { Generation = settings },
                new(Guid.NewGuid(),run.State.Revision,"sail",false,null,null),null,GenerationMode.FullyDynamic);
            Check.That(arrived.State.Turns[0].ObservedPassage && arrived.Moments[^1].Connections is not { Count:>0 },
                "memory review never claims a passage already handled by an explicit intention");
        }
    }
}
