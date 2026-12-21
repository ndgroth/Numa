using Numa.Core;

namespace Numa.Web.Services;

internal readonly record struct RecordedTurn(int Number, Moment Before, Moment After, Scene Origin, Scene Destination, Turn Turn)
{
    internal bool SameViewpoint => After.ViewpointId == Origin.ViewpointId && Destination.ViewpointId == Origin.ViewpointId;
    internal bool Typed => Turn.Typed || After.Request != null;
    internal int? Elapsed => Before.Minute >= 0 && After.Minute >= Before.Minute ? After.Minute - Before.Minute : null;

    internal static RecordedTurn? At(BookEdition book, SavedRun save, int index)
    {
        if (index <= 0 || index >= save.Moments.Count) return null;
        var before = save.Moments[index - 1];
        var after = save.Moments[index];
        var number = save.State.Revision - (save.Moments.Count - 1 - index);
        if (number < 1 || PassageLayout.IncomingTurn(save.State, number, save.State.Revision) is not { } turn ||
            turn.Revision != number || turn.FromSceneId != before.SceneId || turn.SceneId != after.SceneId ||
            book.FindScene(before.SceneId) is not { } origin || book.FindScene(after.SceneId) is not { } destination)
            return null;
        return new(number, before, after, origin, destination, turn);
    }

    internal static StoryAction? AuthoredAction(BookEdition book, Scene origin, string id) =>
        origin.Actions.Find(a => a.Id == id) ?? book.Rules.Find(r => r.Action.Id == id && r.AppliesTo(origin))?.Action;

    internal static bool IsControl(StoryAction action) => action.IsReaderControl || ReadingControls.Utility(action);
}
