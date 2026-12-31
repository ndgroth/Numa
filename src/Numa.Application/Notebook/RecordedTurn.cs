using Numa.Core;

namespace Numa.Web.Services;

internal readonly record struct RecordedTurn(int Number, Moment Before, Moment After, Scene Origin, Scene Destination, Turn Turn)
{
    internal bool SameViewpoint => After.ViewpointId == Origin.ViewpointId && Destination.ViewpointId == Origin.ViewpointId;
    internal bool Typed => Turn.Typed || After.Request != null;
    internal int? Elapsed => Before.Minute >= 0 && After.Minute >= Before.Minute ? After.Minute - Before.Minute : null;

    // An arrival names the actor who made the previous move. Only an opening
    // selection can account for a different actor before the first decision.
    // A later perspective change never authorizes another role's history.
    internal bool HasVerifiedOrigin(BookEdition book,SavedRun save)
    {
        if (Number!=2 || save.Moments.Count==0 || book.FindScene(save.Moments[0].SceneId) is not {} first ||
            !PovChoices.IsPicker(book,first)) return Before.ViewpointId==Origin.ViewpointId;
        if (!SameViewpoint || string.IsNullOrEmpty(save.EditionDigest) ||
            save.State.BookId!=book.Id || save.State.Edition!=book.Edition ||
            save.Moments.Count!=save.State.Revision+1 || save.State.Turns.Count!=save.State.Revision ||
            At(book,save,1) is not { Number:1,Typed:false } entry ||
            entry.Destination.Id!=Origin.Id || !ReferenceEquals(entry.After,Before) ||
            entry.Before is not {Source:"authored",Detour:null} || entry.After is not {Source:"authored",Detour:null} ||
            entry.Before.ViewpointId!=entry.Origin.ViewpointId || entry.After.ViewpointId!=entry.Origin.ViewpointId ||
            entry.Turn.Minute!=entry.After.Minute || entry.Turn.Minute<entry.Before.Minute ||
            entry.Turn.Audit is not {} receipt || receipt.Actor!=entry.Origin.ViewpointId ||
            ActionTiming.WasInterrupted(entry.Turn)) return false;
        var target=Origin;
        return receipt.Changes.Any(c=>c.Kind=="scene" && c.CauseRevision==1 &&
                c.Subject==entry.Origin.Id && c.Effect==target.Id && c.KnownTo.Contains(receipt.Actor)) &&
            PovChoices.ForOpening(book,entry.Origin).Any(p=>p.Person.Id==target.ViewpointId &&
                p.Action.Id==entry.Turn.ActionId && p.Action.To==target.Id && p.Action.Label==entry.Turn.Label &&
                entry.After.Title==entry.Turn.Label && p.Action.Passage==entry.Turn.Passage);
    }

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
