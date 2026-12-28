using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// This extra fork belongs to the interactive review. Version 1 evidence
// describes only the original two readings and their exclusive choices.
internal sealed record MatchedFollowup(int SharedSteps, int Chapter, string Label, bool Offered);

internal static partial class MatchedHistory
{
    // Both runs already made the same original decision. One takes the earned
    // action and one skips it. A second independent benefit of the original
    // decision cannot prove a link between the two later actions.
    private static async Task<MatchedFollowup?> FollowupAsync(PublishedBook edition, StoryAction move,
        SavedRun skipped, SavedRun taken, CancellationToken token)
    {
        var book = edition.Book;
        var scene = edition.Scene(skipped.State.SceneId);
        if (scene.Ending || !AtSite(skipped, scene) || !AtSite(taken, scene) ||
            !Witnessed(taken, scene, move.Id) || taken.State.Turns[^1].Label != move.Label ||
            taken.State.Revision != skipped.State.Revision + 1) return null;

        var added = move.Add.ToHashSet(StringComparer.Ordinal);
        var removed = move.Remove.ToHashSet(StringComparer.Ordinal);
        bool StillDifferent()
        {
            added.RemoveWhere(id => skipped.State.Facts.Contains(id) || !taken.State.Facts.Contains(id));
            removed.RemoveWhere(id => !skipped.State.Facts.Contains(id) || taken.State.Facts.Contains(id));
            return added.Count != 0 || removed.Count != 0;
        }
        bool DependsOnMove(StoryAction action) => action.Requires.Any(added.Contains) || action.Forbids.Any(removed.Contains);

        if (!StillDifferent()) return null;
        var path = DependencyPath(book, scene, ComparisonDepth, token, DependsOnMove);
        if (path.Length == 0 || !SameAfterReload(skipped, out var restored)) return null;
        skipped = restored;
        try
        {
            foreach (var target in path)
            {
                token.ThrowIfCancellationRequested();
                var command = CommonStep(edition, taken, skipped, target);
                if (command == null) return null;
                taken = await PlayAsync(edition, taken, command, token);
                skipped = await PlayAsync(edition, skipped, command, token);
                var next = edition.Scene(target);
                if (next.ViewpointId != scene.ViewpointId || !AtSite(taken, next) || !AtSite(skipped, next) ||
                    !Witnessed(taken, scene, command) || !Witnessed(skipped, scene, command) ||
                    taken.State.Turns[^1].Label != skipped.State.Turns[^1].Label || !StillDifferent()) return null;
                scene = next;
            }

            var allowed = Actions(edition, scene.At(taken.State), taken, out var shown);
            var denied = StoryEngine.Available(book, skipped.State);
            var response = allowed.Where(DependsOnMove)
                .Where(a => !denied.Any(other => other.Id == a.Id || other.Label == a.Label) &&
                    StoryEngine.MatchAction(denied, a.Label) == null)
                .OrderByDescending(a => shown.Any(card => card.Id == a.Id)).FirstOrDefault();
            if (response == null) return null;
            var (probe, outcome) = await ProbeAsync(edition, path.Length, response.Id, "control",
                taken, skipped, shown, token);
            if (!probe.Verified || outcome == null || !Witnessed(outcome, scene, response.Id) ||
                probe.Label != response.Label || !AtSite(outcome, edition.Scene(outcome.State.SceneId))) return null;
            return new(path.Length, scene.Chapter, response.Label, probe.Offered);
        }
        catch (InvalidOperationException)
        {
            // An unplayable step ends only this optional fork.
            return null;
        }
    }

    private static bool AtSite(SavedRun run, Scene scene) =>
        run.State.SceneId == scene.Id && run.State.Branch == null && ReadingWorld.Position(run.State) < 0 &&
        run.Moments[^1] is { Detour: null } moment && moment.SceneId == scene.Id &&
        moment.ViewpointId == scene.ViewpointId && moment.Location == scene.Location;

    private static bool Witnessed(SavedRun run, Scene origin, string actionId) =>
        run.State.Turns.LastOrDefault() is { } turn && turn.Revision == run.State.Revision &&
        turn.FromSceneId == origin.Id && turn.SceneId == run.State.SceneId && turn.ActionId == actionId &&
        run.Moments[^1].ViewpointId == origin.ViewpointId && run.Moments[^1].SceneId == turn.SceneId;
}
