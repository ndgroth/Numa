using System.Text.Json.Serialization;

namespace Numa.Core;

// A deliberately authored response to an exchange. An attempt can open
// a route and a way to resist. It cannot move the reader or use an item.
public sealed partial record ConfrontationPlan(string Trigger,string DestinationSceneId,string ItemId,
    string? RouteActionId,string? ResistActionId,string Attempt,string SummonSceneId,string AnswerActionId,
    string Summons,int DelayMinutes,int ExpiresMinutes,bool RequirePrivacy)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ConfrontationStep>? Steps { get; init; }

    internal bool Valid(BookEdition book,Scene origin,ExchangeRule rule,int number)
    {
        bool Bound(Scene site,string? id,string stage) => site.Actions.Any(a=>a.Id==id &&
            a.ExchangeRequires==new ExchangeCondition(origin.Id,number,stage));
        bool Local(Scene site)=>origin.ViewpointId==site.ViewpointId && origin.HistoryScope==site.HistoryScope;
        if (Trigger is not ("opening" or "insist") || DelayMinutes is <1 or >525600 ||
            ExpiresMinutes<=DelayMinutes || ExpiresMinutes>525600 || !PrivatePurpose.Line(Attempt,360) ||
            !PrivatePurpose.Line(Summons,240) || !CommunicationProfile.ValidSignal(Summons) ||
            SpeechAttribution.QuotationRanges(Attempt).Any() || string.IsNullOrWhiteSpace(ItemId) ||
            string.IsNullOrEmpty(DestinationSceneId) || string.IsNullOrEmpty(SummonSceneId) ||
            book.FindScene(DestinationSceneId) is not {} destination || !Local(destination) ||
            !destination.InitialPlacements.Any(i=>i.Id==ItemId) && !destination.Possessions.Any(i=>i.Id==ItemId) ||
            book.FindScene(SummonSceneId) is not {} call || !Local(call) || call.Chapter<=origin.Chapter ||
            call.Ending || !call.People.Any(p=>p.Id==rule.TargetId && p.CanConverse) ||
            !Bound(call,AnswerActionId,"summoned")) return false;
        if (Steps!=null) return ValidRoutes(book,origin,rule.TargetId,number);
        if (RouteActionId==null) return ResistActionId==null;
        return RouteActionId!=ResistActionId && Bound(origin,RouteActionId,"go") &&
            Bound(origin,ResistActionId,"resist") &&
            origin.Actions.Any(a=>a.Id==RouteActionId && a.To==DestinationSceneId);
    }

    internal bool CanStart(BookEdition book,Scene scene,Reading state,string actor) =>
        RouteActionId!=null && PassageSafety.AllowsSupplement(book,scene,state,Attempt) &&
        (Steps==null ? ConfrontationAccess.CanAttempt(book,scene,state,actor,DestinationSceneId,
            ItemId,RouteActionId,RequirePrivacy) : HasRoute(book,scene,state,actor,scene.Id,state.Minute));

    // Reconstruct from the actual exchange and the intervening turns. A
    // different history, a missed opportunity or an expired plan grants nothing.
    internal static int? Cause(BookEdition book,Scene scene,Reading state,ExchangeCondition condition,int through)
    {
        if (book.FindScene(condition.SceneId)?.Exchanges is not {} rules || condition.Rule<1 ||
            condition.Rule>rules.Count || rules[condition.Rule-1] is not {FollowThrough:{} plan} entry) return null;
        if (plan.Steps!=null) return plan.RouteCause(book,scene,state,condition,entry.TargetId,through);
        foreach (var change in state.SocialHistory.TakeLast(4096).Reverse())
        {
            if (change.Revision>through) continue;
            if (condition.Stage=="summoned")
            {
                if (change.SceneId!=scene.Id || change.ActorId!=entry.TargetId || change.SummonsFor is not int cause ||
                    cause>=change.Revision || change.Key!="summons" || change.Response!="summons" ||
                    !change.DeliberateReply || !ExchangeReceipt.Received(state,change) ||
                    change.SubjectId!=scene.ViewpointId || change.Detail!=$"“{plan.Summons}”" ||
                    !state.SocialHistory.TakeLast(4096).Any(c=>c.Revision==cause && c.SceneId==condition.SceneId &&
                        change.Minute-c.Minute>=plan.DelayMinutes && change.Minute-c.Minute<plan.ExpiresMinutes &&
                        c.ActorId==entry.TargetId && c.Exchange is {Pursuit:"pending"} e &&
                        e.Stage==plan.Trigger && e.Rule==condition.Rule && e.Verified(book,state,c))) continue;
                if (state.Turns.Skip(change.Revision).Take(through-change.Revision)
                    .Any(t=>t.FromSceneId!=scene.Id || t.SceneId!=scene.Id || t.ActionId==plan.AnswerActionId)) return null;
                return change.Revision;
            }
            if (change.SceneId!=scene.Id || change.ActorId!=entry.TargetId ||
                change.Exchange is not {Pursuit:not null} receipt || receipt.Rule!=condition.Rule) continue;
            if (receipt.Pursuit!="attempt" || receipt.Stage!=plan.Trigger || !receipt.Verified(book,state,change) ||
                through>0 && state.Turns[through-1].Minute-change.Minute>=plan.ExpiresMinutes ||
                state.Turns.Skip(change.Revision).Take(through-change.Revision).Any(t=>
                    t.FromSceneId!=scene.Id || t.SceneId!=scene.Id || t.ActionId==plan.ResistActionId ||
                    t.ActionId==plan.RouteActionId || t.Participation!=null)) return null;
            return change.Revision;
        }
        return null;
    }

    internal static Reading OnVisit(BookEdition book,Scene scene,Reading state)
    {
        if (book.FormatVersion<BookEdition.ExchangeFormat || scene.Ending || scene.Interventions.Count!=0 ||
            state.Branch!=null || ReadingWorld.Position(state)>=0 || CharacterReality.Interrupted(state) ||
            SocialDynamics.Transcript(state)!=null || state.Turns[^1].Participation!=null) return state;
        var called=new HashSet<int>();
        foreach (var change in state.SocialHistory.TakeLast(4096).Reverse())
        {
            if (change.SummonsFor is int previous) called.Add(previous);
            if (change.Exchange is not {Pursuit:"pending",Rule:>0} receipt ||
                change.SubjectId!=scene.ViewpointId || called.Contains(change.Revision) ||
                book.FindScene(change.SceneId) is not {Exchanges:{} rules} source || source.HistoryScope!=scene.HistoryScope ||
                receipt.Rule>rules.Count || rules[receipt.Rule-1] is not {FollowThrough:{} plan} rule ||
                rule.TargetId!=change.ActorId || plan.SummonSceneId!=scene.Id || receipt.Stage!=plan.Trigger ||
                state.Minute-change.Minute<plan.DelayMinutes || state.Minute-change.Minute>=plan.ExpiresMinutes ||
                !receipt.Verified(book,state,change) ||
                !ConfrontationAccess.CanSummon(book,scene,state,rule.TargetId,plan.RequirePrivacy) ||
                plan.Steps!=null && (!ConfrontationAccess.Free(book,state,rule.TargetId) ||
                    plan.Steps.Any(s=>s.SceneId==scene.Id) &&
                    !plan.HasRoute(book,scene,state,rule.TargetId,source.Id,change.Minute))) continue;
            if (SocialInteractions.InitiateLine(book,scene,state,rule.TargetId,plan.Summons,change.Revision,true)
                is {} result) return result;
        }
        return state;
    }
}
