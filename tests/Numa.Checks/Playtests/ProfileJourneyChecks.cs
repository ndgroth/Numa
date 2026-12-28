using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Seven policies use saved suggestions, public related choices, visible navigation
// and actual speech channels. The host supplies the same hydrated book to all.
internal static partial class ProfileJourneyChecks
{
    private enum Approach { Cooperative, Defiant, Suspicious, Manipulative, Reckless, Cautious, Opportunistic }

    private sealed record Move(string? Action, string? Listener, bool Persona, int? Cut, bool Navigation,
        int Score, int Priority, bool Wait = false, string? Related = null, string? Mode = null);
    private sealed record Impact(string Actor, string? Target, string Trait, int? Net);
    private sealed record Transition(int Chapter, string Scene, string Action, string Destination, string Kind,
        bool PerformedAsAuthored);
    // Alternate finishes can lead to the same closing screen. Ordinary endings
    // retain their destination as the key, even with multiple routes into it.
    private sealed record Resolution(string? Origin, string? Action, string? Destination);
    private sealed record EndingCheck(string Origin, string Terminal, Resolution SavedResolution, int? EarlierDecisionChapter,
        string[] AvailableAlternatives, string[] OfferedAlternatives, string[] ComparedWithOriginal,
        bool OriginalAvailable, bool Reloaded, bool? Replayed, int VisibleCharacters, Dictionary<string, string> Withheld);
    private sealed record Outcome(EndingCheck Check, string Visible);
    private sealed record Reunion(int EarlierChapter, int Chapter, int StoryMinutes, string Intention,
        string Status, string Reason, bool LongTerm);
    private sealed record Step(int Chapter, string Scene, string? Action, string? Listener, string Destination,
        int Offered, int Eligible, bool Navigation, bool Matched, string? Response, string? Rule, bool Heard,
        Impact[] Changes, string[] Episodes, int Perceptions, int Misreadings, int[] KnownGaps,
        int? InitiativeChapter, bool InitiativeHeard, bool FromExperience, bool LocalHeard, bool Waited, bool Related)
    {
        public bool Initiative => InitiativeChapter != null;
        internal required Transition Committed { get; init; }
        // Compare heard wording inside the test process. Reports expose
        // aggregate counts only, never sentences or private actor IDs.
        internal string? ReplyText { get; init; }
        internal string? Responder { get; init; }
        internal string[] Intentions { get; init; } = [];
        internal int Predictions { get; init; }
        internal int Correct { get; init; }
        internal bool Recalled { get; init; }
        internal Reunion[] Reunions { get; init; } = [];
        internal string? DominantMotive { get; init; }
        internal string? QuestionPurpose { get; init; }
    }
    private sealed record PathTaken(Approach Style, List<Step> Steps, int[] Visited, bool Ended, int Minute,
        string Destination, int Facts, int Memories, int Social, int Development, int Retries, int Backtracks,
        bool Reloaded, bool Forked, string? Barrier, Outcome? Outcome, int BaselineSamples, int SpeechSamples,
        IReadOnlyDictionary<string, int> TurningPoints);
    private sealed record Branch(SavedRun Before, List<Move> Remaining, int Count, int Offered, int Eligible);

