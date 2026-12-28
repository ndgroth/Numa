using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial class StoryAction
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public HistoryReturn? HistoryReturn { get; init; }
}

// A reviewed exit identifies the exact intervention it depends on. The
// private fact survives the return so the intervention cannot be repeated.
public sealed record HistoryReturn(StoryTrigger Commit,string CommitmentFact)
{
    internal static bool Eligible(BookEdition book,Scene scene,Reading state,StoryAction action,
        IReadOnlySet<string>? visited=null)
    {
        if (action.HistoryReturn == null)
            return book.FormatVersion < BookEdition.FutureFormat || scene.HistoryScope == null ||
                action.To == null || book.FindScene(action.To)?.HistoryScope == scene.HistoryScope;
        if (book.FormatVersion < BookEdition.FutureFormat || scene.HistoryScope is not {} scope ||
            action.To == null || !scene.Canonical.Actions.Contains(action) ||
            (visited ?? StoryEngine.Visited(state)).Contains(action.To)) return false;
        // A pending action at a site exclusive to the changed history
        // must settle there. Unrelated world events keep their own clocks.
        if (state.Events.Any(e => e.Outcome is EventOutcome.Pending or EventOutcome.Counting &&
            book.EventsById.TryGetValue(e.RuleId,out var rule) &&
            book.FindScene(rule.SiteSceneId)?.HistoryScope == scope)) return false;
        return action.HistoryReturn.Entered(book,scene,state);
    }

    private bool Entered(BookEdition book,Scene exit,Reading state)
    {
        if (!state.Facts.Contains(CommitmentFact) || exit.HistoryOrigin is not {} origin ||
            origin.Id != Commit.SceneId || origin.Actions.Find(a => a.Id == Commit.ActionId) is not {} entry ||
            state.Turns.Count == 0 || state.SceneId != exit.Id ||
            state.Turns[^1].Minute != state.Minute) return false;
        // A visit, a copied flag, a label or a turn on a different reading
        // cannot replace an unbroken sequence back to the real entry.
        var destination = exit;
        for (int i=state.Turns.Count-1;i>=0;i--)
        {
            var turn = state.Turns[i];
            var prior = i>0 ? state.Turns[i-1] : null;
            if (turn.Revision != i+1 || turn.SceneId != destination.Id ||
                turn.Minute < (prior?.Minute ?? 0) || turn.Minute > state.Minute ||
                book.FindScene(turn.FromSceneId) is not {} from || from.ViewpointId != exit.ViewpointId ||
                from.Chapter > destination.Chapter || turn.Audit is {} audit && audit.Actor != exit.ViewpointId)
                return false;
            if (from.HistoryScope == exit.HistoryScope)
            {
                if (from.Id != destination.Id)
                {
                    var step=from.Actions.Find(a=>a.Id==turn.ActionId);
                    if (step==null && book.RulesByAction.TryGetValue(turn.ActionId,out var rule) && rule.AppliesTo(from))
                        step=rule.Action;
                    // A valid destination alone does not establish that the
                    // saved reading took this move, or paid its cost in time.
                    if (prior==null || step==null || step.To!=destination.Id && step.Inspection?.FoundTo!=destination.Id ||
                        turn.Label!=step.Label || turn.Minute-prior.Minute!=WorldRules.Duration(from,step) ||
                        step is { Inspection:null,Discretion:null,Message:null,Timing:null } &&
                        turn.Response==null && turn.Passage!=step.Passage) return false;
                }
                destination = from;
                continue;
            }

            if (!Commit.Matches(turn) || entry.To != destination.Id ||
                turn.Passage != entry.Passage || turn.Label != entry.Label ||
                turn.Audit is {} receipt && !receipt.Changes.Any(c => c.Kind == "fact" && c.Subject == CommitmentFact &&
                    c.Effect == "established" && c.CauseRevision == turn.Revision)) return false;
            var scenario = prior == null ? book.Scenarios.Find(s => s.Id == state.ScenarioId) : null;
            return (prior == null ? (state.ScenarioId == null || scenario != null) &&
                    (scenario?.Scene ?? book.StartScene) == from.Id : prior.Revision == i && prior.SceneId == from.Id) &&
                turn.Minute - (prior?.Minute ?? scenario?.StartMinute ?? 0) == WorldRules.Duration(from,entry);
        }
        return false;
    }
}
