namespace Numa.Core;

public sealed record AgendaStep(string Task,int TravelMinutes,int Start,int Finish,int Deadline);

public static partial class GoalPlanning
{
    private sealed record Obligation(string Task,Scene Site,StoryAction? Method,int Earliest,int Deadline,int Priority,
        TeamState? Team=null)
    {
        internal int Minutes => Method==null ? 0 : WorldRules.Duration(Site,Method);
    }

    private const int AgendaLimit=6;

    // The debtor knows a role's task and its agreed window, but not a
    // remote cast, a new shortcut or the outcome of asking for more time.
    private static IEnumerable<Obligation> Accepted(BookEdition book,Reading state,Scene here,
        IReadOnlyList<StoryAction> current)
    {
        var actor=here.ViewpointId;
        var roles=Assignments(state,actor).Where(t=>t.Deadline>=state.Minute).Take(AgendaLimit+1).ToArray();
        foreach (var role in roles)
        {
            var record=state.SocialHistory.FindLast(s=>s.ActorId==actor && s.Team?.Role==role.Role &&
                s.Team.Project==role.Project && s.Revision<=state.Revision && s.Minute<=state.Minute);
            if (record==null || book.FindScene(record.SceneId) is not { } site || site.ViewpointId!=actor ||
                !PassageSafety.Allows(book,here,state,role.Task)) continue;
            bool Completes(StoryAction action) => action.Team is { Kind:"contribute" } t &&
                t.Project==role.Project && t.Role==role.Role;
            var choices=site.Id==here.Id && !(state.Minute<role.AvailableFrom) ? current : site.Actions;
            var match=choices.Where(Completes).Take(2).ToArray();
            yield return new(role.Task,site,match is [var method] ? method : null,
                role.AvailableFrom ?? state.Minute,role.Deadline!.Value,role.Priority ?? 1,role);
        }
        foreach (var promise in Negotiations.Known(state,actor).Where(p=>p.Debtor==actor && p.Status=="accepted" &&
            p.Deadline>=state.Minute && roles.All(t=>t.AgreementId!=p.Origin)).Take(AgendaLimit+1))
        {
            if (!PassageSafety.Allows(book,here,state,promise.Terms)) continue;
            var matches=current.Where(a=>a.Team==null && (StoryEngine.MatchAction([a],promise.Terms)==a.Id ||
                promise.ResultFact!=null && a.Add.Contains(promise.ResultFact))).Take(2).ToArray();
            yield return new(promise.Terms,here,matches is [var method] ? method : null,
                state.Minute,promise.Deadline!.Value,1);
        }
    }

    public static ScheduleAdvice? Agenda(BookEdition book,Reading state,string? work=null)
    {
        if (book.FormatVersion<23 || book.FindScene(state.SceneId)?.At(state) is not { } here ||
            !ReaderIntentions.Available(here,state) || state.Turns.Count>4096) return null;
        return CombinedAgenda(book,state,here,work,StoryEngine.Available(book,state),includeSingle:true);
    }

