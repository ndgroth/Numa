using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed record StoryTrigger(string SceneId, string ActionId)
{
    internal bool Matches(Turn turn) => SceneId == turn.FromSceneId && ActionId == turn.ActionId;
}

public sealed record EventDiscovery(string SceneId, string Text, List<string>? Requires = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Interrupt { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Sense { get; init; }

    internal bool Perceptible(Scene scene, string actor) =>
        Sense == null || WorldRules.CanSense(scene,actor,Sense);
}
public sealed record EventHint(int WithinMinutes,string Sense,string Text,string Evidence);
public sealed record EventContest(string Resource,int Priority);
public sealed record Fulfilment(string Creditor,string Action);
public sealed record RecurringChange(string Subject,int EveryMinutes,int Occurrences,string? WhileEnvironment=null);

public sealed record StoryEventRule(string Id, StoryTrigger? Trigger, string ActorId, string SiteSceneId, string Intention)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SiteRoutine? Routine { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Initiative? Initiative { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Appointment? Appointment { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StrategyStep? Strategy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlanForecast? Forecast { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EventExpectation? Expectation { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Fulfilment? Fulfils { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ConversationBeat>? Exchange { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public EventContest? Contest { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public RecurringChange? Recurrence { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? AfterEvent { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SituationRequirement? Crossing { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PlanPreference? Preference { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public EventPractice? Practice { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<EventReaction>? Reactions { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public EventHint? Hint { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlanId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SocialRequirement? RelationshipRequires { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AccountRequirement? ActorBelieves { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AfterDevelopment { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WhenEnvironment { get; init; }
    public IReadOnlyList<SituationRequirement> SituationRequires { get; init; } = [];
    public IReadOnlyList<SituationChange> SituationChanges { get; init; } = [];
    public bool LocationIndependent { get; init; }
    public int Delay { get; init; }
    public int? AtMinute { get; init; }
    public int Repetitions { get; init; } = 1;
    public List<StoryTrigger> AlsoTriggeredBy { get; init; } = [];
    public List<string> OnEntry { get; init; } = [];
    public List<StoryTrigger> ResetBy { get; init; } = [];
    public List<string> Requires { get; init; } = [];
    public List<string> Forbids { get; init; } = [];
    public List<string> Maintain { get; init; } = [];
    public List<string> ActorKnows { get; init; } = [];
    public List<string> Add { get; init; } = [];
    public List<string> Remove { get; init; } = [];
    public bool Permanent { get; init; }
    public List<string> Witnesses { get; init; } = [];
    public List<EventDiscovery> Discoveries { get; init; } = [];
    public StoryTrigger? Opportunity { get; init; }
    public string? Evidence { get; init; }
    public string? Topic { get; init; }
}

public enum EventOutcome { Counting, Pending, Applied, Cancelled, Reset }

public sealed record PlanDecision(int Revision, string RuleId, bool Feasible, string Reason)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ExpectedValue { get; init; }
}

public sealed record StoryOccurrence(string RuleId, int CauseRevision, int CauseMinute, int DueMinute,
    string CauseActor, List<string> Witnesses)
{
    // Private evidence from an actual attempt at the station. A cancellation
    // alone says nothing about whether anyone was there to notice a problem.
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    internal bool NoticedMissingTool { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? EarlierResponse { get; init; }
    // The list position is a stable causal reference. Execution can occur
    // in a different order because of contests, travel or postponements.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ResolutionOrder { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InitialRule { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AppointmentDecision>? Bookings { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WorkReview>? Reviews { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int Cycle { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? ParentOccurrence { get; init; }
    // A source inquiry can lead to different decisions at the same time.
    // Preserve the actual receipt even when the reading is saved mid-plan.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ConsultationIndex { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? RelayIndex { get; init; }
    public EventOutcome Outcome { get; init; }
    public int? ResolvedRevision { get; init; }
    public int? ResolvedMinute { get; init; }
    public List<int>? ContributingRevisions { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PlanDecision>? Decisions { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AmbitionPreparation? Preparation { get; init; }
}

public static class StoryEvents
{
    internal static bool InTransit(BookEdition book, Scene origin, string? destinationId) =>
        book.FormatVersion >= 25 && destinationId != null && destinationId != origin.Id;

    // Effects of a long choice happen on completion. An earlier initiative
    // cannot use information about to be disclosed, moved or handed over.
    // Explicitly timed actions already pass through their own checkpoints.
    internal static Reading? BeforeCompletion(BookEdition book, Scene origin, Scene destination, Reading before, int duration,
        bool leavingSite = false)
    {
        int finish = before.Minute + duration;
        if (book.FormatVersion < 18 || duration < 2 || !before.Events.Exists(e =>
            e.Outcome == EventOutcome.Pending && e.DueMinute < finish &&
            (book.FormatVersion >= 25 || book.EventsById[e.RuleId].Initiative != null ||
                ExecutesWork(book,book.EventsById[e.RuleId])))) return null;
        var turn = new Turn { Revision=before.Revision+1, Minute=finish-1, FromSceneId=origin.Id,
            SceneId=origin.Id, Location=origin.Location, ActionId="initiative:elapsed" };
        var elapsed = before with { Revision=turn.Revision, Minute=turn.Minute, Turns=[..before.Turns,turn] };
        return Advance(book,origin,origin,elapsed,duringAction:true,
            travelling:leavingSite || InTransit(book,origin,destination.Id), completedHistory:before) with
            { Revision=before.Revision, Minute=before.Minute, Turns=before.Turns };
    }

    private static bool ExecutesWork(BookEdition book,StoryEventRule rule) =>
        book.FormatVersion>=22 && rule.PlanId is { } plan &&
        book.Plans[plan].Any(option=>option.Forecast?.Schedule?.Execution!=null);

    internal static Reading Advance(BookEdition book, Scene origin, Scene destination, Reading result, bool starting = false,
        bool duringAction = false, int? firstSituationChange = null, bool travelling = false,
        Reading? completedHistory = null)
    {
        bool resolveTurn = !starting && !duringAction;
        if (resolveTurn) result = PredictionLearning.Observe(book, origin, result);
        if (book.EventRules.Count == 0) return resolveTurn ? Negotiations.Advance(book,origin,result) : result;
        // A batch boundary is private. Finish the same queue before exposing
        // choices, producing prose or saving the single committed revision.
        foreach (var batch in AdvanceBatches(book,origin,destination,result,starting,duringAction,firstSituationChange,
                     travelling,completedHistory))
            if (batch.Completed != null) return batch.Completed;
        throw new InvalidOperationException("The event queue ended without a completed reading.");
    }

    internal const int BatchLimit = 64;
    internal readonly record struct EventBatch(int Processed, Reading? Completed);

    // The enumerator owns the cursor, accumulated evidence, resource claims
    // and priority queue. Resuming it never runs the original triggers twice.
    internal static IEnumerable<EventBatch> AdvanceBatches(BookEdition book, Scene origin, Scene destination,
        Reading result, bool starting = false, bool duringAction = false, int? firstSituationChange = null,
        bool travelling = false, Reading? completedHistory = null)
    {
        bool resolveTurn = !starting && !duringAction;
        var turn = starting ? new Turn { Revision=result.Revision,Minute=result.Minute,FromSceneId=origin.Id } : result.Turns[^1];
        var triggers = duringAction ? [] : book.EventTriggers[(turn.FromSceneId,turn.ActionId)]
            .Where(rule => StrategyStep.CanReact(book, rule, origin, result))
            .Concat(starting || origin.Id != destination.Id ? book.EventEntries[destination.Id] : [])
            .Concat(starting || turn.ActionId=="correct-reading" ? [] : EventConsequences.Crossings(book,result,firstSituationChange))
            .DistinctBy(r => r.Id).ToArray();
        if (triggers.Length == 0 && !result.Events.Any(e => e.Outcome == EventOutcome.Pending))
        {
            if (resolveTurn) result = Negotiations.Advance(book,origin,result);
            yield return new(0, travelling ? result : Discover(book,destination,result));
            yield break;
        }
        var history = new List<StoryOccurrence>(result.Events);
        var ordered = book.FormatVersion >= 25;
        int ordinal = ordered ? history.Max(e => e.ResolutionOrder) ?? 0 : 0;
        int? NextOrder() => ordered ? ++ordinal : null;
        // All appointments in this advancement share the same private
        // timeline, including work begun earlier within one long wait.
        if (book.Schedules != null || book.Ambitions!=null) result = result with { Events = history };
        if (resolveTurn && book.FormatVersion>=23 && book.Schedules!=null)
            CharacterSchedules.Reconsider(book,result,history,origin.Canonical,origin.ViewpointId,turn.Minute,action:turn.ActionId);
        var facts = result.Facts.ToHashSet(StringComparer.Ordinal);
        bool AlreadyScheduled(StoryEventRule candidate) => history.Exists(e =>
            (e.Outcome == EventOutcome.Pending || candidate.Permanent && e.Outcome == EventOutcome.Applied) &&
            (e.RuleId == candidate.Id ||
             candidate.PlanId != null && book.EventsById[e.RuleId].PlanId == candidate.PlanId));
        foreach (var rule in triggers)
        {
            if (rule.Initiative?.Reaction is {} reaction && !reaction.Saw(origin,rule,result,turn)) continue;
            int? earlierResponse = null;
            if (rule.Initiative?.Relationship != null)
            {
                earlierResponse = book.ResponseIndex?.RelationshipSource(book, rule, result);
                if (earlierResponse == null || turn.Minute > int.MaxValue - rule.Delay) continue;
            }
            if (book.ResumedInquiries.TryGetValue(rule.Id,out var resumed) &&
                resumed.Initiative!.Resumption!.ReplacesLocal(book,resumed,result,history)) continue;
            // The first encounter starts a finite schedule. Re-entering the
            // site must not restart it after the last slot or a missed shift.
            if (rule.Routine != null && history.Any(e => e.RuleId == rule.Id)) continue;
            if (rule.Initiative?.Relay?.Circle!=null && (turn.Minute>int.MaxValue-rule.Delay ||
                history.Any(e=>e.InitialRule==rule.Id))) continue;
            if (rule.PlanId is { } plan)
            {
                if (book.Plans[plan].First().Id != rule.Id) continue;
                if (rule.Initiative?.Ambition!=null && (turn.Minute>int.MaxValue-rule.Delay ||
                    history.Any(e=>book.EventsById[e.RuleId].PlanId==plan))) continue;
                if (!rule.ResetBy.Any(t => t.Matches(turn)) && AlreadyScheduled(rule)) continue;
            }
            else if (book.FormatVersion >= BookEdition.AgencyFormat && rule.Initiative != null &&
                AlreadyScheduled(rule)) continue;
            if (rule.ResetBy.Any(t => t.Matches(turn)))
            {
                history.Add(new(rule.Id,turn.Revision,turn.Minute,turn.Minute,origin.ViewpointId,[])
                    { Outcome = EventOutcome.Reset, ResolvedRevision = turn.Revision, ResolvedMinute = turn.Minute,
                        ResolutionOrder = NextOrder() });
                continue;
            }
            if((rule.Recurrence!=null || rule.Initiative!=null) &&
                history.Any(e=>e.RuleId==rule.Id && e.Outcome==EventOutcome.Pending))continue;
            if (rule.Expectation is { } watch && (history.Any(e => e.RuleId == rule.Id && e.Outcome == EventOutcome.Pending) ||
                !watch.CanBegin(book.ScenesById[rule.SiteSceneId], result, rule))) continue;
            if (rule.Permanent && history.Any(e => e.RuleId == rule.Id && e.Outcome == EventOutcome.Applied)) continue;
            var contributions = history.Where(e => e.RuleId == rule.Id).Reverse()
                .TakeWhile(e => e.Outcome == EventOutcome.Counting).Take(rule.Repetitions - 1).Select(e => e.CauseRevision).Reverse().ToList();
            var ready = contributions.Count == rule.Repetitions - 1;
            var due = rule.AtMinute is int appointment ? Math.Max(appointment,turn.Minute) :
                (int)Math.Min(int.MaxValue,(long)turn.Minute + rule.Delay);
            (int Parent,int Receipt)? earlier=null;
            if (rule.Initiative?.Resumption is {} link)
            {
                if (turn.Minute>int.MaxValue-rule.Delay ||
                    !CharacterReality.ActorPresent(destination.At(result),result,rule.ActorId)) continue;
                foreach (var old in link.Superseded(book,destination,history))
                    history[old]=history[old] with { Outcome=EventOutcome.Cancelled,ResolvedRevision=turn.Revision,
                        ResolvedMinute=turn.Minute,ResolutionOrder=NextOrder() };
                earlier=link.Find(book,rule,result,history,due);
                if (earlier==null) continue;
            }
            var witnesses = rule.Crossing == null ?
                origin.People.Where(p => WorldRules.Watches(origin,p)).Select(p => p.Id).ToList() : [];
            if (rule.Initiative?.Request != null && !witnesses.Contains(rule.ActorId)) witnesses.Add(rule.ActorId);
            history.Add(new(rule.Id,turn.Revision,turn.Minute,due,origin.ViewpointId,witnesses)
            {
                InitialRule = rule.Initiative != null || ExecutesWork(book,rule) ? rule.Id : null,
                EarlierResponse = earlierResponse,
                ParentOccurrence=earlier?.Parent,ConsultationIndex=earlier?.Receipt,
                Outcome = ready ? EventOutcome.Pending : EventOutcome.Counting,
                ContributingRevisions = ready && contributions.Count > 0 ? [..contributions,turn.Revision] : null
            });
        }
        var changed = false;
        var memories = new List<CharacterMemory>(result.CharacterMemories);
        int initialMemoryCount = memories.Count;
        var pending=new PriorityQueue<int,(int Minute,int Priority,int InitiativePriority,int Revision,int Index)>();
        void Schedule(int index)
        {
            var entry=history[index];
            // An expected arrival at the deadline counts as on time, even
            // if its rule was declared after the observer's watch.
            var rule = book.EventsById[entry.RuleId];
            var priority = rule.Expectation != null ? -2 : rule.Initiative != null ? -1 :
                entry.Bookings?.LastOrDefault()?.Status is "working" or "delegated" or "resumed" &&
                    rule.Forecast?.Schedule?.Execution!=null ? 101 :
                rule.Forecast?.Schedule?.Execution!=null ? rule.Forecast.Schedule.Priority : rule.Contest?.Priority ?? 0;
            // Independent actions run after committed work. Within that group
            // the author's resource priority still decides who gets first use.
            int initiativePriority = rule.Initiative != null ? rule.Contest?.Priority ?? 0 : 0;
            pending.Enqueue(index,(entry.DueMinute,-priority,-initiativePriority,entry.CauseRevision,index));
        }
        var taken=new HashSet<(string Resource,int Minute)>();
        for (int n=0;n<history.Count;n++)
            if (history[n].Outcome==EventOutcome.Pending) Schedule(n);
            else if(history[n].Outcome==EventOutcome.Applied && book.EventsById[history[n].RuleId].Contest is { } takenSlot)
                taken.Add((takenSlot.Resource,history[n].DueMinute));
        int processed = 0;
        while (pending.Count != 0)
        {
            if (processed == BatchLimit)
            {
                yield return new(processed,null);
                processed = 0;
            }
            processed++;
            pending.TryDequeue(out var i,out var queued);
            var occurrence = history[i];
            if (occurrence.Outcome != EventOutcome.Pending) continue;
            // A higher-priority appointment may have paused work while
            // this occurrence was waiting in the queue.
            if (queued.Minute!=occurrence.DueMinute) { Schedule(i); continue; }
            var rule = book.EventsById[occurrence.RuleId];
            var occupied = rule.Contest is { } competition && taken.Contains((competition.Resource,occurrence.DueMinute));
            var obsolete = !duringAction && rule.ResetBy.Any(t => t.Matches(turn)) &&
                    StrategyStep.CanReact(book, rule, origin, result) ||
                rule.Crossing is { } crossing && !Situations.Meets(result,crossing,null) ||
                occupied && rule.Initiative is not { GraceMinutes: > 0 } ||
                rule.Permanent && history.Any(e => e.RuleId == rule.Id && e.Outcome == EventOutcome.Applied);
            var due = occurrence.DueMinute <= turn.Minute;
            if (!obsolete && rule.Initiative is { } initiative)
            {
                if (initiative.Relationship != null && (destination.Id != rule.SiteSceneId || travelling) ||
                    initiative.Reaction != null && !duringAction && IndependentReaction.Interrupted(book,rule,destination,turn))
                {
                    history[i] = occurrence with { Outcome=EventOutcome.Cancelled, ResolvedRevision=turn.Revision,
                        ResolvedMinute=turn.Minute, ResolutionOrder=NextOrder() };
                    continue;
                }
                // Commit an independent decision only when its opportunity
                // actually arrives. A reader taking the role owns the choice.
                if (!due)
                {
                    if ((initiative.Resumption!=null || initiative.Ambition!=null || initiative.Relay?.Circle!=null || initiative.Reaction!=null) &&
                        (rule.ActorId==origin.ViewpointId || rule.ActorId==destination.ViewpointId ||
                        initiative.Relay is { Circle:not null } report &&
                        (report.ToId==origin.ViewpointId || report.ToId==destination.ViewpointId)))
                        history[i]=occurrence with { Outcome=EventOutcome.Cancelled,ResolvedRevision=turn.Revision,
                            ResolvedMinute=turn.Minute,ResolutionOrder=NextOrder() };
                    continue;
                }
                var atDecision = result with { Minute=occurrence.DueMinute, CharacterMemories=memories };
                if (rule.ActorId == origin.ViewpointId || rule.ActorId == destination.ViewpointId)
                    obsolete = true;
                else if (initiative.Reschedule(book, rule, occurrence, atDecision,
                    retryWithFacts:occupied ? facts : null, resourceTaken:occupied) is { } booking)
                {
                    history[i] = occurrence = occurrence with { DueMinute=booking.Due,
                        Bookings=[..occurrence.Bookings ?? [],booking] };
                    if (booking.Status == "missed") obsolete = true;
                    else
                    {
                        Schedule(i);
                        continue;
                    }
                }
                if (!obsolete)
                {
                    atDecision = Correspondence.Deliver(book, atDecision);
                    obsolete = !initiative.StillRelevant(book,rule,occurrence,history,atDecision);
                    if (initiative.Relationship != null && (occurrence.EarlierResponse == null ||
                        book.ResponseIndex?.RelationshipSource(book,rule,atDecision) != occurrence.EarlierResponse))
                        obsolete = true;
                    result = atDecision with { Minute=result.Minute };
                }
            }
            if (rule.Expectation is { } watch && (!watch.CanObserve(book, result, rule) ||
                due && !watch.Missing(book.ScenesById[rule.SiteSceneId], result, rule, occurrence, history, memories,
                    initialMemoryCount)))
                obsolete = true;
            if(due && rule.Exchange!=null)result=Negotiations.Expire(result,rule.SiteSceneId,occurrence.DueMinute);
            Reading? applied = null;
            bool missingTool = false;
            if (!obsolete && rule.Forecast?.Schedule?.Execution!=null && occurrence.Bookings?.LastOrDefault() is
                { Status:"working" or "delegated" or "resumed" } job)
            {
                if (!due) continue;
                // Recheck the selected job at its actual finish. A lost
                // prerequisite cannot buy a different option for free.
                rule=rule with { ActorId=job.ActorId };
                applied=TryOption(book,origin,destination,result,rule,facts,memories,history,occurrence.DueMinute,travelling,out _,finishing:true);
            }
            else if (!obsolete && rule.PlanId is { } plan)
            {
                // A tentative choice never mutates the world. Check all alternatives
                // again at execution, including the effects of earlier events this turn.
                var previous = occurrence.Decisions?.LastOrDefault();
                var reason = "No feasible action";
                decimal? expectedValue = null;
                AppointmentDecision? reservation=null;
                var perspective = rule.Forecast == null && rule.Initiative == null ? result :
                    result with { CharacterMemories = memories, Minute = Math.Min(result.Minute, occurrence.DueMinute) };
                // While a long action is still in progress, consult only the
                // last completed reading. The temporary clock turn is not evidence.
                var earlier = !travelling && origin.Id == destination.Id && destination.Id == rule.SiteSceneId
                    ? duringAction ? completedHistory : perspective : null;
                foreach (var choice in EventConsequences.InOrder(book, plan, perspective, occurrence, travelling, earlier))
                {
                    var option = choice.Rule;
                    var worker=option;
                    var at=occurrence.DueMinute;
                    reservation=null;
                    if (option.Forecast?.Schedule?.Execution is { } execution)
                    {
                        if (option.ActorId==origin.ViewpointId || option.ActorId==destination.ViewpointId ||
                            execution.Reserve(book,perspective,option,occurrence) is not { } slot ||
                            slot.ActorId==origin.ViewpointId || slot.ActorId==destination.ViewpointId) continue;
                        reservation=slot;
                        worker=option with { ActorId=slot.ActorId };
                        if (slot.Status=="postponed") at=slot.Due;
                    }
                    applied = TryOption(book,origin,destination,result,worker,facts,memories,history,at,travelling,out _);
                    if (applied == null) continue;
                    rule = option;
                    expectedValue = choice.Score;
                    reason = choice.Reason ?? (previous is not { Feasible:true } ? "First feasible action" :
                        option.Preference!=null ? "Reconsidered after experience" :
                        option.ActorBelieves != null || option.ActorKnows.Count > 0 ? "Acting on current knowledge" :
                        "Changed prerequisites");
                    reason += " · " + option.Intention;
                    break;
                }
                // A free fallback can still fail its prerequisites. Keep a
                // later shared slot without committing a choice or its effects.
                // At that time the entire plan competes again on fresh evidence.
                if (applied == null && rule.Initiative?.Reschedule(book, rule, occurrence, perspective,
                        retryWithFacts: facts) is { } retry)
                {
                    history[i] = occurrence with { DueMinute=retry.Due, Bookings=[..occurrence.Bookings ?? [],retry] };
                    Schedule(i);
                    continue;
                }
                if (previous == null || previous.RuleId != rule.Id || previous.Feasible != (applied != null) ||
                    previous.ExpectedValue != expectedValue || expectedValue != null && previous.Reason != reason)
                    history[i] = occurrence = occurrence with { RuleId=rule.Id,
                        Decisions=[..occurrence.Decisions ?? [],new(turn.Revision,rule.Id,applied != null,reason)
                            { ExpectedValue = expectedValue }] };
                if (!due) continue;
                if (reservation!=null && applied!=null)
                {
                    history[i]=occurrence with { DueMinute=reservation.Due,
                        Bookings=[..occurrence.Bookings ?? [],reservation] };
                    Schedule(i);
                    continue;
                }
            }
            else if (!obsolete && rule.Maintain.All(facts.Contains))
            {
                if (!due) continue;
                if (rule.Appointment != null)
                {
                    if (occurrence.Bookings?.LastOrDefault() is not { Status: "working" or "delegated" or "interrupted" } booking)
                    {
                        // Check ordinary prerequisites before reserving time
                        // or displacing another job. Discard projected effects.
                        var possible = TryOption(book,origin,destination,result,rule,facts,memories,history,occurrence.DueMinute,travelling,out _) != null;
                        booking = possible ? book.Schedules!.Decide(book,result,rule,occurrence,history) :
                            new(turn.Revision,rule.ActorId,occurrence.DueMinute,occurrence.DueMinute,occurrence.DueMinute,"missed");
                        history[i] = occurrence = occurrence with { DueMinute=booking.Due,
                            Bookings=[..occurrence.Bookings ?? [],booking] };
                        if (booking.Status == "missed")
                        {
                            history[i] = occurrence with { Outcome=EventOutcome.Cancelled, ResolutionOrder = NextOrder(),
                                ResolvedMinute=booking.Due, ResolvedRevision=turn.Revision };
                            continue;
                        }
                        if (booking.Due > booking.Start)
                        {
                            Schedule(i);
                            continue;
                        }
                    }
                    if (booking.ActorId != rule.ActorId) rule = rule with { ActorId=booking.ActorId };
                }
                applied = TryOption(book,origin,destination,result,rule,facts,memories,history,occurrence.DueMinute,travelling,out missingTool);
            }
            obsolete = applied == null;
            history[i] = occurrence with { Outcome = obsolete ? EventOutcome.Cancelled : EventOutcome.Applied,
                NoticedMissingTool = missingTool,
                ResolvedRevision = turn.Revision, ResolutionOrder = NextOrder(),
                ResolvedMinute = obsolete && (!ordered || !due) ? turn.Minute : occurrence.DueMinute };
            void NextCycle()
            {
                if (rule.Recurrence is not { } cycle || occurrence.Cycle+1>=cycle.Occurrences ||
                    occurrence.DueMinute>int.MaxValue-cycle.EveryMinutes) return;
                history.Add(new(rule.Id,turn.Revision,occurrence.DueMinute,occurrence.DueMinute+cycle.EveryMinutes,
                    rule.ActorId,[]){Cycle=occurrence.Cycle+1,ParentOccurrence=i,Outcome=EventOutcome.Pending});
                Schedule(history.Count-1);
            }
            if (obsolete)
            {
                // Ordinary recurrence stops on failure. A scheduled duty can
                // miss a slot while the operator or a tool is unavailable.
                if (rule.Routine != null && due) NextCycle();
                continue;
            }
            if (rule.Forecast?.WaitMinutes is int delay)
            {
                // This was an actual decision to wait. A separate occurrence keeps
                // the original decision and its deadline intact when forking.
                history.Add(new(rule.Id, turn.Revision, occurrence.DueMinute, occurrence.DueMinute + delay, rule.ActorId, [])
                    { Cycle = 1, ParentOccurrence = i, Outcome = EventOutcome.Pending });
                Schedule(history.Count - 1);
                continue;
            }
            if(rule.Contest is { } success)taken.Add((success.Resource,occurrence.DueMinute));
            var priorChanges=result.SituationHistory.Count;
            var firstChange=result.SocialHistory.Count;
            var site = book.ScenesById[rule.SiteSceneId];
            if (book.FormatVersion>=BookEdition.ResumptionFormat && rule.PlanId==null &&
                rule.OnEntry.Count!=0 && rule.Initiative?.Inquiry?.SourceId!=null)
            {
                var receipt=Initiative.ResultOf(rule,applied!,firstChange,occurrence.DueMinute);
                history[i]=history[i] with { ConsultationIndex=receipt.Receipt };
            }
            if (rule.Forecast is { Learns: true } forecast)
                applied = PredictionLearning.Begin(forecast, rule.ActorId, site.Id, occurrence.DueMinute,
                    result with { CharacterMemories = memories, Minute = occurrence.DueMinute }, applied!);
            if (rule.Strategy is { } step)
                applied = step.Advance(rule, applied!, occurrence.DueMinute);
            result = EventConsequences.Experience(book,rule,site,applied!,occurrence.DueMinute,travelling ? origin.ViewpointId : null);
            if (rule.Initiative?.Ambition!=null)
                result=book.Ambitions!.Accept(book,rule,site,result,occurrence.DueMinute,origin.ViewpointId);
            if(rule.Exchange!=null || rule.Initiative != null)memories=[..result.CharacterMemories];
            if (rule.Expectation is { } missed)
                memories.Add(new(rule.ActorId, rule.ActorId, "event-observation", missed.Text, site.Id, turn.Revision)
                    { EventId = rule.Id, Topic = rule.Topic, ObservedAt = occurrence.DueMinute });
            facts.ExceptWith(rule.Remove);
            foreach (var id in rule.Add)
            {
                if (book.ExclusiveFacts.TryGetValue(id,out var others)) facts.ExceptWith(others);
                facts.Add(id);
            }
            changed |= rule.Add.Count > 0 || rule.Remove.Count > 0;
            if (book.FormatVersion >= 20 && rule.Add.Count != 0)
                result = Negotiations.EventResult(book,site,result,rule,occurrence.DueMinute,
                    travelling ? origin.ViewpointId : null);
            if (book.FormatVersion>=23 && book.Schedules!=null)
                CharacterSchedules.Reconsider(book,result,history,site,rule.ActorId,occurrence.DueMinute,change:rule.Id);
            NextCycle();
            // A long wait can span several links. Anchor each delay to its immediate
            // cause and re-evaluate prerequisites at execution, in clock order.
            foreach (var child in book.EventChildren[rule.Id].Concat(
                EventConsequences.Crossings(book,result,priorChanges)))
            {
                int? consultation = null, relay = null;
                if (child.Initiative is { } followUp)
                {
                    if (child.PlanId is { } group && book.Plans[group].First().Id != child.Id ||
                        occurrence.DueMinute > int.MaxValue-child.Delay || AlreadyScheduled(child)) continue;
                    var decision = Initiative.ResultOf(rule,applied!,firstChange,occurrence.DueMinute);
                    if (followUp.AfterResult != decision.Outcome) continue;
                    if (decision.Outcome == "received") relay = decision.Receipt;
                    else consultation = decision.Receipt;
                }
                else if (child.Permanent && history.Any(e=>e.RuleId==child.Id && e.Outcome==EventOutcome.Applied)) continue;
                var at=(int)Math.Min(int.MaxValue,(long)occurrence.DueMinute+child.Delay);
                history.Add(new(child.Id,turn.Revision,occurrence.DueMinute,at,rule.ActorId,[])
                    { ParentOccurrence=i,ConsultationIndex=consultation,RelayIndex=relay,
                        InitialRule=child.Initiative == null ? null : child.Id,Outcome=EventOutcome.Pending });
                Schedule(history.Count-1);
            }
            var observation = rule.Discoveries.FirstOrDefault(d => d.SceneId == site.Id);
            if (book.FormatVersion >= 21)
                ObservableChanges.ObserveEvent(book,site,result,rule,rule.ActorId,"caused",occurrence.DueMinute,memories);
            if (observation is null || !(observation.Requires ?? []).All(facts.Contains)) continue;
            foreach (var witness in rule.Witnesses.Append(rule.ActorId).Distinct(StringComparer.Ordinal))
            {
                if (!observation.Perceptible(site,witness)) continue;
                if (witness != rule.ActorId && book.Schedules != null &&
                    !book.Schedules.Available(result,witness,site,occurrence.DueMinute)) continue;
                if (witness!=rule.ActorId && rule.Initiative?.Reaction!=null &&
                    !IndependentReaction.Visible(book,site,result,rule,occurrence.DueMinute)) continue;
                if (rule.Initiative?.Ambition!=null && witness!=rule.ActorId &&
                    !Attention.Sees(site.At(result with {Minute=occurrence.DueMinute}),rule.ActorId,witness)) continue;
                if ((ordered && (witness != rule.ActorId || witness == destination.ViewpointId) ||
                    witness != rule.ActorId && rule.Reactions?.Any(r=>r.ObserverId==witness)==true) &&
                    (travelling && witness == origin.ViewpointId ||
                        !EventConsequences.Witnessed(book,site,ordered ? result with { Minute=occurrence.DueMinute } : result,
                            witness,observation.Sense,rule)))
                    continue;
                memories.Add(new(witness,rule.ActorId,"event-observation",observation.Text,site.Id,turn.Revision)
                    { EventId = rule.Id, Topic = rule.Topic, ObservedAt = occurrence.DueMinute });
                if (book.FormatVersion >= 21 && witness != rule.ActorId)
                    ObservableChanges.ObserveEvent(book,site,result,rule,witness,"witnessed",occurrence.DueMinute,memories);
            }
            if (rule.Initiative?.Ambition!=null && book.FormatVersion>=BookEdition.DevelopmentFormat)
                result=book.Ambitions!.Reflect(book,rule,result,memories,occurrence.DueMinute);
        }
        var next = result with { Events = history, CharacterMemories = memories,
            Facts = changed ? facts.Order(StringComparer.Ordinal).ToList() : result.Facts };
        if (resolveTurn) next = Negotiations.Advance(book,origin,next);
        yield return new(processed, travelling ? next :
            Discover(book,destination,duringAction ? next : Anticipate(book,destination,next)));
    }

    private static Reading Anticipate(BookEdition book,Scene scene,Reading state)
    {
        if (scene.Ending || scene.Interventions.Count!=0 || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            state.Turns.LastOrDefault()?.ActionId is "reader-detour" or "reader:instruction") return state;
        foreach (var e in state.Events.Where(e=>e.Outcome==EventOutcome.Pending && e.DueMinute>state.Minute)
            .OrderBy(e=>e.DueMinute))
        {
            var rule=book.EventsById[e.RuleId];
            if (rule.Hint is not { } hint || rule.SiteSceneId!=scene.Id ||
                e.DueMinute-state.Minute>hint.WithinMinutes || e.Decisions?.LastOrDefault()?.Feasible==false ||
                !WorldRules.CanSense(scene,scene.ViewpointId,hint.Sense) ||
                !SceneContinuity.Passage(scene,state).Contains(hint.Evidence,StringComparison.Ordinal) ||
                state.CharacterMemories.Any(m=>m.CharacterId==scene.ViewpointId && m.Kind=="anticipation" &&
                    m.EventId==rule.Id && m.Revision>=e.CauseRevision) ||
                !PassageSafety.Allows(book,scene,state,hint.Text)) continue;
            var clue=new CharacterMemory(scene.ViewpointId,scene.ViewpointId,"anticipation",hint.Text,scene.Id,state.Revision)
                { EventId=rule.Id };
            return state with { CharacterMemories=[..state.CharacterMemories,clue] };
        }
        return state;
    }

    public static IReadOnlyList<StoryOccurrence> Causes(Reading state,int index)
    {
        var chain=new List<StoryOccurrence>();
        while (index>=0 && index<state.Events.Count && chain.Count<=16)
        {
            var e=state.Events[index];
            chain.Add(e);
            if (e.ParentOccurrence is not { } parent || parent>=index) break;
            index=parent;
        }
        chain.Reverse();
        return chain;
    }

    private static Reading? TryOption(BookEdition book, Scene origin, Scene destination, Reading result, StoryEventRule rule,
        HashSet<string> facts, List<CharacterMemory> memories, List<StoryOccurrence> history, int minute, bool travelling,
        out bool missingTool, bool finishing=false)
    {
        missingTool = false;
        var site = book.ScenesById[rule.SiteSceneId];
        if (book.FormatVersion >= BookEdition.AgencyFormat && rule.Initiative != null)
        {
            bool Controlled(string? actor) => actor == origin.ViewpointId || actor == destination.ViewpointId;
            if (Controlled(rule.Initiative.Inquiry?.SourceId) || Controlled(rule.Initiative.Relay?.ToId) ||
                rule.Initiative.Ambition is { Method:"help" } ambition && Controlled(ambition.RivalId) ||
                rule.Exchange?.Any(beat => Controlled(beat.SpeakerId) || Controlled(beat.ToId)) == true) return null;
        }
        if ((rule.Appointment != null || finishing) && (destination.ViewpointId == rule.ActorId ||
                !CharacterReality.InEncounter(site, result, rule.ActorId)) ||
            !finishing && rule.Appointment == null && !rule.LocationIndependent && book.Schedules != null &&
                !book.Schedules.Available(result,rule.ActorId,site,minute)) return null;
        if (rule.Strategy is { } step && !step.Available(result, rule.ActorId, minute) ||
            (rule.PlanId != null || rule.Contest!=null || rule.Exchange!=null || rule.Fulfils!=null || rule.Strategy != null) &&
                destination.ViewpointId == rule.ActorId ||
            !finishing && (rule.Forecast != null || rule.Strategy != null || rule.Practice!=null || rule.Preference!=null || rule.Reactions!=null || rule.Contest!=null ||
                rule.Exchange!=null || rule.Fulfils!=null || rule.Recurrence!=null && !rule.LocationIndependent) &&
                !CharacterReality.ActorPresent(site,book.Schedules == null ? result : result with { Minute=minute },rule.ActorId) ||
            rule.Recurrence?.WhileEnvironment is { } environment && !WorldRules.Active(result,environment) ||
            !rule.Maintain.All(facts.Contains) || !rule.Requires.All(facts.Contains) ||
            rule.Forbids.Any(facts.Contains) || !rule.ActorKnows.All(facts.Contains) ||
            rule.RelationshipRequires != null && !SocialDynamics.Meets(
                book.FormatVersion >= 25 || rule.Initiative != null ? result with { Minute=Math.Min(result.Minute,minute) } : result,
                rule.ActorId,rule.RelationshipRequires) ||
            rule.ActorBelieves != null && !CharacterAccounts.Matches(result with { CharacterMemories=memories,
                Minute=book.FormatVersion >= 19 || rule.Initiative != null ? minute : result.Minute },rule.ActorBelieves) ||
            rule.WhenEnvironment is { } kind && !WorldRules.Active(result,kind) ||
            rule.AfterDevelopment is { } key && !CharacterGrowth.Meets(site,
                result.Minute>minute ? result with { Minute=minute } : result,
                site.World!.Development!.First(t=>t.Actor(site) == rule.ActorId && t.Key == key)) ||
            !rule.LocationIndependent && destination.ViewpointId == rule.ActorId && destination.Id != site.Id &&
                (site.PlaceId is null || destination.PlaceId != site.PlaceId) && !site.Fixtures.Intersect(destination.Fixtures).Any())
            return null;
        if (rule.Routine is { } routine)
            return routine.Perform(book,rule,site,destination,result,minute,travelling,out missingTool);
        // A relationship initiative must evaluate authority against the
        // available balance before paying for the chosen path. Failed
        // reservations leave both the account and the actor unchanged.
        if (rule.Initiative?.Relationship != null)
        {
            var decision=rule.Initiative.Resolve(book,site,result,rule,minute,facts,memories,travelling);
            return decision==null ? null : Situations.ApplyEvent(book,decision,rule,minute);
        }
        var applied=Situations.ApplyEvent(book,result,rule,minute);
        if(applied!=null && rule.Fulfils is { } duty)
        {
            var atEvent = applied with { Minute=minute };
            if(travelling && duty.Creditor == destination.ViewpointId ||
                Negotiations.Duty(atEvent,rule.ActorId,duty,minute) is not { } promise ||
                !EventConsequences.Witnessed(book,site,atEvent,duty.Creditor))return null;
            applied=Negotiations.CompleteEvent(applied,site,promise,minute);
        }
        if (applied != null && rule.Initiative != null)
            applied = rule.Initiative.Resolve(book, site, applied, rule, minute, facts, memories, travelling);
        if(applied==null || rule.Exchange==null)return applied;
        // A long wait can include an earlier exchange and a follow-up.
        // Make its resolved receipt available at the same instant as the
        // memories. Only the event queue owns the mutable history cursor.
        var spoken=SocialDynamics.ScheduledExchange(book,site,applied with {CharacterMemories=memories,Events=history},
            rule,minute,travelling);
        return spoken==null ? null : spoken with {Events=applied.Events};
    }

    private static Reading Discover(BookEdition book, Scene scene, Reading reading)
    {
        if (reading.Branch != null || ReadingWorld.Position(reading)>=0) return reading;
        reading = SiteRoutine.Observe(book,scene,reading);
        var found = new List<CharacterMemory>();
        foreach (var (rule, discovery) in book.Discoveries[scene.Id])
        {
            // This gesture is transient. A later arrival cannot discover it.
            if (rule.Initiative?.Relationship != null || rule.Initiative?.Reaction != null && scene.Id==rule.SiteSceneId) continue;
            if (!(discovery.Requires ?? []).All(reading.Facts.Contains) || !discovery.Perceptible(scene,scene.ViewpointId) ||
                book.FormatVersion >= 25 && !PassageSafety.Allows(book,scene,reading,discovery.Text)) continue;
            var occurrence = reading.Events.FindLast(e => e.Outcome == EventOutcome.Applied &&
                (e.RuleId == rule.Id || rule.PlanId != null && book.EventsById[e.RuleId].PlanId == rule.PlanId));
            // A present observer can see the act. A returning observer
            // instead learns from its distinct, surviving physical trace.
            if (rule.Initiative?.Ambition!=null && scene.Id==rule.SiteSceneId &&
                (occurrence?.ResolvedRevision!=reading.Revision || reading.Turns.LastOrDefault()?.FromSceneId!=scene.Id)) continue;
            if (occurrence?.ResolvedRevision is not int revision || occurrence.RuleId != rule.Id ||
                reading.CharacterMemories.Any(m => m.CharacterId == scene.ViewpointId && m.Revision >= revision &&
                    (rule.Initiative?.Ambition==null && rule.Initiative?.Reaction==null || m.SceneId==scene.Id) &&
                    Observed(m,rule))) continue;
            found.Add(new(scene.ViewpointId,scene.ViewpointId,"event-observation",discovery.Text,scene.Id,reading.Revision)
                { EventId = rule.Id, Topic = rule.Topic, ObservedAt = book.FormatVersion >= 25 ? reading.Minute : null });
            if (book.FormatVersion >= 21 && rule.Add.All(reading.Facts.Contains) && !rule.Remove.Any(reading.Facts.Contains))
                ObservableChanges.ObserveEvent(book,scene,reading,rule,scene.ViewpointId,"discovered",reading.Minute,found);
        }
        return found.Count == 0 ? reading : reading with { CharacterMemories = [..reading.CharacterMemories,..found] };
    }

    internal static bool Interrupted(BookEdition book, Scene scene, Reading state, int from)
    {
        if (book.FormatVersion < 25 || !book.Discoveries.Contains(scene.Id)) return false;
        for (int i = from; i < state.CharacterMemories.Count; i++)
        {
            var memory = state.CharacterMemories[i];
            if (memory.CharacterId == scene.ViewpointId && memory.SceneId == scene.Id &&
                memory.Kind == "event-observation" && memory.EventId != null &&
                book.Discoveries[scene.Id].Any(e => e.Discovery.Interrupt && e.Rule.Id == memory.EventId &&
                    e.Discovery.Text == memory.Item)) return true;
        }
        return false;
    }

    private static bool Observed(CharacterMemory memory, StoryEventRule rule)
    {
        if (memory.Kind != "event-observation") return false;
        if (memory.EventId is not null) return memory.EventId == rule.Id;
        // Earlier saves stored the rule ID in Topic when no public topic was supplied.
        // Match the observation too, since different events can share a subject.
        return memory.Topic == (rule.Topic ?? rule.Id) && rule.Discoveries.Any(d =>
            d.SceneId == memory.SceneId && d.Text == memory.Item);
    }

    public static bool IsTimely(BookEdition book, Scene scene, Reading reading, StoryAction action) =>
        book.EventOpportunities[(scene.Id,action.Id)].Any(rule => (rule.Crossing==null ||
            Situations.Meets(reading,rule.Crossing,scene.ViewpointId)) && reading.Events.Any(e => e.RuleId == rule.Id &&
            e.Outcome == EventOutcome.Pending && e.Decisions?.LastOrDefault()?.Feasible != false &&
            (e.CauseActor == scene.ViewpointId || e.Witnesses.Contains(scene.ViewpointId) ||
                rule.ActorId == scene.ViewpointId)));

    public static List<StoryOccurrence> AtRevision(Reading state, int revision) => state.Events
        .Where(e => e.CauseRevision <= revision).Select(e =>
        {
            if (e.ResolvedRevision > revision)
                e = e with { Outcome=EventOutcome.Pending, ResolvedRevision=null, ResolvedMinute=null, ResolutionOrder=null,
                    NoticedMissingTool=false };
            if (e.Reviews!=null)
            {
                var existing=e.Reviews.Where(r=>r.Revision<=revision).ToArray();
                e=e with { Reviews=existing.Length==0 ? null : existing };
            }
            if (e.Bookings is { Count: > 0 } bookings)
            {
                var existing = bookings.Where(b => b.Revision <= revision).ToArray();
                e = e with { DueMinute = existing.LastOrDefault()?.Due ?? bookings[0].Requested,
                    Bookings = existing.Length == 0 ? null : existing };
            }
            if (e.Decisions is not { Count: > 0 }) return e;
            var choices = e.Decisions.Where(d => d.Revision <= revision).ToArray();
            return choices.Length == 0 ? e with { RuleId=e.InitialRule ?? e.RuleId, Decisions=null }
                : e with { RuleId=choices[^1].RuleId, Decisions=choices };
        }).ToList();
}
