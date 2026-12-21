using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class GoalPlanning
{
    [GeneratedRegex(@"^(?:can i |do i have time to |is there time to )(?<work>.+?)(?: and (?:still )?(?:(?:get|be|make it) back (?:in time )?to |have time to )?| in time to | before (?:i (?:need|have) to )?)(?<duty>.+)$",RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ScheduleQuestion();

    [GeneratedRegex(@"^(?:can i |do i have time to |is there time to )(?<work>.+?) and (?:still )?(?:get back to |return to |be back at )(?<target>.+?) (?:within|in) (?<minutes>[\w ]+) minutes?$",RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex JourneyQuestion();

    [GeneratedRegex(@"^(?:can i |do i have time to |is there time to )(?<work>.+?) (?:(?:within|in) (?<minutes>[\w -]+) minutes?|(?<by>before|by) (?<time>noon|midnight|\d{1,2}:\d\d))$",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex FinishQuestion();

    private static int? Budget(Reading state,string words)
    {
        var amount=StatementMeaning.Numbers(StoryEngine.MatchText(words).Split(' ')).Take(2).ToArray();
        return amount is [var value] && int.TryParse(value,out int minutes) && minutes is >=1 and <=1440 &&
            minutes<=int.MaxValue-state.Minute ? minutes : null;
    }

    private sealed record Route(int Minutes,string? First);
    internal static string? ReturnStep(BookEdition book,Reading state,Scene here,string to,
        IReadOnlyList<StoryAction> current) => Travel(book,state,here,here.Id,to,current)?.First;
    internal static ScheduleAdvice? Commitment(BookEdition book,Reading state,Scene here,string work,
        IReadOnlyList<string> remaining,IReadOnlyList<StoryAction> current)
    {
        if (book.FormatVersion>=23 && CombinedAgenda(book,state,here,work,current) is { } combined)
            return combined;
        // A private agreement only constrains a plan which explicitly
        // includes that commitment. Resolve authored IDs and aliases too.
        foreach (var role in Assignments(state,here.ViewpointId).Where(r=>r.Deadline>state.Minute)
            .OrderBy(r=>r.Deadline).Take(16))
        {
            var record=state.SocialHistory.FindLast(s=>s.ActorId==here.ViewpointId && s.Team?.Role==role.Role &&
                s.Team.Project==role.Project && s.Revision<=state.Revision && s.Minute<=state.Minute);
            if (record==null || book.FindScene(record.SceneId) is not { } site || site.ViewpointId!=here.ViewpointId)
                continue;
            var methods=site.Actions.Where(a=>a.Team is { Kind:"contribute" } t && t.Project==role.Project &&
                t.Role==role.Role).Take(2).ToArray();
            if (methods is not [var method] || !remaining.Skip(1).Any(step=>
                StoryEngine.MatchAction(methods,step)==method.Id || Named(StoryEngine.MatchText(step),StoryEngine.MatchText(role.Task))))
                continue;
            if (Schedule(book,state,$"Can I {work} and still get back in time to {role.Task}?",current) is { } advice)
                return advice;
        }
        return null;
    }
    private sealed record Duty(Scene Site,int Minutes,int Deadline,string? Local,TeamState? Assignment=null);
    private static bool Named(string text,string terms) => terms == text ||
        terms.StartsWith(text + " for ",StringComparison.Ordinal) ||
        terms.StartsWith(text + " until ",StringComparison.Ordinal);

    // Time only familiar journeys. The first step must be available here.
    // Later edges were actually taken by this viewpoint. Never inspect a
    // remote inventory, a different character's route or an unseen opening.
    private static Route? Travel(BookEdition book,Reading state,Scene here,string from,string to,
        IReadOnlyList<StoryAction> current)
    {
        if (from==to) return new(0,null);
        var history=state.Turns.TakeLast(128).Where(t => t.Revision<=state.Revision &&
            t.FromSceneId!=t.SceneId && book.FindScene(t.FromSceneId)?.ViewpointId==here.ViewpointId &&
            book.FindScene(t.SceneId)?.ViewpointId==here.ViewpointId)
            .ToLookup(t => t.FromSceneId,StringComparer.Ordinal);
        var queue=new PriorityQueue<(string Scene,string? First,int Steps),(int Minutes,int Order)>();
        var seen=new HashSet<(string,int)>();
        int serial=0;
        queue.Enqueue((from,null,0),(0,serial++));
        while (queue.TryDequeue(out var visit,out var priority))
        {
            if (!seen.Add((visit.Scene,visit.Steps))) continue;
            if (visit.Scene == to) return new(priority.Minutes,visit.First);
            if (visit.Steps>=MaxDepth || serial>=MaxNodes || book.FindScene(visit.Scene) is not { } site) continue;
            bool initial=site.Id == here.Id && visit.Steps == 0;
            var choices=initial ? current : site.Actions.Concat(book.Rules.Where(r=>r.AppliesTo(site)).Select(r=>r.Action))
                .Where(a=>history[site.Id].Any(t=>t.ActionId==a.Id && t.SceneId==a.To));
            foreach (var route in choices)
            {
                if (route.To == null || route.To == visit.Scene ||
                    book.FindScene(route.To) is not { Ending:false, Interventions.Count:0 } target ||
                    target.ViewpointId != here.ViewpointId ||
                    initial && (StoryEngine.MatchAction(current,route.Label) != route.Id ||
                        !PassageSafety.Allows(book,here,state,route.Label))) continue;
                if (!initial && (route.Requires.Concat(route.Forbids).Any(f =>
                    !book.FactsById.TryGetValue(f,out var fact) || !FactVisibility.ForViewpoint(fact,here)) ||
                    !StoryEngine.IsEligible(route,state.Facts.ToHashSet(StringComparer.Ordinal)))) continue;
                var minutes=priority.Minutes+(long)WorldRules.Duration(site,route);
                if (minutes>525600) continue;
                queue.Enqueue((target.Id,visit.First ?? route.Label,visit.Steps+1),((int)minutes,serial++));
                if (serial>=MaxNodes) break;
            }
        }
        return null;
    }

    private static IEnumerable<Duty> Obligations(BookEdition book,Reading state,Scene here,string text,
        IReadOnlyList<StoryAction> current)
    {
        string actor=here.ViewpointId;
        foreach (var role in Assignments(state,actor).Take(16))
        {
            if (role.Deadline is not int deadline || deadline <= state.Minute ||
                !Named(text,StoryEngine.MatchText(role.Task))) continue;
            var record=state.SocialHistory.FindLast(s=>s.ActorId==actor && s.Team?.Role==role.Role &&
                s.Team.Project==role.Project && s.Revision<=state.Revision && s.Minute<=state.Minute);
            if (record==null || book.FindScene(record.SceneId) is not { } site || site.ViewpointId!=actor) continue;
            var methods=(site.Id==here.Id ? current : site.Actions).Where(a=>a.Team is { Kind:"contribute" } t &&
                t.Project==role.Project && t.Role==role.Role).Take(2).ToArray();
            if (methods is [var method])
                yield return new(site,WorldRules.Duration(site,method),deadline,
                    here.Id==site.Id ? method.Label : null,role);
        }
        foreach (var promise in Negotiations.Known(state,actor).Where(p=>p.Debtor==actor && p.Status=="accepted" &&
            p.Deadline>state.Minute && Named(text,StoryEngine.MatchText(p.Terms))).Take(16))
        {
            var id=StoryEngine.MatchAction(current,promise.Terms);
            if (current.FirstOrDefault(a=>a.Id==id && a.Team==null) is { } task)
                yield return new(here,WorldRules.Duration(here,task),promise.Deadline!.Value,task.Label);
        }
    }

    public static ScheduleAdvice? Schedule(BookEdition book,Reading state,string request,IReadOnlyList<StoryAction>? now=null)
    {
        if (book.FormatVersion>=23 && AgendaQuestion(book,state,request,now) is { } agenda) return agenda;
        if (book.FormatVersion < 21 || request.Length is < 12 or > 400 || state.Turns.Count>4096 ||
            book.FindScene(state.SceneId)?.At(state) is not { } here || !ReaderIntentions.Available(here,state)) return null;
        string text=StoryEngine.MatchText(request);
        if (!text.StartsWith("can i ",StringComparison.Ordinal) && !text.StartsWith("do i have time to ",StringComparison.Ordinal)
            && !text.StartsWith("is there time to ",StringComparison.Ordinal)) return null;
        var current=now ?? StoryEngine.Available(book,state);
        if (JourneyQuestion().Match(text) is { Success:true } trip && Budget(state,trip.Groups["minutes"].Value) is int budget)
            return RoundTrip(book,state,here,trip.Groups["work"].Value,trip.Groups["target"].Value,current,budget);
        string first;
        Duty duty;
        if (FinishQuestion().Match(request.Trim().TrimEnd('?','.','!')) is { Success:true } deadline)
        {
            first=StoryEngine.MatchText(deadline.Groups["work"].Value);
            int? end=deadline.Groups["time"].Success ?
                ReaderIntentions.Deadline(book,state,deadline.Groups["time"].Value) -
                    (deadline.Groups["by"].Value.Equals("before",StringComparison.OrdinalIgnoreCase) ? 1 : 0) :
                state.Minute+Budget(state,deadline.Groups["minutes"].Value);
            if (end == null) return null;
            duty=new(here,0,end.Value,null);
        }
        else
        {
            var parsed=ScheduleQuestion().Match(text);
            if (!parsed.Success) return null;
            first=parsed.Groups["work"].Value;
            var duties=Obligations(book,state,here,parsed.Groups["duty"].Value,current).Take(2).ToArray();
            if (duties is not [var match]) return null;
            duty=match;
        }
        if (first.StartsWith("finish ",StringComparison.Ordinal)) first=first[7..];
        var jobs=current.Where(a=>a.Timing?.Activity != null && ReaderIntentions.FitsActivity(a,first)).Take(2).ToArray();
        if (jobs is not [var work] || StoryEngine.MatchAction(current,work.Label)!=work.Id ||
            !PassageSafety.Allows(book,here,state,work.Label)) return null;
        var route=Travel(book,state,here,here.Id,duty.Site.Id,current);
        if (route==null) return null;
        int duration=WorldRules.Duration(here,work);
        var estimate=work.Forecast?.Schedule;
        int reserve=estimate?.ReserveMinutes ?? 0;
        int preparation=estimate?.PreparationMinutes ?? 0;
        int travel=route.Minutes + (estimate?.TravelMinutes ?? 0) + (estimate?.ReturnMinutes ?? 0);
        if (duty.Minutes>525600) return null;
        int slack=duty.Deadline-state.Minute-duration-travel-preparation-reserve-duty.Minutes;
        var known = ReaderIntentions.DueMinute(here,state);
        var decision = StoryTime.DecisionMinute(book,here,state);
        if (decision != null && (known == null || decision<known)) known=decision;
        // Only a routine the actor has already noticed can be predicted.
        foreach (var seen in state.ClockHistory.TakeLast(64).Where(c => c.SceneId == here.Id &&
            c.ActorId == here.ViewpointId && c.Interrupted && c.Minute<=state.Minute))
        {
            if (book.Calendar?.Routines.FirstOrDefault(r=>r.Id==seen.Key && r.SceneId==here.Id) is not
                { Interval:>0, Interrupt:true } routine) continue;
            long next=seen.Minute+((state.Minute-(long)seen.Minute)/routine.Interval+1)*routine.Interval;
            if (next < (known ?? int.MaxValue)) known=(int)next;
        }
        bool interruption=known<state.Minute+(long)duration;
        bool feasible=slack>=0 && !interruption;
        int partial=Math.Min(slack+duration, (known ?? int.MaxValue)-state.Minute);
        var costs=new List<string> { $"{duration} min of work" };
        if (preparation>0) costs.Add($"{preparation} min to prepare");
        if (travel>0) costs.Add($"{travel} min of travel");
        if (reserve>0) costs.Add($"{reserve} min for possible interruptions");
        if (duty.Minutes>0) costs.Add($"{duty.Minutes} min for the commitment");
        string reason=string.Join(", ",costs)+$". You have {duty.Deadline-state.Minute} min left. ";
        var options=new List<string>();
        if (feasible)
        {
            reason+=slack==0 ? "Starting now leaves no time to spare." : $"Starting now leaves {slack} min to spare.";
            options.Add(work.Label);
        }
        else
        {
            reason+=interruption ? "A known decision falls during the work." :
                $"Finishing first would miss the deadline by {-slack} min.";
            if (partial>0 && partial<duration)
            {
                reason+=$" You can do {partial} min now and resume later.";
                options.Add($"{work.Label} for {partial} "+(partial==1 ? "minute" : "minutes"));
            }
            else reason+=duty.Assignment!=null ? " Postpone the work or renegotiate the commitment." :
                " You would need to allow more time.";
        }
        var alternative=route.First ?? duty.Local;
        if (alternative!=null && StoryEngine.MatchAction(current,alternative)!=null &&
            PassageSafety.Allows(book,here,state,alternative)) options.Add(alternative);
        if (!feasible && duty.Assignment is { } active)
            options.AddRange(current.Where(c=>c.Team?.Kind is "counter" or "withdraw" or "renew" &&
                c.Team.Project==active.Project && c.Team.Role==active.Role &&
                PassageSafety.Allows(book,here,state,c.Label)).Select(c=>c.Label).Except(options).Take(4-options.Count));
        return new(feasible,duration,travel,preparation,reserve,duty.Minutes,duty.Deadline,slack,options,reason);
    }

    private static ScheduleAdvice? RoundTrip(BookEdition book,Reading state,Scene here,string first,string name,
        IReadOnlyList<StoryAction> current,int budget)
    {
        if (name.StartsWith("the ",StringComparison.Ordinal)) name=name[4..];
        var origin=StoryEngine.MatchText(here.Location);
        if (name.Length==0 || name!=origin && !origin.EndsWith(" " + name,StringComparison.Ordinal)) return null;
        var parts=first.Split(" and ",StringSplitOptions.RemoveEmptyEntries);
        foreach (var verb in new[] {"check","inspect","look"})
        foreach (var prep in new[] {"under","underneath","beneath"})
        {
            var prefix=$"{verb} both inside and {prep} ";
            if (!first.StartsWith(prefix,StringComparison.Ordinal)) continue;
            string item=first[prefix.Length..];
            parts=["inspect " + item,"look under " + item];
        }
        if (parts.Length is <1 or >2) return null;
        var seen=state.Turns.TakeLast(128).Where(t=>t.Revision<=state.Revision &&
            book.FindScene(t.FromSceneId)?.ViewpointId==here.ViewpointId).Select(t=>t.FromSceneId).Distinct();
        var plans=new List<ScheduleAdvice>();
        foreach (var site in seen.Take(32).Select(book.FindScene).OfType<Scene>().Where(s=>s.Id!=here.Id))
        {
            int work=0;
            var used=new HashSet<string>();
            foreach (var step in parts)
            {
                string? noun=InspectionObject(step);
                var job=site.Actions.Where(a=>a.To==null && (a.Inspection!=null || a.Carrier?.Kind=="inspect") &&
                    (a.Aliases.Append(a.Label).Any(s=>StoryEngine.MatchText(s)==step) || Inspect(a,site,noun)) &&
                    (state.Turns.TakeLast(128).Any(t=>t.FromSceneId==site.Id && (t.ActionId==a.Id ||
                        t.Offered?.Contains(a.Id)==true)) || WorldRules.CanSense(site,here.ViewpointId,"sight") &&
                        (Inspect(a,site,noun) || a.Inspection?.ItemId != null &&
                            site.InitialPlacements.Any(p=>p.Id==a.Inspection.ItemId && Mentions(step,p.Name))))).Take(2).ToArray();
                if (job is not [var one] || !used.Add(one.Id) || one.Minutes>525600) {work=-1;break;}
                work+=one.Minutes;
            }
            if (work<0) continue;
            var outward=Travel(book,state,here,here.Id,site.Id,current);
            var back=Travel(book,state,here,site.Id,here.Id,current);
            if (outward?.First==null || back==null) continue;
            int trip=outward.Minutes+back.Minutes;
            int slack=budget-work-trip;
            string reason=$"The familiar route takes {trip} min in both directions together, with {work} min to inspect. " +
                (slack>=0 ? $"{slack} min to spare if the place is unchanged." :
                    $"This would take {-slack} min too long. Postpone the visit or allow more time.");
            plans.Add(new(slack>=0,work,trip,0,0,0,state.Minute+budget,slack,[outward.First],reason));
        }
        return plans.MinBy(p=>p.WorkMinutes+p.TravelMinutes);
    }
}
