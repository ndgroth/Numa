namespace Numa.Core;

// A forecast is an estimate unless the author explicitly makes the
// chosen option occupy its performer. Reservations live on the occurrence
// so save, rewind and replay all use the same timeline as appointments.
public sealed record ForecastExecution
{
    public int GraceMinutes { get; init; }
    public string? DelegateId { get; init; }
    public bool Interruptible { get; init; }
    public string? VisibleStart { get; init; }
    public string? VisibleProgress { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WorkChange>? Rework { get; init; }

    internal void Validate(BookEdition book,StoryEventRule rule,Scene site)
    {
        bool Invalid(string? s) => s!=null && (s.Length is <3 or >500 || s.Trim()!=s || s.Any(char.IsControl) ||
            s==rule.Intention || rule.Discoveries.Any(d=>d.Text==s));
        bool LocalAction(string id) => site.Actions.Any(a=>a.Id==id) ||
            book.Rules.Any(r=>r.Action.Id==id && r.AppliesTo(site));
        if (Rework!=null && (book.FormatVersion<23 || Rework.Count is <1 or >12 || Rework.Any(r=>r==null ||
            r.Minutes<1 || r.Minutes>rule.Forecast!.Schedule!.WorkMinutes || Invalid(r.Visible) ||
            (r.ActionId==null)==(r.EventId==null) || r.ActionId!=null && !LocalAction(r.ActionId) ||
            r.EventId!=null && (!book.EventsById.TryGetValue(r.EventId,out var trigger) ||
                trigger.SiteSceneId!=site.Id || trigger.PlanId==rule.PlanId) ||
            r.InspectActionId!=null && (r.ActionId==r.InspectActionId || !LocalAction(r.InspectActionId))) ||
            Rework.DistinctBy(r=>(r.ActionId,r.EventId)).Count()!=Rework.Count))
            throw new BookValidationException($"'{rule.Id}' needs a local format 23 work change and bounded repeat time.");
        if (book.FormatVersion<22 || GraceMinutes is <0 or >525600 || Invalid(VisibleStart) || Invalid(VisibleProgress) ||
            rule.Initiative!=null || rule.Contest!=null || rule.Strategy!=null || rule.Appointment!=null ||
            rule.ActorId==site.ViewpointId || !site.People.Any(p=>p.Id==rule.ActorId) ||
            DelegateId is { } helper && (helper==rule.ActorId || helper==site.ViewpointId ||
                !site.People.Any(p=>p.Id==helper) || rule.ActorKnows.Count!=0 || rule.ActorBelieves!=null ||
                rule.RelationshipRequires!=null || rule.AfterDevelopment!=null || rule.Exchange!=null ||
                rule.Practice!=null || rule.Reactions!=null || rule.Fulfils!=null || rule.Forecast!.Learns ||
                rule.SituationChanges.Count!=0 || rule.SituationRequires.Count!=0))
            throw new BookValidationException($"'{rule.Id}' needs a format 22 local worker, bounded delay and observations, and a distinct local delegate only for impersonal work.");
    }

    internal AppointmentDecision? Reserve(BookEdition book,Reading state,StoryEventRule rule,StoryOccurrence occurrence)
    {
        var schedule=rule.Forecast!.Schedule!;
        var site=book.ScenesById[rule.SiteSceneId];
        int now=occurrence.DueMinute;
        int requested=occurrence.Bookings?.FirstOrDefault()?.Requested ?? now;
        int latest=(int)Math.Min(int.MaxValue,requested+(long)GraceMinutes);
        int? Free(string worker,int deadline) =>
            book.Schedules!.ForecastStart(book,state,worker,site,occurrence,schedule,deadline) is int start &&
            schedule.CanFinish(state,rule,worker,requested,start) ? start : null;
        int? earliest=Free(rule.ActorId,latest);
        if (earliest==now) return new(state.Revision,rule.ActorId,requested,now,now+schedule.Total,"working");
        if (DelegateId is { } helper && Free(helper,now)==now &&
            CharacterReality.InEncounter(site,state,helper))
            return new(state.Revision,helper,requested,now,now+schedule.Total,"delegated");
        if (earliest>now && occurrence.Bookings?.Count is not >=24)
            return new(state.Revision,rule.ActorId,requested,now,earliest.Value,"postponed");
        return null;
    }
}

// This is a private projection for engine and author diagnostics. The
// reader gets only separately authored, currently observable details.
public sealed record CharacterWork(string RuleId,string ActorId,int Start,int Due,string Phase,int Worked,int Remaining);

public static partial class CharacterSchedules
{
    public static CharacterWork? Work(BookEdition book,Reading state,string actorId)
    {
        if (book.FormatVersion<22 || book.Schedules?.Scheduled(actorId)!=true) return null;
        var job=state.Events.FindLast(e=>e.Outcome==EventOutcome.Pending && e.Bookings?.LastOrDefault() is
            { Status:"working" or "delegated" or "resumed" } last && last.ActorId==actorId &&
            last.Revision<=state.Revision && state.Minute<last.Due && book.EventsById[e.RuleId].Forecast?.Schedule?.Execution!=null);
        if (job?.Bookings is not { Count:>0 } bookings) return null;
        var plan=book.EventsById[job.RuleId].Forecast!.Schedule!;
        var start=bookings.First(b=>b.Status!="postponed").Start;
        if (state.Minute<start) return null;
        var current=bookings[^1];
        int elapsed=plan.Total-(current.Due-Math.Max(state.Minute,current.Start));
        int onSite=elapsed-plan.PreparationMinutes-plan.TravelMinutes;
        int worked=Math.Clamp(onSite,0,plan.WorkMinutes);
        string phase=state.Minute<current.Start ? "paused" : elapsed<plan.PreparationMinutes ? "preparing" :
            onSite<0 ? "travelling" : worked<plan.WorkMinutes ? "working" :
            onSite<plan.WorkMinutes+plan.ReturnMinutes ? "returning" : "reserve";
        return new(job.RuleId,actorId,start,current.Due,phase,worked,plan.WorkMinutes-worked);
    }

