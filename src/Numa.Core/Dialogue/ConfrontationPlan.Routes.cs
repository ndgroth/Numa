namespace Numa.Core;

// Each leg is an existing route and a distinct way to stop. A second leg
// from the same scene is an alternative, never an instruction to walk both.
public sealed record ConfrontationStep(string SceneId,string RouteActionId,string ResistActionId);

public sealed partial record ConfrontationPlan
{
    public const int MaximumSteps=12;
    private const int MaximumDistance=6,MaximumProjections=32;

    private IEnumerable<ConfrontationStep> Outgoing(string origin,string scene)
    {
        if (scene==origin && RouteActionId!=null) yield return new(origin,RouteActionId,ResistActionId!);
        foreach (var step in Steps!)
            if (step.SceneId==scene) yield return step;
    }

    private bool ValidRoutes(BookEdition book,Scene origin,string actor,int rule)
    {
        if (book.FormatVersion<BookEdition.DeliberationFormat || Steps is not {Count:>=1 and <=MaximumSteps} ||
            Steps.Any(s=>s==null || string.IsNullOrWhiteSpace(s.SceneId) ||
                string.IsNullOrWhiteSpace(s.RouteActionId) || string.IsNullOrWhiteSpace(s.ResistActionId)) ||
            (RouteActionId==null)!=(ResistActionId==null) || origin.Id==DestinationSceneId ||
            Steps.Any(s=>s.SceneId==origin.Id && (RouteActionId==null || s.RouteActionId==RouteActionId)) ||
            Steps.DistinctBy(s=>(s.SceneId,s.RouteActionId)).Count()!=Steps.Count) return false;
        var reached=new HashSet<string>(StringComparer.Ordinal);
        var visiting=new HashSet<string>(StringComparer.Ordinal);
        int checks=0;
        bool Check(Scene scene,int depth)
        {
            if (scene.ViewpointId!=origin.ViewpointId || scene.HistoryScope!=origin.HistoryScope ||
                scene.Ending || scene.Interventions.Count!=0 || scene.ReplyReturn!=null ||
                !scene.People.Any(p=>p.Id==actor)) return false;
            if (scene.Id==DestinationSceneId) return true;
            if (depth>=MaximumDistance || !visiting.Add(scene.Id) ||
                !scene.Actions.Any(a=>a.ExchangeRequires==null && a.CapabilityRule==null &&
                    !a.IsIncidental && !ReadingControls.Utility(a) && a.Participation==null &&
                    a.ParticipationRequires==null && a.Requires.Count==0 && a.Forbids.Count==0)) return false;
            reached.Add(scene.Id);
            int count=0;
            foreach (var leg in Outgoing(origin.Id,scene.Id))
            {
                string stage=scene.Id==SummonSceneId && leg.RouteActionId==AnswerActionId ? "summoned" : "go";
                if (++count>3 || ++checks>MaximumProjections ||
                    scene.Actions.Find(a=>a.Id==leg.RouteActionId) is not {To:{} to} route ||
                    route.ExchangeRequires!=new ExchangeCondition(origin.Id,rule,stage) ||
                    !ConfrontationAccess.Movement(route) || scene.World?.Routes.Any(r=>r.ActionId==route.Id)!=true ||
                    !scene.Actions.Any(a=>a.Id==leg.ResistActionId && a.To!=DestinationSceneId &&
                        a.ExchangeRequires==new ExchangeCondition(origin.Id,rule,"resist")) ||
                    to==SummonSceneId || book.FindScene(to) is not {} next ||
                    next.Chapter<scene.Chapter || !Check(next,depth+1)) return false;
            }
            visiting.Remove(scene.Id);
            return count>0;
        }
        bool delayed=Steps.Any(s=>s.SceneId==SummonSceneId);
        return (RouteActionId==null || Check(origin,0)) &&
            (!delayed || Steps.Any(s=>s.SceneId==SummonSceneId && s.RouteActionId==AnswerActionId) &&
                Check(book.ScenesById[SummonSceneId],0)) &&
            Steps.All(s=>reached.Contains(s.SceneId));
    }

