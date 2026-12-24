using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Keep the editorial diagnosis separate from the manuscript and all reader-facing text.
public sealed record ThreadPlaytestReport(int Version, int ProposedConnections, int UnboundConnections,
    int CompiledPaths, IReadOnlyList<ThreadTrial> Trials);

public sealed record ThreadTrial(int StartChapter, int EndChapter, string Viewpoint, string ThreadId, string ActionId, string FollowupId,
    bool Alternative, int SharedSteps, bool OpeningSuggested, bool FollowupSuggested, bool WordingRepaired,
    string Result);

// Reuse the actual route walked by EditionPlaytest as the skip branch. Retain at most
// two immutable reading references per selected path, never a copy at every scene.
internal sealed class ThreadPlaytest
{
    private const int TrialLimit = 12, StepLimit = 384, TotalSteps = 768;
    private sealed record Endpoint(Scene Scene, StoryAction Action);
    private sealed record Path(string ThreadId, Endpoint Start, Endpoint End, bool Alternative, bool Reworded,
        IReadOnlyList<Endpoint> Peers)
    {
        internal Reading? Before;
        internal Reading? Skipped;
    }

    private readonly StoryPackage package;
    private readonly int proposed, unbound, compiled;
    private readonly Path[] paths;
    private readonly ILookup<string, Path> starts, ends;

    internal ThreadPlaytest(StoryPackage package, StudioDraft draft)
    {
        this.package = package;
        var proposals = draft.Threads.Where(t => t.Connection != null)
            .ToDictionary(EditionCompiler.ThreadTopic, StringComparer.Ordinal);
        proposed = proposals.Count;
        var candidates = new List<Path>();
        if (proposed > 0)
        {
            var linked = new HashSet<string>(StringComparer.Ordinal);
            var actions = from scene in package.Book.Scenes
                          from action in scene.Actions
                          where action.To == null && action.Topic != null && proposals.ContainsKey(action.Topic)
                          group new Endpoint(scene, action) by (scene.ViewpointId, Topic: action.Topic!);
            foreach (var group in actions)
            {
                var thread = proposals[group.Key.Topic];
                var connection = thread.Connection!;
                var peers = group.ToArray();
                foreach (var start in peers.Where(p => p.Action.Requires.Count == 0))
                {
                    var end = peers.FirstOrDefault(e => e.Action.Requires.Any(start.Action.Add.Contains));
                    if (end == null) continue;
                    var alternative = connection.Alternative?.Opening.Passage == start.Action.Passage;
                    var first = alternative ? connection.Alternative!.Opening : connection.Opening;
                    var last = alternative ? connection.Alternative!.Followup : connection.Followup;
                    linked.Add(group.Key.Topic);
                    candidates.Add(new(thread.Id, start, end, alternative,
                        first.Label != start.Action.Label || last.Label != end.Action.Label, peers));
                }
            }
            unbound = proposed - linked.Count;
        }
        compiled = candidates.Count;
        // Include long-distance payoffs and short encounters on large casts.
        paths = StudioSource.Sample(candidates.OrderByDescending(p => p.End.Scene.Chapter - p.Start.Scene.Chapter)
            .ToArray(), TrialLimit);
        starts = paths.ToLookup(p => p.Start.Scene.Id, StringComparer.Ordinal);
        ends = paths.ToLookup(p => p.End.Scene.Id, StringComparer.Ordinal);
    }

    internal void StartRoute()
    {
        foreach (var path in paths)
            if (path.Skipped == null) path.Before = null;
    }

    internal void Observe(Reading state)
    {
        foreach (var path in starts[state.SceneId])
            if (path.Skipped == null) path.Before = state;
        foreach (var path in ends[state.SceneId])
            if (path.Before != null) path.Skipped ??= state;
    }

