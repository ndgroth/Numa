using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed record PlannedWork(string SceneId,string ActionId,string Label,bool Deferred=false);

public sealed partial record ActionSequence
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PlannedWork? Work { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Advice { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? SuggestedStep { get; init; }

    // Menu choices and typed instructions both pass through here. A side
    // action (such as reading a message) spends time without consuming a step.
    public static ActionSequence? After(BookEdition book,ActionSequence? prior,ActionSequence? selected,
        Scene origin,Scene destination,StoryAction action,Reading before,Reading result)
    {
        if (action.Directive?.Kind=="cancel-plan") return null;
        if (selected!=null) return selected.FinishStep(book,origin,destination,action,result);
        if (book.FormatVersion<22 || prior is not { Remaining.Count:>0,Advice:not null } ||
            origin.ViewpointId!=destination.ViewpointId || prior.ActorId != null && prior.ActorId!=origin.ViewpointId ||
            !ReaderIntentions.Available(destination,result)) return null;
        var available=StoryEngine.Available(book,before);
        bool Chosen(string step) =>
            (StoryEngine.MatchAction(available,step) ?? Paraphrase(available,step)?.Id)==action.Id;
        if (prior.Next is { } next && (Chosen(prior.Remaining[0]) || Chosen(next)) &&
            prior.Recheck(book,before,available).Next!=null)
            return prior.FinishStep(book,origin,destination,action,result);
        if (prior.Next!=null && prior.Work is { Deferred:false } work && prior.Remaining.Count>1 && Chosen(prior.Remaining[1]))
        {
            var skipped=prior with { Remaining=prior.Remaining.Skip(1).ToArray(),Work=work with { Deferred=true } };
            if ((skipped with { SuggestedStep=null }).Recheck(book,before,available).Next!=null)
                return skipped.FinishStep(book,origin,destination,action,result);
        }
        return prior.Review(book,destination,result).Recheck(book,result);
    }

    private ActionSequence Interrupted(BookEdition book,Scene origin,StoryAction action,Reading result)
    {
        var id=ActionTiming.SelectedActionId(result.Turns[^1]);
        if (ActivityProgress.Latest(result,origin.ViewpointId,origin.Id,id) is not
            { Completed:false,Abandoned:false } progress)
            return Review(book,origin,result) with { Stopped="The action was interrupted. Review the remaining steps." };
        if (Work is { Deferred:false } prior && prior.ActionId==id && SuggestedStep!=null &&
            SuggestedStep!=prior.Label && Remaining.Count>1 && result.Turns.Count>=2 && result.Minute==result.Turns[^2].Minute+
            ReaderIntentions.RequestedWork(SuggestedStep)?.Minutes)
        {
            // The suggested work interval ended. Preserve the unfinished
            // balance while the reader considers the time-sensitive steps.
            return (this with { Remaining=Remaining.Skip(1).ToArray(),Work=prior with { Deferred=true } })
                .Review(book,origin,result,$"{progress.Remaining} min of work saved for later.");
        }
        var job=new PlannedWork(origin.Id,id,action.Label);
        return (this with { Work=job, Remaining=[job.Label,..Remaining.Skip(1)] }).Review(book,origin,result);
    }

    private ActionSequence Review(BookEdition book,Scene scene,Reading state,string? reason=null)
    {
        var plan=this with { Stopped=null,SuggestedStep=null,Advice=null };
        if (Work is { } job)
        {
            var progress=ActivityProgress.Latest(state,scene.ViewpointId,job.SceneId,job.ActionId);
            if (progress is not { Completed:false,Abandoned:false })
                plan=plan with { Work=null,Remaining=job.Deferred ? Remaining : Remaining.Skip(1).ToArray() };
            else if (!job.Deferred || Remaining.Count==0)
            {
                if (job.Deferred) plan=plan with { Work=job with { Deferred=false },Remaining=[job.Label] };
                return plan.Resume(book,scene,state,progress);
            }
            else reason ??= $"{progress.Remaining} min of work saved for later.";
        }
        if (plan.Remaining.Count==0) return new(plan.Completed,[]);
        return plan with
        {
            Advice=reason ?? "Confirm the next step when ready. Other actions leave the plan on hold."
        };
    }

    private ActionSequence Resume(BookEdition book,Scene scene,Reading state,ActivityState progress)
    {
        var job=Work!;
        var available=StoryEngine.Available(book,state);
        var saved=this with { Advice=$"{progress.MinutesWorked} min done. {progress.Remaining} min of work left." };
        if (job.SceneId!=scene.Id)
        {
            if (GoalPlanning.ReturnStep(book,state,scene,job.SceneId,available) is not { } route)
                return saved with { Stopped="Return to the work site to resume the plan." };
            return saved with { Remaining=[route,..Remaining.Skip(1)],Work=job with { Deferred=true },SuggestedStep=route };
        }
        if (StoryEngine.MatchAction(available,job.Label)!=job.ActionId || !PassageSafety.Allows(book,scene,state,job.Label))
            return saved with { Stopped="The work cannot resume here under current conditions. The plan is on hold." };
        if (Remaining.Count<2 || GoalPlanning.Commitment(book,state,scene,job.Label,Remaining,available) is not { } advice)
            return saved;
        saved=saved with { Advice=$"{progress.MinutesWorked} min done. {advice.Reason}" };
        if (advice.Conflicts.Count>0) return saved with { Stopped=saved.Advice };
        if (advice.Feasible) return saved;
        if (advice.Options.FirstOrDefault() is { } first && ReaderIntentions.RequestedWork(first)!=null)
            return saved with { SuggestedStep=first };
        if (advice.Options.Any(option=>StoryEngine.MatchAction(available,option) is { } id &&
                StoryEngine.MatchAction(available,Remaining[1])==id))
            return saved with { Remaining=Remaining.Skip(1).ToArray(),Work=job with { Deferred=true } };
        return saved with { Stopped=saved.Advice };
    }
}