    // Predict on isolated immutable readings. Each sibling starts with the
    // same state, so a paid fare or an expired condition affects only its path.
    private bool HasRoute(BookEdition book,Scene scene,Reading state,string actor,string origin,
        int started,string? chosen=null)
    {
        int checks=0;
        bool Search(Scene site,Reading visit,int depth)
        {
            if (visit.Minute<started || visit.Minute-started>=ExpiresMinutes ||
                !ConfrontationAccess.CanContact(book,site,visit,actor,RequirePrivacy)) return false;
            var here=site.At(visit);
            if (site.Id==DestinationSceneId)
                return ConfrontationAccess.Free(book,visit,actor) &&
                    ConfrontationAccess.ItemAvailable(book,here,visit,actor,ItemId,true,state);
            if (depth>=MaximumDistance) return false;
            foreach (var edge in Outgoing(origin,site.Id))
            {
                if (depth==0 && chosen!=null && chosen!=edge.RouteActionId) continue;
                if (++checks>MaximumProjections) return false;
                if (here.Actions.Find(a=>a.Id==edge.RouteActionId) is not {To:{} to} route ||
                    here.World?.Routes.Any(r=>r.ActionId==route.Id)!=true ||
                    here.Actions.Find(a=>a.Id==edge.ResistActionId) is not {} resist ||
                    !StoryEngine.RouteFeasible(book,here,visit,resist)) continue;
                int minutes=WorldRules.Duration(here,route);
                if (minutes<=0 || minutes>=ExpiresMinutes-(visit.Minute-started) ||
                    !ConfrontationAccess.Free(book,visit,actor,minutes) ||
                    StoryEngine.PreviewApproach(book,here,visit,route) is not {} next ||
                    next.SceneId!=to || next.Minute-visit.Minute!=minutes ||
                    ActionTiming.WasInterrupted(next.Turns[^1])) continue;
                if (Search(book.ScenesById[to],next,depth+1)) return true;
            }
            return false;
        }
        return Search(scene,state,0);
    }

    internal bool RouteEligible(BookEdition book,Scene scene,Reading state,string actor,
        ExchangeCondition condition,string choice,int cause)
    {
        if (condition.Stage=="summoned")
        {
            if (!ConfrontationAccess.CanSummon(book,scene,state,actor,RequirePrivacy) ||
                !ConfrontationAccess.Free(book,state,actor)) return false;
            if (!Steps!.Any(s=>s.SceneId==scene.Id)) return true;
            if (state.SocialHistory.LastOrDefault(c=>c.Revision==cause && c.SummonsFor!=null)?.SummonsFor
                is not int trigger) return false;
            cause=trigger;
        }
        return cause>0 && cause<=state.Turns.Count &&
            HasRoute(book,scene,state,actor,condition.SceneId,state.Turns[cause-1].Minute,choice);
    }

    // Never infer progress from a current location. Rebuild the travelled
    // prefix from the exact earlier receipt, including after reload or fork.
    private int? RouteCause(BookEdition book,Scene scene,Reading state,ExchangeCondition condition,
        string actor,int through)
    {
        if (through<1 || through>state.Revision) return null;
        var history=state.SocialHistory.TakeLast(4096);
        var origin=history.LastOrDefault(c=>c.Revision<=through && c.SceneId==condition.SceneId &&
            c.ActorId==actor && c.Exchange is {Pursuit:not null} e && e.Rule==condition.Rule);
        if (origin?.Exchange is not {} receipt || receipt.Stage!=Trigger || !receipt.Verified(book,state,origin) ||
            state.Turns[through-1].Minute-origin.Minute>=ExpiresMinutes) return null;
        int start=origin.Revision;
        string site=origin.SceneId;
        if (receipt.Pursuit=="pending")
        {
            var call=history.LastOrDefault(c=>c.Revision<=through && c.SummonsFor==start && c.ActorId==actor);
            if (call==null || call.Revision<=start || call.SceneId!=SummonSceneId || call.Key!="summons" ||
                call.Response!="summons" || !call.DeliberateReply || !ExchangeReceipt.Received(state,call) ||
                call.SubjectId!=scene.ViewpointId || call.Detail!=$"“{Summons}”" ||
                call.Minute-origin.Minute<DelayMinutes || call.Minute-origin.Minute>=ExpiresMinutes) return null;
            start=call.Revision;
            site=SummonSceneId;
        }
        else if (receipt.Pursuit!="attempt" || condition.Stage=="summoned") return null;
        int depth=0;
        for (int i=start;i<through;i++)
        {
            var turn=state.Turns[i];
            if (turn.Revision!=i+1 || turn.FromSceneId!=site || turn.Participation!=null ||
                ActionTiming.WasInterrupted(turn)) return null;
            var options=Outgoing(condition.SceneId,site);
            if (options.Any(s=>s.ResistActionId==turn.ActionId)) return null;
            if (site==turn.SceneId)
            {
                if (site==SummonSceneId && turn.ActionId==AnswerActionId ||
                    options.Any(s=>s.RouteActionId==turn.ActionId)) return null;
                continue;
            }
            if (++depth>MaximumDistance || !options.Any(s=>s.RouteActionId==turn.ActionId) ||
                !book.ScenesById[site].Actions.Any(a=>a.Id==turn.ActionId && a.To==turn.SceneId)) return null;
            site=turn.SceneId;
        }
        return site==scene.Id ? condition.Stage=="summoned" ? start : origin.Revision : null;
    }
}