    public static ScheduleAdvice? AgendaQuestion(BookEdition book,Reading state,string request,
        IReadOnlyList<StoryAction>? now=null)
    {
        if (book.FormatVersion<23 || request.Length is <8 or >400 || state.Turns.Count>4096 ||
            book.FindScene(state.SceneId)?.At(state) is not { } here || !ReaderIntentions.Available(here,state)) return null;
        string text=StoryEngine.MatchText(request);
        bool ask=text is "what is my schedule" or "what s my schedule" or "what should i do first" or
            "how should i plan my day" or "what is my agenda" or "what s my agenda" or "plan my day" or
            "what is the best order" or "which commitment should i keep";
        if (!ask && !text.StartsWith("can i ",StringComparison.Ordinal) &&
            !text.StartsWith("do i have time to ",StringComparison.Ordinal) &&
            !text.StartsWith("how can i ",StringComparison.Ordinal)) return null;
        ask|=text.Contains("commitments",StringComparison.Ordinal) || text.Contains("appointments",StringComparison.Ordinal) ||
            text.Contains("obligations",StringComparison.Ordinal) || text.Contains("deadlines",StringComparison.Ordinal);
        if (!ask && (!text.Contains(" and ",StringComparison.Ordinal) || state.SocialHistory.Count==0)) return null;
        var current=now ?? StoryEngine.Available(book,state);
        if (StoryEngine.MatchAction(current,request)!=null) return null;
        string? work=null;
        if (ScheduleQuestion().Match(text) is { Success:true } parts)
        {
            var first=parts.Groups["work"].Value;
            if (first.StartsWith("finish ",StringComparison.Ordinal)) first=first[7..];
            if (current.Any(a=>ReaderIntentions.FitsActivity(a,first))) work=first;
        }
        if (!ask)
        {
            var matches=Accepted(book,state,here,current).Take(AgendaLimit+1).Count(d=>
            {
                var name=StoryEngine.MatchText(d.Task);
                return Mentions(text,name) || Mentions(text,name.Split(" for ",2)[0]);
            });
            if (matches<(work==null ? 2 : 1)) return null;
        }
        var advice=CombinedAgenda(book,state,here,work,current,includeSingle:ask);
        if (advice is { Options.Count:0 }) throw new InvalidOperationException(advice.Reason);
        return advice;
    }