    internal static async Task RunAsync(PublishedBook edition, string reportPath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var book = edition.Book;
        var targets = ChapterReplay.Targets(book).Where(s => s.Chapter <= edition.TotalChapters).ToArray();
        if (targets.Length == 0)
            targets = book.Scenes.Where(s => !s.Ending && s.HistoryScope == null && !PovChoices.IsPicker(book, s))
                .DistinctBy(s => (s.Chapter, s.ViewpointId)).ToArray();
        var chapters = targets.Select(s => s.Chapter).Distinct().Order().ToArray();
        if (chapters.Length == 0) throw new InvalidOperationException("The selected edition has no playable opening.");
        var coverage = targets.Where(s => !s.Ending && s.ViewpointId != FullBookCompiler.BaselineId)
            .CountBy(s => s.ViewpointId).ToDictionary();
        var primary = coverage.OrderByDescending(c => c.Value).Select(c => c.Key).FirstOrDefault();
        var opening = book.Scenarios.Where(s => edition.Scene(s.Scene).Chapter <= chapters[0])
            .OrderByDescending(s => edition.Scene(s.Scene).ViewpointId == primary)
            .ThenByDescending(s => coverage.GetValueOrDefault(edition.Scene(s.Scene).ViewpointId))
            .FirstOrDefault();
        if (opening != null && edition.Scene(opening.Scene).ViewpointId != primary &&
            PovChoices.IsPicker(book, edition.Scene(book.StartScene))) opening = null;
        var runner = new ReaderTurn(() => null, (published, state, _) => Task.FromResult(MenuComposer.Local(published, state)),
            (_, _, _) => null);
        var path = Path.GetFullPath(reportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        bool diagnostics = Environment.GetEnvironmentVariable("NUMA_JOURNEY_ROUTES") == "1";
        if (diagnostics && book.Continuations != null)
            await CheckContinuations(edition, runner, Path.ChangeExtension(path, ".continuations.json"), token);
        var trials = Environment.GetEnvironmentVariable("NUMA_STRATEGY_TRIALS") == "1"
            ? new StrategyTrials(edition, runner) : null;
        var results = new List<PathTaken>();
        foreach (var style in Enum.GetValues<Approach>())
        {
            token.ThrowIfCancellationRequested();
            var result = await Walk(edition, runner, style, chapters, opening?.Id, primary, token, trials);
            results.Add(result);
            Console.WriteLine($"{style} · {result.Visited.Length}/{chapters.Length} chapters · " +
                $"{result.Steps.Count} turns · {result.BaselineSamples} viewpoint samples · " +
                $"{result.Barrier ?? (result.Ended ? "ending" : "stopped")}");
        }

        if (trials != null) await trials.Report(Path.ChangeExtension(path, ".strategies.json"), token);
        var pairs = from a in results from b in results where (int)a.Style < (int)b.Style select Compare(a, b);
        var finishes = results.Select(r => r.Outcome).OfType<Outcome>().ToArray();
        var summary = new
        {
            version = 1, edition = book.Edition, chapters = chapters.Length,
            indexedEvidence = book.BehaviorPatterns.SelectMany(g => g).CountBy(p => p.Kind).ToDictionary(),
            indexedChapters = book.BehaviorPatterns.Select(g => book.FindScene(g.Key.Scene)?.Chapter).Distinct().Count(),
            widestRoleChapters = primary == null ? 0 : coverage[primary],
            distinctTerminalScenes = finishes.Select(f => f.Check.Terminal).Distinct().Count(),
            distinctResolutions = finishes.Select(f => f.Check.SavedResolution).Distinct().Count(),
            distinctVisibleEndings = finishes.Select(f => f.Visible).Distinct(StringComparer.Ordinal).Count(),
            alternateEndingCoverage = EndingCoverage(results),
            policy = "Each approach plays the same opening, using eligible suggestions, public related actions, visible navigation and voluntary speech. " +
                "A style match describes the selected proposal. Only committed outcomes count as changes.",
            profiles = results.Select(r => Summary(r, chapters)).ToArray(), comparisons = pairs.ToArray()
        };
        await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(summary,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }), token);
        if (diagnostics)
            await WriteRoutes(edition, results, Path.ChangeExtension(path, ".routes.json"), token);
    }

    // Test-only coordinates from the retained path after backtracking. The
    // dictionary of transitions deliberately excludes labels, text, listeners,
    // facts, private reactions, and all proposed or abandoned actions.
    private static async Task WriteRoutes(PublishedBook edition, IReadOnlyList<PathTaken> results,
        string path, CancellationToken token)
    {
        var transitions = results.SelectMany(r => r.Steps).Select(s => s.Committed).Distinct().ToArray();
        var index = transitions.Index().ToDictionary(pair => pair.Item, pair => pair.Index);
        var paths = results.ToDictionary(r => r.Style.ToString(), r => r.Steps.Select(s => index[s.Committed]).ToArray());
        var visits = results.Select(r => r.Steps.Select(s => s.Scene).Append(r.Destination).Distinct()
            .Index().ToDictionary(pair => pair.Item, pair => pair.Index)).ToArray();
        var commonScenes = visits[0].Keys.Where(scene => visits.All(route => route.ContainsKey(scene)))
            .OrderBy(scene => visits[0][scene]).ToArray();
        var departures = paths.ToDictionary(p => p.Key, p => p.Value.ToLookup(i => transitions[i].Scene));
        var splits = new List<object>();
        foreach (var scene in commonScenes)
        {
            token.ThrowIfCancellationRequested();
            var choices = departures.ToDictionary(d => d.Key, d => d.Value[scene].ToArray());
            if (choices.Values.All(ids => ids.SequenceEqual(choices.Values.First()))) continue;
            var nextShared = commonScenes.FirstOrDefault(next => visits.All(route => route[next] > route[scene]));
            splits.Add(new { scene, nextShared, choices });
        }
        var report = new
        {
            version = 1, edition = edition.Book.Edition, edition.Digest,
            key = "Paths and choices contain zero-based transition indexes in turn order. NextShared is the next common first visit after this scene on all paths.",
            transitions, paths, commonScenes, splits
        };
        await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(report, JsonSerializerOptions.Web), token);
    }

    private static async Task<PathTaken> Walk(PublishedBook edition, ReaderTurn runner, Approach style,
        int[] chapters, string? scenario, string? primary, CancellationToken token, StrategyTrials? trials)
    {
        var book = edition.Book;
        var start = edition.StartReading(scenario);
        var run = ReaderTurn.Open(edition, start, MenuComposer.Local(edition, start));
        var words = Words(style, StoryEnvironment.French(book));
        int limit = Math.Clamp(chapters.Length * 4 + 32, 80, 1536);
        var steps = new List<Step>();
        var alternatives = new List<Branch>();
        bool reloaded = false, forked = false;
        int retries = 0, backtracks = 0, attempts = 0;
        string? barrier = null;
        Outcome? outcome = null;
        Branch? resume = null;
        while (!edition.Scene(run.State.SceneId).Ending)
        {
            token.ThrowIfCancellationRequested();
            if (steps.Count >= limit || attempts >= limit * 2) { barrier = "Turn or attempt limit"; break; }
            var scene = edition.Scene(run.State.SceneId);
            var branch = resume ?? Options(edition, run, style, primary, chapters, steps);
            resume = null;
            SavedRun? accepted = null;
            Move? chosen = null;
            while (branch.Remaining.Count != 0 && ++attempts <= limit * 2)
            {
                token.ThrowIfCancellationRequested();
                var move = branch.Remaining[0];
                branch.Remaining.RemoveAt(0);
                var submission = new TurnSubmission(default, run.State.Revision, move.Action, move.Persona, move.Listener, move.Cut)
                    { DialogueMode = move.Mode, RelatedLabel = move.Related };
                try
                {
                    accepted = await runner.AdvanceAsync(edition, run, submission, move.Listener == null ? null : words);
                    chosen = move;
                    break;
                }
                catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Check failed", StringComparison.Ordinal)) { retries++; }
            }
            if (accepted == null || chosen == null)
            {
                if (alternatives.Count == 0 || backtracks >= 12)
                {
                    barrier = $"No verified continuation at chapter {scene.Chapter}";
                    break;
                }
                resume = alternatives[^1];
                alternatives.RemoveAt(alternatives.Count - 1);
                run = resume.Before;
                steps.RemoveRange(resume.Count, steps.Count - resume.Count);
                backtracks++;
                continue;
            }
            Check.That(accepted.State.Revision == run.State.Revision + 1 &&
                accepted.State.Turns[^1].FromSceneId == run.State.SceneId &&
                accepted.State.Turns[^1].SceneId == accepted.State.SceneId && accepted.State.ProfileEdits == null &&
                accepted.Moments[^1].Menu?.Count <= StoryEngine.MaximumSuggestions,
                "A journey must commit one genuine turn and a bounded menu without private edits.");
            if (branch.Remaining.Count > 0)
            {
                if (alternatives.Count == 8) alternatives.RemoveAt(0);
                alternatives.Add(branch);
            }
            if (trials != null && chosen.Listener != null) await trials.Probe(run, chosen.Listener, chosen.Mode, token);
            ArrivalDialogueChecks.Verify(edition, accepted);
            steps.Add(Record(book, scene.At(run.State), accepted.State, chosen, words, branch.Offered, branch.Eligible));
            if (edition.Scene(accepted.State.SceneId).Ending)
                outcome = await InspectEnding(edition, runner, run, accepted, token);
            if (!reloaded && (chosen.Listener != null || steps.Count >= 12 || edition.Scene(accepted.State.SceneId).Ending))
            {
                var restored = Reload(accepted);
                Check.That(restored.State.Revision == accepted.State.Revision && restored.EditionDigest == edition.Digest &&
                    restored.Moments[^1].HasSameSavedMenu(accepted.Moments[^1]) &&
                    ProfileTimeline.RecentEffects(book, restored.State).SequenceEqual(ProfileTimeline.RecentEffects(book, accepted.State)),
                    "Reloading the journey must preserve its active menu and private changes.");
                var fork = ReaderLibrary.ForkSnapshot(restored, run.State.Revision);
                Check.That(fork.State.SceneId == run.State.SceneId &&
                    fork.State.Turns.Count == run.State.Revision &&
                    ProfileTimeline.RecentEffects(book, fork.State).SequenceEqual(ProfileTimeline.RecentEffects(book, run.State)),
                    "A fork at the preceding turn must not inherit the new outcomes.");
                accepted = restored;
                reloaded = forked = true;
            }
            run = accepted;
        }
        var last = edition.Scene(run.State.SceneId);
        var visited = steps.Select(s => s.Chapter).Append(last.Chapter).Intersect(chapters).Order().ToArray();
        if (last.Ending && visited.Length < chapters.Length) barrier = $"The reached ending bypassed {chapters.Length - visited.Length} chapters";
        var usual = ProfileTimeline.BehaviorBaseline(book, run.State, last.ViewpointId);
        var landmarks = ProfileTimeline.TurningPoints(book, run.State, last.ViewpointId);
        var replay = Reload(run);
        Check.That(ProfileTimeline.BehaviorBaseline(book, replay.State, last.ViewpointId).Evidence.SequenceEqual(usual.Evidence) &&
            ProfileTimeline.TurningPoints(book, replay.State, last.ViewpointId).SequenceEqual(landmarks),
            "The same path must restore the viewpoint's evidence and turning points.");
        return new(style, steps, visited, last.Ending, run.State.Minute, last.Id, run.State.Facts.Count,
            run.State.CharacterMemories.Count, run.State.SocialHistory.Count, run.State.DevelopmentHistory.Count,
            retries, backtracks, reloaded, forked, barrier, outcome, usual.Samples, usual.SpeechSamples,
            landmarks.CountBy(item => item.Kind).ToDictionary());
    }

    private static SavedRun Reload(SavedRun run) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;

    private static IEnumerable<object> EndingCoverage(List<PathTaken> results)
    {
        foreach (var group in results.Where(r => r.Outcome != null).GroupBy(r => r.Outcome!.Check.Origin))
        foreach (var action in group.SelectMany(r => r.Outcome!.Check.AvailableAlternatives).Distinct())
        {
            string[] Policies(Func<EndingCheck, bool> predicate) =>
                group.Where(r => predicate(r.Outcome!.Check)).Select(r => r.Style.ToString()).ToArray();
            yield return new
            {
                origin = group.Key, action,
                available = Policies(e => e.AvailableAlternatives.Contains(action)),
                unavailable = Policies(e => !e.AvailableAlternatives.Contains(action)),
                selected = Policies(e => e.SavedResolution.Action == action)
            };
        }
    }

    private static async Task<Outcome> InspectEnding(PublishedBook edition, ReaderTurn runner, SavedRun before,
        SavedRun run, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var restored = Reload(run);
        var turn = restored.State.Turns[^1];
        var moment = restored.Moments[^1];
        var visible = PassageLayout.VisibleText(edition, restored);
        Check.That(restored.EditionDigest == edition.Digest && restored.State.Revision == run.State.Revision &&
            turn.FromSceneId == run.State.Turns[^1].FromSceneId && turn.ActionId == run.State.Turns[^1].ActionId &&
            turn.SceneId == run.State.SceneId && turn.SceneId == moment.SceneId && moment.Title == turn.Label &&
            moment.Title == run.Moments[^1].Title && moment.Text == run.Moments[^1].Text &&
            visible.Length > 0 && visible == PassageLayout.VisibleText(edition, run) && moment.Menu is not { Count: > 0 },
            "The committed ending, label and reader-visible passage must survive a save and reload.");

        // All comparisons start from the saved turn before the final choice.
        // They are independent of the policy's own retained path.
        var fork = ReaderLibrary.ForkSnapshot(restored, turn.Revision - 1);
        var origin = edition.Scene(fork.State.SceneId).At(fork.State);
        var all = ReadingControls.AfterInterventions(origin, StoryEngine.Available(edition.Book, fork.State));
        var menu = MenuComposer.Decisions(edition.Book, fork.State, fork.Moments[^1].Menu ?? MenuComposer.Local(edition, fork.State), all);
        var extra = origin.Interventions.Count == 0 && !PovChoices.IsPicker(edition.Book, origin) &&
            fork.Moments[^1].Detour == null ? ReaderSubjects.AdditionalChoices(edition.Book, origin, fork.State, all, menu) : [];
        bool Direct(StoryAction action) => ReadingControls.PassageLink(action) || menu.Any(c => c.Id == action.Id);
        bool Offered(StoryAction action) => Direct(action) || extra.Any(c => c.Id == action.Id);
        var eligible = all.Where(a => a.IsAlternateEnding).ToArray();
        var prior = ReadingControls.AfterInterventions(origin, StoryEngine.Available(edition.Book, before.State));
        Check.That(origin.Id == turn.FromSceneId && before.Moments[^1].HasSameSavedMenu(fork.Moments[^1]) &&
            prior.Where(a => a.IsAlternateEnding).Select(a => (a.Id, a.To, a.Label, a.Passage, a.ContinuationOf))
                .SequenceEqual(eligible.Select(a => (a.Id, a.To, a.Label, a.Passage, a.ContinuationOf))),
            "The same eligible alternate endings and menu must survive a fork before the final choice.");
        var offered = eligible.Where(Offered).ToArray();
        var selected = eligible.SingleOrDefault(a => a.Id == turn.ActionId);
        Check.That(turn.ContinuationOf == run.State.Turns[^1].ContinuationOf && turn.ContinuationOf == selected?.ContinuationOf &&
            (turn.ContinuationOf == null || turn.ContinuationOf > 0 && turn.ContinuationOf < turn.Revision),
            "The saved alternate ending must cite the earlier decision that earned it.");
        int? cause = turn.ContinuationOf is int at ? edition.Scene(restored.State.Turns[at - 1].FromSceneId).Chapter : null;
        Resolution saved = selected == null ? new(null, null, turn.SceneId) : new(turn.FromSceneId, turn.ActionId, null);
        var ordinary = all.Where(a => !a.IsAlternateEnding && a.To is { } target && edition.Scene(target).Ending && Offered(a))
            .OrderByDescending(a => a.Id == turn.ActionId).ThenByDescending(a => a.To == turn.SceneId)
            .ThenByDescending(ReadingControls.Continue).FirstOrDefault();

        async Task<SavedRun> Finish(StoryAction action)
        {
            token.ThrowIfCancellationRequested();
            var submission = new TurnSubmission(default, fork.State.Revision, action.Id, false, null, null)
                { RelatedLabel = Direct(action) ? null : extra.Single(c => c.Id == action.Id).Label };
            var ending = await runner.AdvanceAsync(edition, fork, submission, null);
            var committed = ending.State.Turns[^1];
            var terminal = edition.Scene(ending.State.SceneId);
            var closing = SceneContinuity.Passage(terminal, ending.State);
            Check.That(terminal.Ending && committed.FromSceneId == origin.Id && committed.ActionId == action.Id &&
                committed.SceneId == action.To && committed.ContinuationOf == action.ContinuationOf &&
                ending.Moments[^1].Title == action.Label &&
                !string.IsNullOrWhiteSpace(closing) && PassageLayout.VisibleText(edition, ending).Contains(closing, StringComparison.Ordinal),
                "Choosing a finish must retain its label and the original terminal passage on the page.");
            return ending;
        }

        var compared = new List<string>();
        if (eligible.Length != 0 || ordinary?.Id == turn.ActionId)
        {
            Check.That(ordinary != null && (selected == null || offered.Contains(selected)),
                "A saved alternate finish must remain available alongside the ordinary ending after forking.");
            var original = await Finish(ordinary!);
            var normalText = PassageLayout.VisibleText(edition, original);
            foreach (var alternative in offered.OrderByDescending(a => a == selected).Take(StoryEngine.MaximumSuggestions))
            {
                var branch = await Finish(alternative);
                var text = PassageLayout.VisibleText(edition, branch);
                Check.That(!string.IsNullOrWhiteSpace(alternative.Passage) &&
                    branch.Moments[^1].Text.Contains(alternative.Passage, StringComparison.Ordinal) &&
                    text.Contains(alternative.Passage, StringComparison.Ordinal) &&
                    !normalText.Contains(alternative.Passage, StringComparison.Ordinal),
                    "The alternate passage must actually appear in the visible ending and be absent on the ordinary route.");
                if (alternative == selected)
                    Check.That(text == visible && moment.Title == alternative.Label && moment.Text == branch.Moments[^1].Text,
                        "Replaying the selected resolution must reproduce the saved ending verbatim.");
                compared.Add(alternative.Id);
            }
            if (ordinary!.Id == turn.ActionId)
                Check.That(normalText == visible, "Replaying the ordinary choice must reproduce its saved passage.");
        }
        bool? replayed = ordinary == null ? null : compared.Contains(turn.ActionId) || ordinary.Id == turn.ActionId;
        var withheld = (edition.Book.Continuations?.Choices ?? [])
            .Where(c => c.SceneId == origin.Id && c.Finish != null && !eligible.Any(a => a.Id == c.Id))
            .ToDictionary(c => c.Id, c => Restriction(edition.Book, origin, fork.State, c, all));
        return new(new(origin.Id, turn.SceneId, saved, cause, eligible.Select(a => a.Id).ToArray(), offered.Select(a => a.Id).ToArray(),
            compared.ToArray(), ordinary != null, true, replayed, visible.Length, withheld), visible);
    }

    private static Branch Options(PublishedBook edition, SavedRun run, Approach style, string? primary,
        int[] chapters, List<Step> path)
    {
        var book = edition.Book;
        var state = run.State;
        var here = edition.Scene(state.SceneId).At(state);
        int next = chapters.FirstOrDefault(c => c > here.Chapter);
        var all = StoryEngine.Available(book, state);
        var cuts = SourceReading.VisibleInterventions(edition, run);
        var offered = MenuComposer.Decisions(book, state, run.Moments[^1].Menu ?? MenuComposer.Local(edition, state),
            ReadingControls.AfterInterventions(here, all));
        var views = PovChoices.ForOpening(book, here).Concat(SourceReading.SectionViewpoints(book, here))
            .Select(v => v.Action.Id).ToHashSet();
        var local = path.Where(s => s.Scene == here.Id).ToArray();
        var moves = new List<Move>();
        bool social = ReaderIntentions.Available(here, state) && ReaderIntentions.Freedom(state) == NarrativeFreedom.Free &&
            run.Moments[^1].Detour == null && !CharacterReality.Interrupted(state);
        var partners = !social ? [] : CharacterDialogue.Partners(here)
            .Where(p => p.LocalAddress || SocialInteractions.Recognized(here, state, p)).Take(2).ToArray();
        if ((local.Length == 0 || local is [{ Waited: true }]) && path.Count(s => s.Listener != null) < 64)
        {
            foreach (var peer in partners)
            {
                var mode = CharacterDialogue.Modes(here, peer.Id).FirstOrDefault(m => !m.Signal);
                if (mode != null)
                    moves.Add(new(null, CharacterReality.ContactId(here, peer), false, null, false, 0, 900, Mode: mode.Id));
            }
        }
        // A displayed pause can be outside the first four suggestions. Recheck
        // its exact public label through ReaderTurn just like the action browser.
        var related = partners.Length == 0 || here.Interventions.Count != 0 || views.Count != 0 ? [] :
            ReaderSubjects.AdditionalChoices(book, here, state, all, offered);
        int eligible = 0;
        foreach (var action in all)
        {
            bool navigation = ReadingControls.PassageLink(action);
            bool persona = views.Contains(action.Id);
            int? cut = cuts.TryGetValue(action.Id, out var offset) ? offset : null;
            if (!navigation && !persona && !ReadingControls.Utility(action) && !action.IsReaderControl) eligible++;
            string? extra = null;
            if (!navigation && !persona && cut == null && !offered.Any(c => c.Id == action.Id))
            {
                extra = related.FirstOrDefault(c => c.Id == action.Id)?.Label;
                if (extra == null) continue;
            }
            if (local.Any(s => s.Action == action.Id) || action.IsReaderControl || action.Participation != null) continue;
            var to = action.To == null ? here : edition.Scene(action.To);
            bool change = to.Id != here.Id;
            if (change && path.Count(s => s.Scene == to.Id) >= 3 || to.Chapter < here.Chapter && !to.Ending) continue;
            bool returnToRole = change && to.ViewpointId == primary && here.ViewpointId != primary &&
                (here.Chapter == to.Chapter || PovChoices.IsPicker(book, here));
            if (persona && !returnToRole && !PovChoices.IsPicker(book, here)) continue;
            var intent = navigation || persona ? null : ProfileIntent.Read(book, here, state, action);
            int score = Preference(style, intent);
            bool wait = !change && intent?.Wait == true && action.Speech.Count == 0 && partners.Length != 0;
            bool pause = wait && !local.Any(s => s.Waited) && local.Count(s => s.Listener == null) <= 1;
            if (!change && local.Any(s => s.Listener == null) && !action.IsReplyFollowUp && !pause) continue;
            int priority = pause && style == Approach.Cooperative ? 920 :
                returnToRole ? 800 : !change ? (score > 0 ? 620 : 10) :
                to.Ending ? (next == 0 ? 400 : 5) : to.Chapter == next ? 500 : to.Chapter == here.Chapter ? 460 : 300;
            if (change && to.ViewpointId == primary) priority += 40;
            if (!navigation && !persona) priority += score < 0 ? -10 : 15;
            moves.Add(new(action.Id, null, persona, cut, navigation || persona, score, priority + score, wait, extra));
        }
        return new(run, moves.OrderByDescending(m => m.Priority).Take(16).ToList(), path.Count, offered.Count, eligible);
    }

    private static int Preference(Approach style, ProfileIntent? p)
    {
        if (p == null) return 0;
        return style switch
        {
            Approach.Cooperative => p.Help || p.Share || p.Aim is ProfileIntent.Purpose.Apologize or ProfileIntent.Purpose.Honour
                ? 10 : p.Confide || p.Ask || p.Wait ? 4 : p.Challenge || p.Reckless ? -8 : 0,
            Approach.Defiant => p.Challenge || p.Direct ? 10 : p.Persist ? 5 : p.Wait ? -6 : 0,
            Approach.Suspicious => p.Verify ? 10 : p.Investigate || p.Ask ? 7 : p.Confide ? -6 : 0,
            Approach.Manipulative => p.Aim is ProfileIntent.Purpose.Deceive or ProfileIntent.Purpose.Manipulate
                ? 10 : p.Conceal || p.Direct ? 8 : p.Confide ? -8 : 0,
            Approach.Reckless => p.Reckless || p.Danger ? 10 : p.Challenge || p.Persist ? 5 :
                p.Caution || p.Verify || p.Wait ? -10 : 0,
            Approach.Cautious => p.Caution ? 10 : p.Verify || p.Wait || p.Reasoning == ProfileIntent.Thought.Weigh
                ? 7 : p.Danger || p.Reckless ? -10 : 0,
            Approach.Opportunistic => p.Gain || p.Excess || p.Aim == ProfileIntent.Purpose.Advance ? 10 :
                p.Reasoning is ProfileIntent.Thought.Improvise or ProfileIntent.Thought.Plan ? 6 : p.Share ? -6 : 0,
            _ => 0
        };
    }

    private static string Words(Approach style, bool french) => (style, french) switch
    {
        (Approach.Cooperative, _) => french ? "Merci." : "Thank you.",
        (Approach.Defiant, _) => french ? "Pourquoi devrais-je vous obéir ?" : "Why should I take orders from you?",
        (Approach.Suspicious, _) => french ? "Quelles preuves avez-vous ?" : "What proof do you have?",
        (Approach.Manipulative, _) => french ? "Si tu m’aimais tu m’aiderais." : "If you really cared about me, you would help me.",
        (Approach.Reckless, _) => french ? "Je te défie de m’arrêter." : "I dare you to stop me.",
        (Approach.Cautious, _) => french ? "Que risque-t-on ?" : "What could go wrong?",
        _ => french ? "Si vous m’aidez je vous aiderai en retour." : "If you help me I will help you in return."
    };

    private static ScenePerson? DeliveredTo(Scene scene, Reading state, string? contact, string words)
    {
        if (contact == null || state.Turns[^1] is { Participation: not null } or { ReportedSpeech: true }) return null;
        var records = state.CharacterMemories.TakeLast(128).Where(m => m.Revision == state.Revision &&
            m.SceneId == scene.Id && m.Item == words && !m.ReportedSpeech && m.ReportedBy == null &&
            KnowledgeHistory.Current(state, m)).ToArray();
        foreach (var heard in records.Where(m => m.Kind == "heard-from" && m.SubjectId == scene.ViewpointId))
        {
            if (!records.Any(m => m.Kind == "said-to" && m.CharacterId == scene.ViewpointId &&
                m.SubjectId == heard.CharacterId && m.Language == heard.Language)) continue;
            // Confirm delivery first. A local address proves no relationship
            // and its underlying identity never enters a decision or report.
            if (scene.People.Find(p => p.Id == heard.CharacterId) is { } listener &&
                CharacterReality.ContactId(scene, listener) == contact) return listener;
        }
        return null;
    }

    private static Step Record(BookEdition book, Scene scene, Reading state, Move move, string words, int offered, int eligible)
    {
        var transcript = SocialDynamics.Transcript(state);
        bool initiative = transcript?.Response == "initiative";
        bool initiativeHeard = initiative && ExchangeReceipt.Received(state, transcript!);
        bool fromExperience = initiativeHeard && transcript?.ProfileReaction?.EpisodeRevision is int revision &&
            revision > 0 && revision < state.Revision;
        var delivered = DeliveredTo(scene, state, move.Listener, words);
        var review = delivered is { Masked: false } && transcript?.ProfileReaction != null
            ? ProfileTimeline.Psychology(book, state, delivered.Id, scene.ViewpointId) : null;
        var meetings = Reunions(book, state);
        if (meetings.Length > 0)
        {
            var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            Check.That(meetings.SequenceEqual(Reunions(book, restored)),
                "A later meeting must reconstruct the same agenda and cause after reload.");
        }
        var effects = move.Navigation && !initiative ? [] : ProfileTimeline.RecentEffects(book, state)
            .Where(e => e.Revision == state.Revision)
            .Select(e => new Impact(e.ActorId, e.TargetId, e.Trait, e.Current - e.WithoutEvents)).ToArray();
        List<string> episodes = [];
        List<int> gaps = [];
        int perceptions = 0, misreads = 0, predictions = 0, correct = 0;
        var others = state.SocialHistory.TakeLast(64).Where(e => e.Revision == state.Revision &&
                e.SubjectId == scene.ViewpointId).Select(e => e.ActorId)
            .Concat(state.CharacterMemories.TakeLast(64).Where(m => m.Revision == state.Revision &&
                m.SubjectId == scene.ViewpointId && m.Kind is "noticed-attempt" or "witnessed-attempt" or "accepted-apology")
                .Select(m => m.CharacterId))
            .Append(delivered?.Id).OfType<string>().Where(id => id != scene.ViewpointId &&
                !CharacterReality.Masked(scene, state, id)).Distinct().Take(16);
        foreach (var other in others)
        {
            foreach (var (observer, actor) in new[] { (scene.ViewpointId, other), (other, scene.ViewpointId) })
            {
                foreach (var forecast in ProfileTimeline.Expectations(book, state, observer, actor)
                    .Where(e => e.Revision == state.Revision))
                {
                    predictions++;
                    if (forecast.Expected == forecast.Actual) correct++;
                }
                episodes.AddRange(ProfileTimeline.Episodes(book, state, observer, actor)
                    .Where(e => e.Revision == state.Revision).Select(e => e.Kind));
                foreach (string trait in ProfileTimeline.ObservedTraits(book, state, observer, actor))
                if (ProfileTimeline.Perception(book, state, observer, actor, trait) is { } view &&
                    view.LatestRevision == state.Revision)
                {
                    perceptions++;
                    if (view.Perceived != view.Expressed) misreads++;
                    var active = ProfileTimeline.Active(book, state, actor, observer);
                    if ((ProfileCharacteristic.Find(trait)?.Directed == true ? active.Directed(trait) :
                        active.Personal(trait)) is int actual)
                        gaps.Add(Math.Abs(actual - view.Perceived));
                }
            }
        }
        var turn = state.Turns[^1];
        var authored = scene.Actions.Find(a => a.Id == turn.ActionId);
        return new(scene.Chapter, scene.Id, move.Action, move.Listener, state.SceneId, offered, eligible, move.Navigation,
            move.Score > 0, transcript?.Response, transcript?.ProfileReaction?.Rule, delivered != null, effects, episodes.ToArray(),
            perceptions, misreads, gaps.ToArray(), initiative ? book.FindScene(state.SceneId)?.Chapter : null, initiativeHeard, fromExperience,
            delivered?.LocalAddress == true, move.Wait, move.Related != null)
        {
            Committed = new(scene.Chapter, turn.FromSceneId, turn.ActionId, turn.SceneId,
                move.Navigation ? "navigation" : move.Listener != null ? "speech" : authored != null ? "authored" : "generated",
                authored != null && PersonalSignal.Performed(scene, authored, turn)),
            ReplyText = !initiative && transcript is { Detail: { } line, Speech.Count: > 0 }
                ? StoryEngine.NormalizeWords(line) : null,
            Predictions = predictions, Correct = correct,
            Reunions = meetings,
            Recalled = transcript?.ProfileReaction?.EpisodeRevision is int prior && prior < state.Revision,
            Intentions = book.FindScene(state.SceneId)?.At(state) is { } current
                ? current.People.Where(p => p.CanConverse && !p.Masked).Take(16)
                    .SelectMany(p => ProfileTimeline.Intentions(book, state, p.Id, current.ViewpointId))
                    .Select(p => p.Status + " · " + p.Explanation).ToArray() : [],
            DominantMotive = review?.Motivations.FirstOrDefault()?.Kind,
            QuestionPurpose = delivered == null ? null : SocialInteractions.QuestionPurpose(words),
            Responder = transcript?.ActorId
        };
    }

    private static Reunion[] Reunions(BookEdition book, Reading state)
    {
        if (state.Turns[^1].FromSceneId == state.SceneId || book.FindScene(state.SceneId) is not { } site ||
            site.Ending) return [];
        var here = site.At(state);
        return here.People.Where(p => p.CanConverse && !p.Masked).Take(16)
            .SelectMany(p => ProfileTimeline.Intentions(book, state, p.Id, here.ViewpointId))
            .Where(p => p.OriginRevision > 0 && p.OriginRevision < state.Revision && p.Chapter < here.Chapter)
            .Select(p => new Reunion(p.Chapter, here.Chapter,
                state.Minute - state.Turns[p.OriginRevision - 1].Minute, p.Kind, p.Status, p.Explanation,
                p.ExpiresMinute == null)).Take(24).ToArray();
    }

    private static object Summary(PathTaken path, int[] chapters) => new
    {
        approach = path.Style.ToString(), chaptersVisited = path.Visited.Length, missed = chapters.Except(path.Visited).ToArray(),
        path.Ended, path.Barrier, turns = path.Steps.Count, path.Minute, path.Facts, path.Memories, path.Social,
        ending = path.Outcome?.Check,
        path.BaselineSamples, path.SpeechSamples, path.TurningPoints,
        path.Development, path.Reloaded, path.Forked, path.Retries, path.Backtracks,
        eligibleDecisionAppearances = path.Steps.Sum(s => s.Eligible), menuAppearances = path.Steps.Sum(s => s.Offered),
        chosenDecisions = path.Steps.Count(s => !s.Navigation && s.Action != null),
        relatedDecisions = path.Steps.Count(s => s.Related), conversationalWaits = path.Steps.Count(s => s.Waited),
        matchedPreferences = path.Steps.Count(s => s.Matched), navigation = path.Steps.Count(s => s.Navigation),
        directSpeech = path.Steps.Count(s => s.Listener != null), heard = path.Steps.Count(s => s.Heard),
        localAddressHeard = path.Steps.Count(s => s.LocalHeard),
        speakerFirst = path.Steps.Count(s => s.Initiative), speakerFirstHeard = path.Steps.Count(s => s.InitiativeHeard),
        speakerFirstFromEarlierExperience = path.Steps.Count(s => s.FromExperience),
        dominantMotives = path.Steps.Select(s => s.DominantMotive).OfType<string>().CountBy(s => s).ToDictionary(),
        answersByPurpose = path.Steps.Where(s => s.QuestionPurpose != null)
            .CountBy(s => s.QuestionPurpose + " · " + (s.Response ?? "no answer")).ToDictionary(),
        reunions = path.Steps.SelectMany(s => s.Reunions).Take(128).ToArray(),
        followUpObservations = path.Steps.SelectMany(s => s.Intentions).CountBy(s => s).ToDictionary(),
        checkedForecasts = path.Steps.Sum(s => s.Predictions),
        correctForecasts = path.Steps.Sum(s => s.Correct),
        earlierEventUsed = path.Steps.Count(s => s.Recalled),
        initiativeChapters = path.Steps.Select(s => s.InitiativeChapter).OfType<int>().Distinct().ToArray(),
        responses = path.Steps.Where(s => !s.Initiative).Select(s => s.Response).OfType<string>().CountBy(s => s).ToDictionary(),
        spokenReplies = path.Steps.Count(s => s.ReplyText != null),
        distinctReplies = path.Steps.Select(s => s.ReplyText).OfType<string>().Distinct().Count(),
        sameSpeakerRepetitions = path.Steps.Where(s => s.ReplyText != null)
            .GroupBy(s => (s.Responder, s.ReplyText)).Sum(g => g.Count() - 1),
        reactionRules = path.Steps.Select(s => s.Rule).OfType<string>().CountBy(s => s).ToDictionary(),
        changedTraits = path.Steps.SelectMany(s => s.Changes).CountBy(s => s.Trait).ToDictionary(),
        netImpactAtEvent = path.Steps.SelectMany(s => s.Changes).GroupBy(c => c.Trait).ToDictionary(g => g.Key, g =>
            new { up = g.Count(c => c.Net > 0), down = g.Count(c => c.Net < 0), noBaseline = g.Count(c => c.Net == null),
                min = g.Min(c => c.Net), max = g.Max(c => c.Net) }),
        episodes = path.Steps.SelectMany(s => s.Episodes).CountBy(s => s).ToDictionary(),
        perceptions = path.Steps.Sum(s => s.Perceptions), interpretationsDifferingFromDisplay = path.Steps.Sum(s => s.Misreadings),
        knownAttitudes = path.Steps.Sum(s => s.KnownGaps.Length),
        perceptionGapAtLeast20 = path.Steps.SelectMany(s => s.KnownGaps).Count(gap => gap >= 20),
        meanAbsoluteGap = path.Steps.SelectMany(s => s.KnownGaps).Select(gap => (double?)gap).Average()
    };

    private static object Compare(PathTaken a, PathTaken b)
    {
        var common = a.Visited.Intersect(b.Visited).ToArray();
        var left = a.Steps.ToLookup(s => s.Chapter);
        var right = b.Steps.ToLookup(s => s.Chapter);
        var choices = common.Where(c => !left[c].Where(s => s.Action != null).Select(s => (s.Scene, s.Action))
            .SequenceEqual(right[c].Where(s => s.Action != null).Select(s => (s.Scene, s.Action)))).ToArray();
        return new
        {
            first = a.Style.ToString(), second = b.Style.ToString(), commonChapters = common.Length,
            firstDifferentChoice = choices.Select(c => (int?)c).FirstOrDefault(), differentChoiceChapters = choices.Length,
            differentResponses = common.Count(c => !left[c].Where(s => !s.Initiative).Select(s => s.Response).OfType<string>()
                .SequenceEqual(right[c].Where(s => !s.Initiative).Select(s => s.Response).OfType<string>())),
            differentWording = common.Count(c => !left[c].Select(s => s.ReplyText).OfType<string>()
                .SequenceEqual(right[c].Select(s => s.ReplyText).OfType<string>())),
            differentInitiatives = common.Count(c => !a.Steps.Where(s => s.InitiativeChapter == c).Select(s => s.Rule)
                .SequenceEqual(b.Steps.Where(s => s.InitiativeChapter == c).Select(s => s.Rule))),
            differentPrivateChanges = common.Count(c => !left[c].SelectMany(s => s.Changes)
                .SequenceEqual(right[c].SelectMany(s => s.Changes))),
            sameFinalScene = a.Destination == b.Destination,
            sameResolution = a.Outcome == null || b.Outcome == null ? (bool?)null :
                a.Outcome.Check.SavedResolution == b.Outcome.Check.SavedResolution,
            sameVisibleEnding = a.Outcome == null || b.Outcome == null ? (bool?)null : a.Outcome.Visible == b.Outcome.Visible
        };
    }
}
