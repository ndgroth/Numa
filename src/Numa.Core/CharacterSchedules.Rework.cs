namespace Numa.Core;

// A disturbance can be witnessed or discovered later by checking the work.
// The record of a missed disturbance is private, including on a replay.
public sealed record WorkChange(int Minutes,string? ActionId=null,string? EventId=null,
    string? InspectActionId=null,string? Visible=null);
public sealed record WorkReview(int Revision,int Minute,int Index,int Lost,bool Noticed);

public static partial class CharacterSchedules
{
    internal static void Reconsider(BookEdition book,Reading state,List<StoryOccurrence> history,
        Scene site,string source,int minute,string? action=null,string? change=null)
    {
        if (site.Schedules?.Changes.Contains((site.Id,action,change))!=true) return;
        if (state.Minute!=minute) state=state with { Minute=minute };
        for (int i=0;i<history.Count;i++)
        {
            var job=history[i];
            if (job.Outcome!=EventOutcome.Pending || minute>=job.DueMinute ||
                job.Bookings?.LastOrDefault() is not { Status:"working" or "delegated" or "resumed" } booking ||
                booking.Start>minute || job.Reviews?.Count>=24) continue;
            var rule=book.EventsById[job.RuleId];
            if (rule.SiteSceneId!=site.Id || rule.Forecast?.Schedule is not { Execution.Rework:{ } checks } plan ||
                !CharacterReality.InEncounter(site,state,booking.ActorId)) continue;
            int worked=plan.WorkMinutes+plan.ReturnMinutes+plan.ReserveMinutes-(booking.Due-minute);
            if (worked<=0 || worked>=plan.WorkMinutes) continue;
            bool canSee=WorldRules.CanSense(site,booking.ActorId,"sight");
            bool witnessed=booking.ActorId==source || Attention.Sees(site,source,booking.ActorId);
            for (int index=0;index<checks.Count;index++)
            {
                var check=checks[index];
                bool disturbed=action!=null && check.ActionId==action || change!=null && check.EventId==change;
                var prior=job.Reviews?.LastOrDefault(r=>r.Index==index);
                bool inspected=action!=null && action==check.InspectActionId && prior is { Noticed:false } && canSee;
                if (!disturbed && !inspected || !witnessed && !inspected && check.InspectActionId==null) continue;
                int lost=Math.Min(worked,inspected ? prior!.Lost : check.Minutes);
                var review=new WorkReview(state.Revision,minute,index,lost,witnessed || inspected);
                history[i]=job=job with { Reviews=[..job.Reviews ?? [],review] };
                if (!review.Noticed) continue;
                // Credit completed preparation, travel and all unaffected work.
                // Keep the worker's existing appointment and deadline constraints.
                if (job.DueMinute>int.MaxValue-lost ||
                    !plan.CanFinish(state,rule,booking.ActorId,booking.Requested,job.DueMinute-plan.Total+lost) ||
                    book.Schedules!.NextFree(state,booking.ActorId,site,job.DueMinute,lost,job.DueMinute)==null)
                {
                    history[i]=job with { Outcome=EventOutcome.Cancelled,ResolvedMinute=minute,ResolvedRevision=state.Revision };
                    break;
                }
                var revised=booking with { Revision=state.Revision,Start=minute,Due=job.DueMinute+lost,Status="resumed" };
                history[i]=job=job with { DueMinute=revised.Due,Bookings=[..job.Bookings!,revised] };
                worked-=lost;
                if (worked==0 || job.Reviews!.Count>=24) break;
            }
        }
    }
}