    private static ScheduleAdvice? CombinedAgenda(BookEdition book,Reading state,Scene here,string? work,
        IReadOnlyList<StoryAction> current,bool includeSingle=false)
    {
        var duties=Accepted(book,state,here,current).Take(AgendaLimit+1).OrderBy(d=>d.Deadline).ToArray();
        if (duties.Length==0 || !includeSingle && duties is [{ Team.AvailableFrom:null }]) return null;
        if (duties.Length>AgendaLimit) return new(false,0,0,0,0,0,duties[0].Deadline,0,[],
            "There are more than six timed commitments. Review the nearest deadlines individually.")
            { Conflicts=["Too many deadlines to compare safely."] };
        bool Legal(StoryAction a) => StoryEngine.MatchAction(current,a.Label)==a.Id &&
            PassageSafety.Allows(book,here,state,a.Label);
        StoryAction? job=null;
        if (work!=null)
        {
            var matches=current.Where(a=>ReaderIntentions.FitsActivity(a,StoryEngine.MatchText(work)) && Legal(a)).Take(2).ToArray();
            if (matches is not [var task]) return null;
            job=task;
        }
        var estimate=job?.Forecast?.Schedule;
        int overhead=estimate==null ? 0 : estimate.Total-estimate.WorkMinutes;
        int duration=job==null ? 0 : WorldRules.Duration(here,job);
        var routes=new Dictionary<(string,string),Route?>();
        Route? Between(string from,string to)
        {
            if (!routes.TryGetValue((from,to),out var route))
                routes[(from,to)]=route=Travel(book,state,here,from,to,current);
            return route;
        }
        // Bound search to at most 1,957 prefixes. Waiting for an appointment
        // can absorb earlier work, so keep both the earliest actual finish
        // and the accumulated duration excluding waits.
        var order=new int[duties.Length];
        int[] best=[];
        int score=0,slack=0;
        long finish=long.MaxValue;
        void Visit(int mask,int count,string at,int value,long earliest,long effort,int spare)
        {
            if (value>score || value==score && (count>best.Length || count==best.Length &&
                (spare>slack || spare==slack && earliest<finish)))
            {
                best=order[..count];
                score=value;
                finish=earliest;
                slack=spare;
            }
            for (int i=0;i<duties.Length;i++)
            {
                var duty=duties[i];
                if ((mask & (1<<i))!=0 || duty.Method==null || duty.Minutes is <0 or >525600 ||
                    Between(at,duty.Site.Id) is not { } route) continue;
                long end=Math.Max(earliest+route.Minutes,duty.Earliest)+duty.Minutes;
                if (end>duty.Deadline) continue;
                long cost=effort+route.Minutes+duty.Minutes;
                order[count]=i;
                Visit(mask|(1<<i),count+1,duty.Site.Id,value+duty.Priority,end,cost,
                    Math.Min(spare,(int)(duty.Deadline-state.Minute-cost)));
            }
        }
        Visit(0,0,here.Id,0,state.Minute,0,int.MaxValue);
        var skipped=duties.Where((_,i)=>!best.Contains(i)).ToArray();
        int allowance=best.Length==0 || skipped.Length>0 ? 0 : Math.Max(0,slack-overhead);
        int workNow=Math.Min(duration,allowance);
        int time=state.Minute+(workNow>0 ? overhead+workNow : 0);
        string site=here.Id;
        var steps=new List<AgendaStep>();
        foreach (int i in best)
        {
            var duty=duties[i];
            var trip=Between(site,duty.Site.Id)!;
            int start=Math.Max(time+trip.Minutes,duty.Earliest);
            time=start+duty.Minutes;
            steps.Add(new(duty.Task,trip.Minutes,start,time,duty.Deadline));
            site=duty.Site.Id;
        }
        var options=new List<string>();
        var reasons=new List<string>();
        if (skipped.Length>0)
        {
            var missing=skipped.Where(d=>d.Method==null || Between(here.Id,d.Site.Id)==null).ToArray();
            if (missing.Length>0)
                reasons.Add("No confirmed way to complete "+string.Join(", ",missing.Select(d=>d.Task))+" from here.");
            if (skipped.Length>missing.Length)
                reasons.Add("The deadlines conflict. Protect the higher-priority commitments first.");
            reasons.Add("At risk — "+string.Join(", ",skipped.Select(d=>d.Task))+".");
            var repairs=current.Where(a=>a.Team is { Kind:"extend" or "delegate" or "withdraw" or "refuse" } t &&
                duties.Any(d=>d.Team?.Project==t.Project && d.Team.Role==t.Role) && Legal(a))
                .OrderBy(a=>a.Team!.Kind switch { "extend"=>0,"delegate"=>1,_=>2 })
                .ThenBy(a=>duties.First(d=>d.Team?.Project==a.Team!.Project && d.Team.Role==a.Team.Role).Priority)
                .DistinctBy(a=>a.Team!.Kind).Take(3);
            options.AddRange(repairs.Select(a=>a.Label));
        }
        else if (job!=null)
        {
            if (workNow>0) options.Add(workNow==duration ? job.Label :
                $"{job.Label} for {workNow} "+(workNow==1 ? "minute" : "minutes"));
            if (overhead>0) reasons.Add($"Allow {overhead} min for preparation, travel and interruptions.");
            reasons.Add(workNow==duration ? $"All {duration} min of work fit." :
                workNow==0 ? "Postpone the work until after the appointments." :
                $"Do {workNow} min of work now and save {duration-workNow} min for later.");
        }
        if (best.Length>0)
        {
            var first=duties[best[0]];
            if (Between(here.Id,first.Site.Id)?.First is { } route) options.Add(route);
            else if (first.Earliest>state.Minute)
                options.Add($"wait {Math.Min(1440,first.Earliest-state.Minute)} minutes");
            else if (first.Method!=null && Legal(first.Method)) options.Add(first.Method.Label);
            reasons.Add(string.Join(" → ",steps.Select(s=>$"{s.Task} ({s.TravelMinutes} min travel, "+
                $"minutes {s.Start}–{s.Finish}, due {s.Deadline})"))+".");
        }
        if (skipped.Length>0) reasons.Add("Renegotiate, delegate or withdraw where possible. No commitment has changed.");
        return new(skipped.Length==0 && duration==workNow,duration,steps.Sum(s=>s.TravelMinutes),
            estimate?.PreparationMinutes ?? 0,estimate?.ReserveMinutes ?? 0,steps.Sum(s=>s.Finish-s.Start),
            duties[0].Deadline,skipped.Length==0 ? slack-overhead-duration : -1,
            options.Distinct().Take(4).ToArray(),string.Join(" ",reasons))
            { Itinerary=steps,Conflicts=skipped.Select(d=>d.Task).ToArray(),WorkNow=workNow };
    }
}
