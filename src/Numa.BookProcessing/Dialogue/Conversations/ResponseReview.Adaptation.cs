using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class ResponseReview
{
    private static string? RoutineEvidenceHash(DevelopmentPlan plan,ApprovedResponse response,AdaptedScene encounter,
        Func<int,AdaptedScene?> sceneAt,IReadOnlySet<ResponseSite>? verified)
    {
        if (plan.Adaptation is not {} routine) return null;
        if (!StudioSource.Short(routine.Routine,120) || !StudioSource.Short(routine.Significance,400) ||
            !StudioSource.Short(routine.CopingPurpose,400) ||
            routine.Significance.Equals(routine.CopingPurpose,StringComparison.OrdinalIgnoreCase) ||
            routine.FamiliarAfter is <2 or >ObserverAdaptation.Limit ||
            routine.SensitiveAfter is <1 or >ObserverAdaptation.Limit || routine.RecoveryMinutes is <1 or >525600 ||
            routine.Experiences is not {Count:>=2 and <=ObserverAdaptation.Limit} ||
            routine.Practised?.Recall==null || routine.Cope?.Recall==null ||
            routine.Practised.Recall.Order!=plan.Pursue?.Recall?.Order || routine.Cope.Recall.Order!=routine.Practised.Recall.Order)
            throw new InvalidDataException("Describe one routine, its personal significance and a coping strategy. Give both paths a later choice at the same return.");

        var choices=new HashSet<(int Order,int Choice)>();
        var anchors=new List<object>();
        int previous=response.Effect.Order+1;
        foreach (var row in routine.Experiences)
        {
            if (row?.Site is not {} site || verified?.Contains(site)==false ||
                site.SubjectRole!=response.Effect.SubjectRole || site.ActorRole!=response.Effect.ActorRole ||
                site.Order<previous || site.Order==plan.Order || site==response.Repair ||
                sceneAt(site.Order) is not {} scene || !choices.Add((site.Order,site.Choice)) ||
                site.Choice<1 || site.Choice>scene.Choices.Count ||
                !scene.Participants.Any(p=>p.PersonId==site.ActorRole && p.Evidence.Count>0 &&
                    (row.Sense!="sight" || p.ObservesActions)) ||
                scene.Choices[site.Choice-1] is not {Participation:null,Account:null,Quiet:false} choice ||
                !StudioSource.Short(row.Cue,240) || row.Cue.Length<3 ||
                !choice.Outcome.Contains(row.Cue,StringComparison.Ordinal))
                throw new InvalidDataException("Choose distinct cited actions in order after the initial reply. Leave the actor’s own decision scene separate.");
            previous=site.Order;
            anchors.Add(new {site.Choice,choice.Hearing,conditions=ObservationConditions(scene)});
        }
        var before=routine.Experiences.Where(entry=>entry.Site.Order<plan.Order).ToArray();
        if (before.Where(e=>e.Effect is "routine" or "strain").DistinctBy(e=>e.Site.Order).Count()<routine.FamiliarAfter ||
            before.Where(e=>e.Effect=="strain").DistinctBy(e=>e.Site.Order).Count()<routine.SensitiveAfter ||
            routine.CopingRelieves && choices.DistinctBy(c=>c.Order).Count()>=ObserverAdaptation.Limit)
            throw new InvalidDataException("The selected thresholds need enough separate earlier encounters. Reserve one of eight for a coping action that provides relief.");
        var lines=plan.VisibleOutcomes.Concat(routine.Experiences.Select(e=>e.Cue)).Append(response.Passage)
            .Append(response.Recall?.Label).Append(response.Recall?.Passage).Append(plan.Concealment?.Challenge)
            .Append(plan.Concealment?.Ordinary).Append(plan.Concealment?.Acknowledgement);
        if (lines.OfType<string>().Any(line=>line.Contains(routine.Significance,StringComparison.OrdinalIgnoreCase) ||
            line.Contains(routine.CopingPurpose,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Keep the actor's private interpretation and reasons for coping out of visible outcomes.");
        return ManuscriptCast.Hash(new {anchors,later=ObservationConditions(encounter)});
    }

    private static ObserverAdaptation? CompileAdaptation(CharacterAdaptationPlan? plan,Func<ResponseSite,StoryTrigger> reference,
        Func<DevelopmentOption,RelationshipPath> path) => plan==null ? null :
        new(plan.FamiliarAfter,plan.SensitiveAfter,plan.RecoveryMinutes,plan.Experiences.Select(row=>
            new RoutineEpisode(reference(row.Site),row.Sense,row.Cue,row.Effect)).ToArray(),
            path(plan.Practised),path(plan.Cope),plan.CopingRelieves);
}
