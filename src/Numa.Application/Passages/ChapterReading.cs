using Numa.Core;

namespace Numa.Web.Services;

// Each intermediate passage must support the same journal, media and fork
// operations as a passage reached manually. Only save the finished run.
public static class ChapterReading
{
    public static async Task<SavedRun> ReplayAsync(PublishedBook edition, int chapter, string viewpointId,
        CancellationToken token, string? targetScene = null)
    {
        token.ThrowIfCancellationRequested();
        var book = edition.Book;
        var route = ChapterReplay.Plan(book, chapter, viewpointId, edition.StartReading, token,
            (state, available) => MenuComposer.Decisions(book, state, MenuComposer.Local(edition, state), available)
                .Select(card => card.Id).ToArray(), targetScene);
        if (route is null)
            throw new InvalidOperationException("Couldn’t reach this viewpoint from an authored opening. Try a different viewpoint or chapter.");

        var opening = edition.StartReading(route.ScenarioId);
        var run = ReaderTurn.Open(edition, opening, MenuComposer.Local(edition, opening));
        var turns = new ReaderTurn(() => null, (published, state, _) => Task.FromResult(MenuComposer.Local(published, state)),
            (_, _, _) => null);
        foreach (var action in route.Actions)
        {
            token.ThrowIfCancellationRequested();
            var submission = new TurnSubmission(default, run.State.Revision, action,
                ReaderTurn.OffersViewpoint(edition, run, action), null, null);
            run = await turns.AdvanceAsync(edition, run, submission, null);
        }

        token.ThrowIfCancellationRequested();
        var destination = edition.Scene(run.State.SceneId);
        if (destination.Chapter != chapter || destination.ViewpointId != viewpointId || PovChoices.IsPicker(book, destination) ||
            targetScene != null && targetScene != destination.Id)
            throw new InvalidOperationException("The replay didn’t reach the selected chapter and viewpoint.");
        return run;
    }
}
