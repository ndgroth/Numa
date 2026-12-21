namespace Numa.Core;

// This is the cost of the course of action an actor is considering. The
// decision itself still occurs at the advertised time of the plan.
public sealed record PlanSchedule(int WorkMinutes)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ForecastExecution? Execution { get; init; }
    public int TravelMinutes { get; init; }
    public int ReturnMinutes { get; init; }
    public int PreparationMinutes { get; init; }
    public int ReserveMinutes { get; init; }
    public int? WithinMinutes { get; init; }
    public int Priority { get; init; } = 1;

    internal bool Valid => WorkMinutes is >= 1 and <= 525600 &&
        TravelMinutes is >= 0 and <= 525600 && ReturnMinutes is >= 0 and <= 525600 &&
        PreparationMinutes is >= 0 and <= 525600 && ReserveMinutes is >= 0 and <= 525600 &&
        WithinMinutes is null or >= 1 and <= 525600 && Priority is >= 1 and <= 10 &&
        Total <= 525600;

    internal int Total => WorkMinutes + PreparationMinutes + TravelMinutes + ReturnMinutes + ReserveMinutes;

    internal bool Fits(BookEdition book,Reading state,StoryEventRule rule,StoryOccurrence occurrence)
    {
        int start = occurrence.DueMinute;
        return CanFinish(state,rule,rule.ActorId,start,start) &&
            (book.Schedules == null || book.Schedules.NextFree(state,rule.ActorId,book.ScenesById[rule.SiteSceneId],
                start,Total,start) == start);
    }

    internal bool CanFinish(Reading state,StoryEventRule rule,string actor,int requested,int start)
    {
        long end = start + (long)Total;
        if (end > int.MaxValue || end-requested > WithinMinutes) return false;
        // A competing commitment is visible to the debtor even when
        // everybody else is unaware. Completing that very duty is allowed.
        foreach (var promise in Negotiations.Known(state,actor))
            if (promise.Debtor == actor && promise.Status == "accepted" &&
                promise.Deadline >= requested && promise.Deadline < end &&
                !(promise.ResultFact is { } fact && rule.Add.Contains(fact))) return false;
        foreach (var role in GoalPlanning.Assignments(state,actor))
            if (role.Deadline >= requested && role.Deadline < end &&
                !(role.ResultFact is { } result && rule.Add.Contains(result))) return false;
        return true;
    }
}

public sealed record ScheduleAdvice(bool Feasible,int WorkMinutes,int TravelMinutes,int PreparationMinutes,
    int ReserveMinutes,int DutyMinutes,int DeadlineMinute,int Slack,IReadOnlyList<string> Options,string Reason)
{
    public IReadOnlyList<AgendaStep> Itinerary { get; init; } = [];
    public IReadOnlyList<string> Conflicts { get; init; } = [];
    public int WorkNow { get; init; }
}

public static partial class GoalPlanning
{
    internal static IEnumerable<TeamState> Assignments(Reading state,string actor) =>
        Cooperation.KnownRoles(state,actor)
            .Where(r => r.Worker == actor && r.Status == "accepted");
}
