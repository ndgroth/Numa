using Numa.Core;

namespace Numa.Web.Services;

public sealed record ReadingOmission(string Label,string Status,int FirstTurn,int LastTurn,int Count,int Chapter);

// An offer is evidence about one decision. It supplies neither the unplayed
// outcome nor a reason the reader chose something else.
internal static class ReadingOmissions
{
    private const int Turns = 64, Limit = 12;

    internal static IReadOnlyList<ReadingOmission> Find(PublishedBook book,SavedRun save)
    {
        var edition = book.Book;
        var state = save.State;
        if (state.BookId != edition.Id || state.Edition != edition.Edition || book.Digest != save.EditionDigest ||
            state.Revision < 1 || state.Turns.Count != state.Revision || save.Moments.Count != state.Revision+1 ||
            state.Branch != null || ReadingWorld.Position(state) >= 0 ||
            edition.FindScene(state.SceneId) is not { } here || !Complete(edition,here,save.Moments[^1]) ||
            save.Moments[^1].Minute != state.Minute || here.ViewpointId == "source-narrator") return [];

        var owner = edition.ProfileIdentities.At(here.ViewpointId,null,here.Chapter);
        // A later completion can be typed, or made outside a passage that
        // may supply a new omission. Never let that resurrect a closed offer.
        var completed = state.Turns.TakeLast(Turns).Where(t => t.Revision > 0 && t.Revision <= state.Revision &&
                (t.Audit == null || t.Audit.Actor == here.ViewpointId))
            .Where(t => !ActionTiming.WasInterrupted(t) && t.Attempt?.Result is not ("failure" or "partial"))
            .ToLookup(t => (t.FromSceneId,t.ActionId));
        var missed = new Dictionary<(string Scene,string Action),ReadingOmission>();
        var clocks = state.ClockHistory.TakeLast(Turns * StoryEngine.MaximumSuggestions)
            .Where(c => c.ActorId == here.ViewpointId && c.Opportunity != null && c.Revision > 0 &&
                c.Revision <= state.Revision && c.Minute <= state.Minute)
            .ToLookup(c => (c.SceneId,c.Key));
        // Confirmed walks backwards through the intact journal. Completion of
        // one action suppresses only earlier omissions of that same action.
        foreach (var (step,_) in ContinuityHistory.Confirmed(edition,save,here,true,Turns,default))
        {
            var origin = step.Origin;
            var turn = step.Turn;
            if (RecordedTurn.AuthoredAction(edition,origin,turn.ActionId) is not { } selected ||
                selected.Label != turn.Label || RecordedTurn.IsControl(selected)) continue;
            if (!Complete(edition,origin,step.Before) || !Complete(edition,step.Destination,step.After) ||
                edition.ProfileIdentities.At(here.ViewpointId,null,step.Destination.Chapter) != owner ||
                step.Before.Menu is not { Count: >=2 and <=StoryEngine.MaximumSuggestions } menu ||
                turn.Offered is not { Count: >=2 and <=StoryEngine.MaximumSuggestions } shown ||
                shown.Distinct(StringComparer.Ordinal).Count() != shown.Count ||
                menu.DistinctBy(c => c.Id).Count() != menu.Count ||
                !shown.Contains(selected.Id) || !menu.Any(c => c.Id == selected.Id && c.Label == selected.Label)) continue;
            var facts = step.Before.Facts.ToHashSet(StringComparer.Ordinal);
            if (!StoryEngine.IsEligible(selected,facts)) continue;
            // The final scene menu can contain choices from screens never
            // reached. Require the exact page-filtered offer and authored label.
            foreach (var card in menu)
            {
                var key = (origin.Id,card.Id);
                if (card.Id == selected.Id || !shown.Contains(card.Id) || card.Label == turn.Label ||
                    completed[key].Any(t => t.Revision > step.Number && t.Label == card.Label) ||
                    card.Label.Length is 0 or >180 || !ReadingIntelligence.Plain(card.Label) ||
                    RecordedTurn.AuthoredAction(edition,origin,card.Id) is not { } option ||
                    option.Label != card.Label || RecordedTurn.IsControl(option) ||
                    !StoryEngine.IsEligible(option,facts) ||
                    option.Held is { } held && !SceneContinuity.Matches(held,new Reading
                        { PersonalItems=step.Before.PersonalItems ?? [] })) continue;
                var window = origin.World?.Opportunities?.FirstOrDefault(w => w.Controls(card.Id));
                if (window != null && window.ActionId != card.Id) continue;
                if (window != null && clocks[key].LastOrDefault(c => c.Revision < step.Number)?.Opportunity is
                    { Status:OpportunityStatus.Expired or OpportunityStatus.Withdrawn }) continue;
                if (missed.TryGetValue(key,out var later))
                {
                    missed[key] = later with { FirstTurn=step.Number,Count=later.Count+1,
                        Status=later.Status == "passed over" ? "repeated" : later.Status };
                    continue;
                }
                var status = Refused(step,selected,option) ? "declined" :
                    window == null ? "passed over" : WindowStatus(window,step,clocks[key],save);
                missed[key] = new(card.Label,status,step.Number,step.Number,1,origin.Chapter);
            }
        }
        return missed.Values.OrderByDescending(m => m.LastTurn).ThenByDescending(m => m.Count)
            .Take(Limit*2).Where(m => PassageSafety.AllowsSupplement(edition,here,state,m.Label)).Take(Limit).ToArray();
    }

    private static bool Complete(BookEdition book,Scene at,Moment moment) =>
        moment.SceneId == at.Id && moment.Chapter == at.Chapter && moment.ViewpointId == at.ViewpointId &&
        moment is { ReadThrough:null, ReturnCut:null, SourceOffset:null, Detour:null, Sequence:null } &&
        at.Interventions.Count == 0 && at.ReplyReturn == null && !PovChoices.IsPicker(book,at) &&
        AuthorialIntegrity.CanRewrite(book,at);

    private static bool Refused(RecordedTurn step,StoryAction selected,StoryAction other) =>
        step.Turn.Participation is { Kind:"refused" or "withdrawn" } receipt &&
        receipt.ViewpointId == step.Origin.ViewpointId && receipt.SetBy == step.Origin.ViewpointId &&
        selected.Participation is { ByPartner:false } decision && decision.Kind == receipt.Kind &&
        decision.Scope == receipt.Scope && other.Participation is { Kind:"agreed" or "voluntary" } alternative &&
        alternative.Scope == receipt.Scope;

    private static string WindowStatus(OpportunityWindow rule,RecordedTurn step,IEnumerable<ClockEntry> clocks,SavedRun save)
    {
        // The absence of a later offer proves nothing about its expiry. A
        // wait may withdraw an offer automatically, without any refusal.
        if (clocks.LastOrDefault() is not { Opportunity:{ } change } entry || entry.Revision < step.Number)
            return "passed over";
        var turn = save.State.Turns[entry.Revision-1];
        if (turn.Revision != entry.Revision || turn.SceneId != step.Origin.Id || turn.Minute != entry.Minute)
            return "passed over";
        if (change.Status == OpportunityStatus.Expired) return "expired";
        if (turn.FromSceneId != step.Origin.Id || ActionTiming.WasInterrupted(turn)) return "passed over";
        if (change.Status == OpportunityStatus.Reserved && turn.ActionId == rule.ReserveAction) return "deferred";
        return change.Status == OpportunityStatus.Withdrawn && turn.ActionId == rule.WithdrawAction
            ? "declined" : "passed over";
    }
}
