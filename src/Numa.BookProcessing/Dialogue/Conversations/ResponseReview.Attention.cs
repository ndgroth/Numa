using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class ResponseReview
{
    private static object ObservationConditions(AdaptedScene scene)=>new
    {
        scene.Order,scene.Participants,scene.Present,scene.Evidence,Attention=scene.World?.Social?.Attention,
        Reality=scene.World?.Reality,Senses=scene.World?.WitnessSenses
    };

    private static string? AttentionEvidenceHash(DevelopmentPlan plan,ApprovedResponse response,AdaptedScene encounter,
        Func<int,AdaptedScene?> sceneAt,IReadOnlySet<ResponseSite>? verified=null)
    {
        if (plan.Attention is not {} attention) return null;
        if (!StudioSource.Short(attention.Meaning,400) || !StudioSource.Short(attention.Concern,400) ||
            attention.Meaning.Equals(attention.Concern,StringComparison.OrdinalIgnoreCase) ||
            attention.Threshold is <1 or >6 || attention.RetentionMinutes is <1 or >525600 ||
            attention.Details is not {Count:>=1 and <=ObserverAttention.Limit} ||
            attention.Attend?.Recall==null || attention.Redirect?.Recall==null ||
            attention.Attend.Recall.Order!=plan.Pursue?.Recall?.Order || attention.Redirect.Recall.Order!=attention.Attend.Recall.Order ||
            (attention.HideFrom==null)!=(attention.WitnessCue==null) ||
            attention.HideFrom is {} person && (person==response.Effect.ActorRole || person==response.Effect.SubjectRole ||
                !encounter.Participants.Any(p=>p.PersonId==person && p.ObservesActions && p.Evidence.Count>0) ||
                !StudioSource.Short(attention.WitnessCue,240) ||
                !encounter.Passage.Contains(attention.WitnessCue!,StringComparison.Ordinal)))
            throw new InvalidDataException("Choose a private meaning and concern, a sensitivity threshold, a duration and two distinct paths at the same return.");

        var anchors=new List<object>();
        var previous=response.Effect.Order+1;
        var seen=new HashSet<(int,int,string)>();
        foreach (var (index,item) in attention.Details.Index())
        {
            if (item?.Site is not {} site || verified?.Contains(site)==false ||
                site.SubjectRole!=response.Effect.SubjectRole || site.ActorRole!=response.Effect.ActorRole ||
                site.Order<previous || site.Order>plan.Order || site==response.Repair ||
                sceneAt(site.Order) is not {} scene || site.Choice<1 || site.Choice>scene.Choices.Count ||
                !scene.Participants.Any(p=>p.PersonId==site.ActorRole && p.Evidence.Count>0 &&
                    (item.Sense!="sight" || p.ObservesActions)) ||
                scene.Choices[site.Choice-1] is not {Participation:null,Account:null,Quiet:false} choice ||
                site.Order==plan.Order && (!site.Stays || choice.Minutes>=plan.Delay) ||
                item.Sense is not ("sight" or "sound" or "words") || !seen.Add((site.Order,site.Choice,item.Sense)) ||
                !StudioSource.Short(item.Cue,240) || item.Cue.Length<3 ||
                !choice.Outcome.Contains(item.Cue,StringComparison.Ordinal) ||
                item.Pull is <0 or >3 || item.Avoidance is <0 or >3 || item.Pull+item.Avoidance==0 ||
                (item.EarlierRow==null)!=(item.Adaptation==null) ||
                item.EarlierRow is int row && (row<1 || row>index || item.Adaptation is not ("anticipate" or "habituate") ||
                    attention.Details[row-1].Site.Order>=site.Order))
                throw new InvalidDataException("Cite an exact sensory detail in a real choice after the response. A changed reaction needs a detail from an earlier scene.");
            previous=site.Order;
            anchors.Add(new { site.Choice, choice.Hearing, conditions=ObservationConditions(scene) });
        }
        var publicLines=plan.VisibleOutcomes
            .Concat(attention.Details.Select(item=>item.Cue)).Append(response.Passage).Append(response.Recall?.Label)
            .Append(response.Recall?.Passage).Append(plan.Concealment?.Challenge).Append(plan.Concealment?.Ordinary)
            .Append(plan.Concealment?.Acknowledgement);
        if (publicLines.OfType<string>().Any(line=>line.Contains(attention.Meaning,StringComparison.OrdinalIgnoreCase) ||
            line.Contains(attention.Concern,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Keep the actor's private associations out of public gestures and choices.");
        return ManuscriptCast.Hash(new { anchors, later=ObservationConditions(encounter) });
    }

    private static ObserverAttention? CompileAttention(CharacterAttentionPlan? plan,Func<ResponseSite,StoryTrigger> reference,
        Func<DevelopmentOption,RelationshipPath> path)
    {
        if (plan==null) return null;
        var details=plan.Details.Select(item=>new AttentionDetail(reference(item.Site),item.Sense,item.Cue,
            item.Pull,item.Avoidance,item.EarlierRow,item.Adaptation)).ToArray();
        return new(plan.Threshold,plan.RetentionMinutes,details,path(plan.Attend),path(plan.Redirect),
            plan.HideFrom,plan.WitnessCue);
    }
}