    internal async Task<ThreadPlaytestReport?> RunAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (proposed == 0) return null;
        var edition = VirtualReaders.Edition(package);
        var remaining = TotalSteps;
        var trials = new List<ThreadTrial>();
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            var trial = await CompareAsync(edition, path, Math.Min(StepLimit, remaining), token);
            trials.Add(trial);
            remaining -= trial.SharedSteps;
        }
        return new(1, proposed, unbound, compiled, trials);
    }

    private static async Task<ThreadTrial> CompareAsync(PublishedBook edition, Path path, int budget,
        CancellationToken token)
    {
        var book = edition.Book;
        var start = path.Start;
        var end = path.End;
        var steps = 0;
        bool offered = false, responseOffered = false;
        ThreadTrial Result(string result) => new(start.Scene.Chapter, end.Scene.Chapter, start.Scene.ViewpointId,
            path.ThreadId, start.Action.Id, end.Action.Id, path.Alternative, steps, offered, responseOffered, path.Reworded, result);
        if (path.Before is not { } before || path.Skipped is not { } skipped) return Result("not-reached");
        if (skipped.Revision - before.Revision > budget) return Result("budget");

        var control = PreviewNavigation.Open(edition, EditionPlaytest.Restore(skipped));
        if (StoryEngine.Available(book, control.State).Any(a => a.Id == end.Action.Id))
            return Result("unearned");
        foreach (var typed in new[] { false, true })
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var attempt = await PreviewNavigation.AdvanceAsync(edition, control, typed ? null : end.Action.Id,
                    typed ? end.Action.Label : null, () => null, sourcePart: SourceReading.FinalPart(edition, control));
                if (attempt.State.Turns[^1].ActionId == end.Action.Id) return Result("unearned");
            }
            catch (InvalidOperationException) { /* Neither route may grant an unearned response. */ }
        }

        var origin = PreviewNavigation.Open(edition, EditionPlaytest.Restore(before));
        if (Ambiguous(edition, origin, start.Action)) return Result("ambiguous");
        offered = Suggested(origin, start.Action);
        var chosen = await PlayAsync(edition, origin, start.Action, offered, token);
        if (chosen == null) return Result("opening-blocked");
        var branch = MatchedHistory.Reload(chosen).State;
        if (branch.SceneId != start.Scene.Id) return Result("diverged");
        if (!start.Action.Add.All(branch.Facts.Contains)) return Result("missing-memory");
        if (OtherAvailable(branch, start.Scene, false)) return Result("overlap");

        // Apply exactly the skip branch's intervening decisions. Never inject
        // evidence, teleport, change viewpoint or force an unavailable step.
        foreach (var turn in skipped.Turns.Skip(before.Revision))
        {
            token.ThrowIfCancellationRequested();
            if (turn.FromSceneId != branch.SceneId ||
                book.FindScene(turn.SceneId)?.ViewpointId != start.Scene.ViewpointId ||
                !StoryEngine.Available(book, branch).Any(a => a.Id == turn.ActionId))
                return Result("diverged");
            branch = StoryEngine.Apply(book, branch, turn.ActionId);
            steps++;
            if (branch.SceneId != turn.SceneId) return Result("diverged");
        }
        if (branch.SceneId != skipped.SceneId || branch.Minute != skipped.Minute) return Result("diverged");
        var earned = steps == 0 ? MatchedHistory.Reload(chosen) :
            PreviewNavigation.Open(edition, EditionPlaytest.Restore(branch));
        if (OtherAvailable(earned.State, end.Scene, true)) return Result("overlap");
        if (Ambiguous(edition, earned, end.Action)) return Result("ambiguous");
        responseOffered = Suggested(earned, end.Action);
        var played = await PlayAsync(edition, earned, end.Action, responseOffered, token);
        if (played == null) return Result("followup-blocked");
        if (!MatchedHistory.SameAfterReload(played)) return Result("reload");
        var restored = MatchedHistory.Reload(played).State;
        if (StoryEngine.Available(book, restored).Any(a => a.Id == end.Action.Id)) return Result("repeat");
        if (!end.Action.Add.All(restored.Facts.Contains) || string.IsNullOrWhiteSpace(restored.Turns[^1].Passage))
            return Result("missing-memory");
        return Result("verified");

        bool OtherAvailable(Reading reading, Scene scene, bool response)
        {
            var available = StoryEngine.Available(book, reading);
            return path.Peers.Any(p => p.Scene.Id == scene.Id && (p.Action.Requires.Count != 0) == response &&
                (!response || p.Action.Id != end.Action.Id) && available.Any(a => a.Id == p.Action.Id));
        }
    }

    private static bool Suggested(SavedRun save, StoryAction action) =>
        save.Moments[^1].Menu?.Any(c => c.Id == action.Id) == true;

    private static IReadOnlyList<StoryAction> FinalChoices(PublishedBook edition, SavedRun save) =>
        ReadingControls.AfterInterventions(edition.Scene(save.State.SceneId), StoryEngine.MenuPool(edition.Book, save.State));

    private static bool Ambiguous(PublishedBook edition, SavedRun save, StoryAction action)
    {
        var choices = FinalChoices(edition, save);
        return choices.Any(a => a.Id == action.Id) && StoryEngine.MatchAction(choices, action.Label) != action.Id;
    }

    // Test ordinary reader submissions, even for an eligible choice outside the four
    // suggestions. A typed follow-up belongs at the end of the source section.
    private static async Task<SavedRun?> PlayAsync(PublishedBook edition, SavedRun save, StoryAction action,
        bool suggested, CancellationToken token)
    {
        var available = FinalChoices(edition, save);
        if (!available.Any(a => a.Id == action.Id)) return null;
        var part = SourceReading.FinalPart(edition, save);
        foreach (var input in action.Aliases.Prepend(action.Label).Prepend(null))
        {
            token.ThrowIfCancellationRequested();
            if (input == null ? !suggested : StoryEngine.MatchAction(available, input) != action.Id) continue;
            try
            {
                var played = await PreviewNavigation.AdvanceAsync(edition, save, input == null ? action.Id : null,
                    input, () => null, sourcePart: part);
                if (played.State.Turns[^1].ActionId == action.Id) return played;
            }
            catch (InvalidOperationException) { /* Another reviewed phrase may be usable. */ }
        }
        return null;
    }
}