    internal static IEnumerable<string> Observations(BookEdition book,Scene scene,Reading state)
    {
        if (state.SceneId!=scene.Id || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            !WorldRules.CanSense(scene,scene.ViewpointId,"sight")) yield break;
        foreach (var person in scene.Canonical.People)
        {
            if (Work(book,state,person.Id) is not { Phase:"preparing" or "working" } current ||
                !CharacterReality.InEncounter(scene,state,person.Id) || CharacterReality.Masked(scene,state,person.Id) ||
                !Attention.Sightline(scene,person.Id,scene.ViewpointId)) continue;
            var rule=book.EventsById[current.RuleId];
            if (rule.SiteSceneId!=scene.Id || rule.ActorId!=person.Id) continue;
            var execution=rule.Forecast!.Schedule!.Execution!;
            var correction=state.Events.FindLast(e=>e.RuleId==rule.Id && e.Outcome==EventOutcome.Pending)?.Reviews?
                .LastOrDefault(r=>r.Revision==state.Revision && r.Noticed && r.Lost>0);
            if (correction!=null && execution.Rework?[correction.Index].Visible is { } repeated)
            {
                if (PassageSafety.Allows(book,scene,state,repeated)) yield return repeated;
                continue;
            }
            string? line=current.Worked==0 ? execution.VisibleStart : execution.VisibleProgress;
            if (line!=null && !state.Turns.TakeLast(8).Any(t=>t.Minute>=current.Start && t.SceneId==scene.Id &&
                    t.Passage.Contains(line,StringComparison.Ordinal)) &&
                PassageSafety.Allows(book,scene,state,line)) yield return line;
        }
    }
}
