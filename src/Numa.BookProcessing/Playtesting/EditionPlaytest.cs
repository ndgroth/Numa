using System.Text.Json;
using Numa.Core;

namespace Numa.BookStudio;

public sealed record LiteraryCoverage(int Version, int Windows, int ReviewedWindows, int EmptyWindows,
    int CitedObservations, int RejectedObservations, int CharacterStudies, int Developments, int ReviewedChoices,
    int UnverifiedGroups);

public sealed record EditionPlaytestReport(
    string BookId, string Edition, int RoutesCompleted, int ScenesVisited, int PrincipalTurns,
    int CharacterScenes, int ScenesWithPortableProps, int ScenesWithStorage, int NamedPossessions,
    int StoryArcs, int RelationshipStates, int EmotionalResponses, int FixtureVariations,
    IReadOnlyDictionary<string,int> DetailsByOrigin, int PickupsPlayed, int StorageActionsPlayed,
    int TransfersPlayed, int EmotionalResponsesPlayed, int FixtureChangesPlayed, int LaterChoicesPlayed,
    int RewrittenCharacterScenes, int SourceBasedCharacterScenes, int CharacterPhases,
    int WorldScenesPrepared, int SocialScenesPrepared, int ScenesWithWitnesses, int ScenesWithConversation,
    IReadOnlyDictionary<string,int> SocialNotesByKind)
{
    public int SourceHandoffsPlayed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImportReadiness? Readiness { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ManuscriptCoverage? NarrativeCoverage { get; init; }
    public EditionBehavior? Behavior { get; init; }
    public RouteReview? RouteReview { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InitiativeRequestReview? Requests { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AmbitionCoverage? Ambitions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ThreadPlaytestReport? ThreadDecisions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HistoryPlaytestReport? Histories { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LiteraryCoverage? Literary { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IntelligenceReport? Intelligence { get; init; }
    public int ReunionBehaviorsObserved { get; init; }
    public int SourceScenesWithReviewedChoices { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AgencyCoverage? Agency { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlanCoverage? PlannedChoices { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DecisionRepairCoverage? DecisionReplay { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EditionBenchmark? Benchmark { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImportEffort? Effort { get; init; }
    public int WorldFallbackScenes { get; init; }
    public int PartialWorldScenes { get; init; }
    public IReadOnlyList<ChoiceComparison> ChoiceComparisons { get; init; } = [];
    public int EarnedCallbacksPlayed { get; init; }
    public int AlternateEndingsPlayed => ChoiceComparisons.Where(c => c.Endings != null)
        .Select(c => c.Endings!.Alternative).Distinct(StringComparer.Ordinal).Count();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ArtworkPlacement>? Artwork { get; init; }
    public VirtualReaderReport? VirtualReaders { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImportQualityReport? Quality { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EditorialQuality? Editorial { get; init; }
    public string? CheckedBookDigest { get; init; }
    public string? CheckedWorldDigest { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ResponseCoverage? Responses { get; init; }
}

// Exercise the compiled edition with the same state transitions used by the reader.
// Each optional probe forks from the baseline so an experiment cannot change a different route.
public static class EditionPlaytest
{
    public const string FileName = "playtest.json";

    public static async Task<EditionPlaytestReport> RunAsync(StoryPackage package, StudioDraft draft, CancellationToken token = default,
        ImportedBook? source=null, SourceCastRegister? register=null)
    {
        token.ThrowIfCancellationRequested();
        var threads = new ThreadPlaytest(package, draft);
        var histories = new HistoryPlaytest(draft);
        var structural = CheckRoutes(package,draft,threads,histories,token);
        var report = structural with
        {
            CheckedBookDigest = Convert.ToHexString(package.BookDigest.Span),
            CheckedWorldDigest = Convert.ToHexString(package.WorldDigest.Span),
            NarrativeCoverage=ManuscriptIntelligence.Compile(package.Book,draft,token),
            Responses = AgencyPlaytest.CheckResponses(package,token),
            PlannedChoices = ConsequencePlanning.Measure(package,draft,token),
            DecisionReplay=DecisionRepairCoverage.Measure(package,draft,source,token),
            Benchmark=draft.IncludesCompleteSource ? await EditionBenchmark.MeasureAsync(package,token) : null,
            Ambitions=AmbitionReview.Measure(package,draft,token),
            Quality=source==null ? null : ImportQuality.Inspect(draft,source,token,register),
            Literary=draft.Literary is { } reading ? new(1,reading.Windows,reading.ReviewedWindows,reading.EmptyWindows,
                reading.Observations.Count,reading.RejectedObservations,draft.Cast.Count(c=>c.Study is { Findings.Count: > 0 }),
                draft.Threads.Count,draft.Threads.Count(t=>EditionCompiler.ReviewedConnection(draft,t)),reading.UnverifiedGroups) : null,
            ThreadDecisions=await threads.RunAsync(token),
            Histories=histories.Run(package.Book,token),
            VirtualReaders=await VirtualReaders.RunAsync(package,token)
        };
        if (draft.Literary == null) return report;
        report = report with
        {
            Intelligence = await IntelligenceReport.MeasureAsync(package,draft,report,token)
        };
        return source == null ? report : report with
        {
            Editorial = EditorialQuality.Measure(source,draft,report,token)
        };
    }

    // Keep the original offline authoring entry point. The import pipeline
    // awaits RunAsync directly, including cancellation during virtual paths.
    public static EditionPlaytestReport Run(StoryPackage package, StudioDraft draft, CancellationToken token = default) =>
        RunAsync(package,draft,token).GetAwaiter().GetResult();

    private static EditionPlaytestReport CheckRoutes(StoryPackage package, StudioDraft draft, ThreadPlaytest threads, HistoryPlaytest histories,
        CancellationToken token)
    {
        var book = package.Book;
        var scenes = book.Scenes.ToDictionary(s => s.Id);
        var facts = book.Facts.ToDictionary(f => f.Id);
        var characterScenes = book.Scenes.Where(s => !s.Ending && s.Id != book.StartScene &&
            s.ViewpointId != FullBookCompiler.BaselineId).ToArray();
        var actions = book.Scenes.SelectMany(s => s.Actions).Concat(book.Rules.Select(r => r.Action)).ToArray();
        var dependencies = actions.SelectMany(a => a.Requires).ToHashSet();
        var agency = draft.Literary == null ? null : new AgencyPlaytest.Sample(book,dependencies,token);
        var origins = draft.Scenes.SelectMany(s => s.Details).GroupBy(d => d.Basis)
            .ToDictionary(g => g.Key, g => g.Count());
        var visited = new HashSet<string>();
        var comparisons = new List<ChoiceComparison>();
        var requests = new InitiativePlaytest(book);
        var testedDecisions = new HashSet<string>(StringComparer.Ordinal);
        int routes = 0, turns = 0, pickups = 0, stowed = 0, transfers = 0, emotions = 0, fixtures = 0, later = 0;
        int recallProbes = 0, earnedCallbacks = 0;
        int sourceHandoffs = 0, reunions = 0;
        const int probesPerKind = 16;
        var opened = package.StartReading();
        var openingChoices = StoryEngine.Available(book, opened);
        var readiness = new ImportReadiness.Survey();
        var openingScene = scenes[opened.SceneId];
        var picker = PovChoices.IsPicker(book,openingScene);
        var viewpoints = PovChoices.ForOpening(book,openingScene).ToDictionary(p=>p.Action.Id,p=>p.Person.Id,StringComparer.Ordinal);
        if (!picker) readiness.Observe(openingScene,openingChoices);
        requests.Check(opened, scenes[opened.SceneId], openingChoices, token);
        var entries = openingChoices.Where(a => a.To != null && a.To != opened.SceneId).ToArray();
        if (entries.Length == 0) throw new InvalidDataException("Playtest found no route from the opening.");
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            var state = StoryEngine.Apply(book, opened, entry.Id);
            threads.StartRoute();
            var route = new HashSet<string>();
            var comparisonsAtOpening = comparisons.Count;
            while (!scenes[state.SceneId].Ending)
            {
                token.ThrowIfCancellationRequested();
                var scene = scenes[state.SceneId];
                if (!route.Add(scene.Id)) throw Failure(scene, "the route returned to a previous scene before its ending");
                visited.Add(scene.Id);
                threads.Observe(state);
                var available = StoryEngine.Available(book, state);
                if (route.Count==1 && picker && viewpoints.GetValueOrDefault(entry.Id)==scene.ViewpointId)
                    readiness.Observe(scene,available);
                agency?.Observe(scene,state,available,token);
                histories.Observe(state,available);
                requests.Check(state, scene, available, token);

                if (pickups < probesPerKind && scene.AllowIncidentalItems && scene.IncidentalItems.Count > 0)
                {
                    // A plot item already held by a character can share a noun with an everyday object.
                    // Probe an item the engine actually offers to pick up in this state.
                    var item = scene.IncidentalItems.Select(name => IncidentalActions.ParsePickup($"pick up the {name}"))
                        .OfType<PickupIntent>().FirstOrDefault(intent => IncidentalActions.CanAttempt(book, scene, state, intent) &&
                            IncidentalActions.IsLocallyPlausible(book, scene, intent, state));
                    if (item != null)
                    {
                        var collected = IncidentalActions.PickUp(book, state, item);
                        var carried = collected.State.PersonalItems.FirstOrDefault(p => p.Name == item.Name && p.HolderId == scene.ViewpointId);
                        if (carried != null)
                        {
                            pickups++;
                            if (scene.Containers.FirstOrDefault() is { } container &&
                                IncidentalActions.ParsePickup($"put the {item.Name} in my {container}") is {Container:not null} command &&
                                IncidentalActions.CanAttempt(book,scene,collected.State,command))
                            {
                                var stored = Restore(IncidentalActions.PickUp(book, collected.State, command).State);
                                if (!stored.PersonalItems.Any(p => p.Id == carried.Id && p.Container == container && p.HolderId == scene.ViewpointId))
                                    throw Failure(scene, "the item was lost when stowed and resumed");
                                stowed++;
                            }
                        }
                    }
                }

                foreach (var action in available)
                {
                    bool handoff = transfers < probesPerKind && action.Handoff != null;
                    bool emotional = emotions < probesPerKind && action.EmotionalEffect != null;
                    bool fixture = fixtures < probesPerKind && action.Add.Any(id => facts[id].Fixture != null);
                    bool recall = recallProbes < probesPerKind && !ReadingControls.Utility(action) &&
                        action.Add.Any(id => dependencies.Contains(id));
                    if (!(handoff || emotional || fixture || recall)) continue;
                    if (recall) recallProbes++;
                    var branch = Restore(StoryEngine.Apply(book, state, action.Id));
                    if (handoff && action.Handoff is { } move)
                    {
                        if (branch.PersonalItems.Count(p => p.SourceId == move.ItemId) != 1 ||
                            !branch.PersonalItems.Any(p => p.SourceId == move.ItemId && p.HolderId == move.ToId))
                            throw Failure(scene, $"the handoff in '{action.Label}' lost the item or its recipient");
                        transfers++;
                    }
                    if (emotional)
                    {
                        if (!branch.CharacterMemories.Any(m => m.TriggerActionId == action.Id &&
                            m.CharacterId == action.EmotionalEffect!.CharacterId && m.SubjectId == scene.ViewpointId))
                            throw Failure(scene, $"'{action.Label}' did not leave the recipient's memory");
                        emotions++;
                    }
                    if (fixture)
                    {
                        if (action.Add.Where(id => facts[id].Fixture != null).Any(id => !branch.Facts.Contains(id)))
                            throw Failure(scene, $"'{action.Label}' lost its physical result");
                        fixtures++;
                    }
                    // Look for an earned response in this or a later scene on this viewpoint's route.
                    // Long-range opportunities remain counted in the edition even outside this probe window.
                    if (PlayResponse(state, branch, scene, action, 12)) later++;
                }
                var onward = Forward(scene, available) ?? throw Failure(scene, "no onward choice is available on this viewpoint's route");
                if (comparisons.Count < 64 && comparisons.Count - comparisonsAtOpening < 4 &&
                    scene.ViewpointId != FullBookCompiler.BaselineId &&
                    testedDecisions.Add(scene.Id) && available.Where(a => a.Id != onward.Id &&
                        a.To is { } next && next != scene.Id && scenes[next].ViewpointId == scene.ViewpointId &&
                        !ReadingControls.Utility(a) && scene.Actions.Any(choice => choice.Id == a.Id))
                        .OrderByDescending(a => a.Add.Any(dependencies.Contains)).FirstOrDefault() is { } other)
                {
                    var comparison = CompareChoices(book, state, onward, other, token);
                    comparisons.Add(comparison);
                    if (comparison.EarnedCallbackPlayed) earnedCallbacks++;
                }
                var previous = state;
                state = StoryEngine.Apply(book, state, onward.Id);
                if (scene.SourceHandoffs.Count > 0)
                {
                    // Track the identity across multiple transfers in the same chapter as well as a reload.
                    var expected = previous.PersonalItems.Where(p => p.SourceId != null).ToDictionary(p => p.SourceId!);
                    foreach (var source in scene.SourceHandoffs)
                    {
                        var move = source.Transfer;
                        if (previous.Facts.Contains(move.SourceEvent!) || !expected.TryGetValue(move.ItemId, out var item) ||
                            item.HolderId != move.FromId || item.Placement != null) continue;
                        expected[move.ItemId] = item with { HolderId=move.ToId };
                        sourceHandoffs++;
                    }
                    var resumed = Restore(state);
                    foreach (var item in expected.Values)
                        if (!resumed.PersonalItems.Any(p => p.Id == item.Id && p.HolderId == item.HolderId))
                            throw Failure(scene, $"the source passage left '{item.Name}' with the wrong holder");
                }
                turns++;
            }
            routes++;
        }
        return new(book.Id, book.Edition, routes, visited.Count, turns, characterScenes.Length,
            characterScenes.Count(s => s.IncidentalItems.Count > 0), characterScenes.Count(s => s.Containers.Count > 0),
            book.Scenes.SelectMany(s => s.Possessions).DistinctBy(p => p.Id).Count(), book.Arcs.Count,
            book.Facts.Count(f => f.Relationship != null), actions.Count(a => a.EmotionalEffect != null),
            draft.WorldVariations.Count, origins, pickups, stowed, transfers, emotions, fixtures, later,
            draft.Scenes.Count(s => s.RoleEnriched), draft.Scenes.Count(s => !s.RoleEnriched && s.SourceContext != null),
            draft.Cast.Sum(c => c.Phases.Count), draft.Scenes.Count(s => s.WorldPrepared), draft.Scenes.Count(s => s.SocialNotes != null),
            characterScenes.Count(s => s.People.Any(p => p.ObservesActions || p.HearsSpeech)),
            characterScenes.Count(s => CharacterDialogue.Partners(s).Any()),
            draft.Scenes.SelectMany(s => s.SocialNotes ?? []).GroupBy(note => note.Kind).ToDictionary(g => g.Key, g => g.Count()))
            { Behavior = EditionBehavior.Inspect(book), RouteReview = RouteReview.Inspect(book), Requests = requests.Report(),
                Readiness = readiness.Report(book,token),
                SourceHandoffsPlayed = sourceHandoffs, ReunionBehaviorsObserved = reunions,
                ChoiceComparisons = comparisons, EarnedCallbacksPlayed = earnedCallbacks, Agency=agency?.Report(),
                WorldFallbackScenes = draft.Scenes.Count(s => s.WorldPreparationNote?.StartsWith(WorldPreparation.SourceFallback, StringComparison.Ordinal) == true),
                PartialWorldScenes = draft.Scenes.Count(s => s.WorldPreparationNote?.StartsWith(WorldPreparation.PartialReview, StringComparison.Ordinal) == true),
                SourceScenesWithReviewedChoices = draft.Scenes.Count(s => !s.RoleEnriched && s.Choices.Any(c=>c.RecoveredFromReview)) };

        StoryAction? Forward(Scene current, IReadOnlyList<StoryAction> allowed) =>
            allowed.FirstOrDefault(a => a.To != null && a.To != current.Id && scenes[a.To].ViewpointId == current.ViewpointId);

        bool PlayResponse(Reading before, Reading branch, Scene origin, StoryAction cause, int steps)
        {
            var earned = branch.Facts.Except(before.Facts).ToHashSet();
            bool observed = false, played = false;
            for (var n = 0; n < steps && !scenes[branch.SceneId].Ending; n++)
            {
                token.ThrowIfCancellationRequested();
                var current = scenes[branch.SceneId];
                if (!observed && cause.EmotionalEffect is {} reaction &&
                    EmotionalContinuity.ObservableBehavior(book, current, branch).Contains(reaction.LaterBehavior))
                {
                    observed = true;
                    reunions++;
                }
                var choices = StoryEngine.Available(book, branch);
                var response = choices.FirstOrDefault(a => !ReadingControls.Utility(a) && a.Id != cause.Id && (a.IsEmotionalFollowup && a.Id == $"emotional-followup-{before.Revision+1}" ||
                    current.Id != origin.Id && (a.Requires.Any(earned.Contains) ||
                    cause.Handoff is {} move && a.Handoff is {} back && back.ItemId == move.ItemId && back.FromId == move.ToId)));
                if (!played && response != null)
                {
                    _ = StoryEngine.Apply(book, branch, response.Id);
                    played = true;
                }
                if (played && (observed || cause.EmotionalEffect is null)) break;
                if (Forward(current, choices) is not {} next) break;
                branch = StoryEngine.Apply(book, branch, next.Id);
            }
            return played;
        }
    }

    private static ChoiceComparison CompareChoices(BookEdition book, Reading origin, StoryAction first,
        StoryAction alternative, CancellationToken token)
    {
        var left = StoryEngine.Apply(book, origin, first.Id);
        var right = StoryEngine.Apply(book, origin, alternative.Id);
        var earned = right.Facts.Except(left.Facts).Intersect(alternative.Add).ToHashSet(StringComparer.Ordinal);
        ChoiceComparison? difference = null;
        const int horizon = 16;
        for (int step = 1; step <= horizon; step++)
        {
            token.ThrowIfCancellationRequested();
            ChoiceComparison Result(string effect) => new(origin.SceneId, first.Id, alternative.Id, step, effect);
            if (left.SceneId != right.SceneId) return difference ?? Result("different scene");
            var scene = book.FindScene(left.SceneId)!;
            if (scene.Ending) return difference ?? Result("same ending");
            var actions = StoryEngine.Available(book, left);
            var other = StoryEngine.Available(book, right);
            var available = actions.Where(a => !ReadingControls.Utility(a)).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            var decisions = other.Where(a => !ReadingControls.Utility(a)).ToArray();
            if (!available.SetEquals(decisions.Select(a => a.Id)))
                difference ??= Result("different actions");
            // A callback must be exclusive to the choice branch and consume
            // the earned fact after a reload. A changed menu alone proves less.
            if (decisions.FirstOrDefault(a => !available.Contains(a.Id) &&
                    a.Requires.Any(id => earned.Contains(id) && a.Remove.Contains(id))) is { } response)
            {
                var played = Restore(StoryEngine.Apply(book, Restore(right), response.Id));
                if (!string.IsNullOrWhiteSpace(played.Turns[^1].Passage) &&
                    !response.Requires.Any(id => earned.Contains(id) && played.Facts.Contains(id)) &&
                    !StoryEngine.Available(book, played).Any(a => a.Id == response.Id))
                {
                    if (FollowEnding(book, left, right, response, played, token) is { } endings)
                    {
                        if (!StoryEngine.Suggest(book, origin).Any(a => a.Id == alternative.Id) ||
                            !StoryEngine.Suggest(book, right).Any(a => a.Id == response.Id))
                            throw Failure(scene, "the route to an alternate ending was missing from the reader's choices");
                        return Result("different endings") with { EarnedCallbackPlayed = true, Endings = endings };
                    }
                    return (difference ?? Result("different actions")) with { EarnedCallbackPlayed = true };
                }
            }
            if (AgencyPlaytest.VisibleChange(book,scene,left,right))
                difference ??= Result("different observable conditions");
            if (step == horizon || difference != null && earned.Count == 0) break;
            var shared = actions.FirstOrDefault(a => a.To is { } next && next != scene.Id &&
                book.FindScene(next)?.ViewpointId == scene.ViewpointId);
            if (shared is null || !other.Any(a => a.Id == shared.Id)) return difference ?? Result("no common onward choice");
            left = StoryEngine.Apply(book, left, shared.Id);
            right = StoryEngine.Apply(book, right, shared.Id);
        }
        return difference ?? new(origin.SceneId, first.Id, alternative.Id, horizon, "no observed difference");
    }

    // Test both finishes from the same viewpoint. A new menu, another
    // character's ending or two scene IDs with identical prose do not count.
    private static EndingComparison? FollowEnding(BookEdition book, Reading bypass, Reading before,
        StoryAction response, Reading played, CancellationToken token)
    {
        if (response.Add.Count == 0) return null;
        var scene = book.FindScene(played.SceneId)!;
        var finish = scene.Actions.FirstOrDefault(a => a.To is { } next && book.FindScene(next)?.Ending == true &&
            a.Requires.Any(f => response.Add.Contains(f) && a.Remove.Contains(f)));
        if (finish == null) return null;
        bool Offered(Reading state) => StoryEngine.Available(book, state).Any(a => a.Id == finish.Id);
        if (Offered(bypass) || Offered(before) || !StoryEngine.Suggest(book, played).Any(a => a.Id == finish.Id))
            throw Failure(scene, "the alternate finish must become playable only after the earned response");

        var branch = Restore(StoryEngine.Apply(book, played, finish.Id));
        var alternateEnd = book.FindScene(branch.SceneId)!;
        if (!alternateEnd.Ending || alternateEnd.ViewpointId != scene.ViewpointId ||
            string.IsNullOrWhiteSpace(alternateEnd.Passage) || StoryEngine.Available(book, branch).Count != 0)
            throw Failure(scene, "the alternate finish did not resolve to a closed ending for this character");
        // The normal route may continue for several chapters after the fork.
        // Keep the walk bounded even if an author adds a cycle.
        var original = Restore(bypass);
        for (var n = 0; n <= 64; n++)
        {
            token.ThrowIfCancellationRequested();
            var current = book.FindScene(original.SceneId)!;
            if (current.Ending)
            {
                var restored = book.FindScene(Restore(original).SceneId)!;
                if (restored.Id == alternateEnd.Id || restored.Passage.Trim() == alternateEnd.Passage.Trim())
                    throw Failure(scene, "the ending does not differ from the original route");
                return new(restored.Id, alternateEnd.Id);
            }
            if (StoryEngine.Available(book, original).FirstOrDefault(a => ReadingControls.Continue(a) &&
                    a.To is { } id && book.FindScene(id)?.ViewpointId == scene.ViewpointId) is not { } forward)
                return null;
            original = StoryEngine.Apply(book, original, forward.Id);
        }
        return null;
    }

    internal static Reading Restore(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static InvalidDataException Failure(Scene scene, string message) =>
        new($"Playtest in section {scene.Chapter}, {scene.Title}: {message}.");
}

public sealed record ChoiceComparison(string Scene, string First, string Alternative, int Steps, string Effect)
{
    public bool EarnedCallbackPlayed { get; init; }
    public EndingComparison? Endings { get; init; }
}

public sealed record EndingComparison(string Original, string Alternative);
