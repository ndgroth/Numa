using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class ResponseReview
{
    // Both approval and publication bind every cited choice to the same
    // actor, subject and route as the relationship being developed.
    private static IReadOnlyList<AdaptedScene> ExpectationSites(DevelopmentPlan plan,ApprovedResponse response,
        Func<int,AdaptedScene?> sceneAt,
        IReadOnlySet<ResponseSite>? verified=null)
    {
        if (plan.Expectations is not {} prediction) return [];
        var effect=response.Effect;
        if (!StudioSource.Short(prediction.Hope,400) || !StudioSource.Short(prediction.Concern,400) ||
            prediction.Hope.Equals(prediction.Concern,StringComparison.OrdinalIgnoreCase) ||
            prediction.FadeMinutes is <1 or >525600 || prediction.Evidence is not {Count:>=2 and <=8})
            throw new InvalidDataException("Write two different private forecasts, a fading interval and two to eight observations.");

        var sites=new List<AdaptedScene>();
        var observations=new Dictionary<int,string>();
        var last=effect.Order;
        var firstHand=0;
        foreach (var item in prediction.Evidence)
        {
            if (item?.Site is not {} site || verified?.Contains(site)==false ||
                site.SubjectRole!=effect.SubjectRole || site.ActorRole!=effect.ActorRole || site.Order<=last ||
                site==response.Repair || sceneAt(site.Order) is not {} scene || scene.Evidence.Count==0 ||
                !scene.Participants.Any(p=>p.PersonId==site.ActorRole && p.ObservesActions && p.Evidence.Count>0) ||
                site.Choice<1 || site.Choice>scene.Choices.Count || site.Chapter!=scene.Chapter ||
                scene.Choices[site.Choice-1] is not {Participation:null,Account:null,Quiet:false,Message:null,
                    Timing:null,Inspection:null,Discretion:null} choice || !StudioSource.Short(item.Cue,240) ||
                item.Cue.Length<6 || !choice.Outcome.Contains(item.Cue,StringComparison.Ordinal) ||
                item.Weight is <1 or >3 || item.Effect=="resolves" && item.Weight!=1)
                throw new InvalidDataException("Select distinct later scenes in order. Quote a visible gesture by this viewpoint in each action outcome.");
            if (item.Effect is "supports" or "challenges" && item.EarlierOrder==null)
                firstHand++;
            else if (item.Effect is not ("resolves" or "reconsiders") || item.EarlierOrder is not int earlier ||
                !observations.TryGetValue(earlier,out var direction) || direction=="resolves")
                throw new InvalidDataException("A correction or repair must point to an earlier observation. A repair carries no new weight.");
            observations.Add(site.Order,item.Effect);
            sites.Add(scene);
            last=site.Order;
        }
        if (firstHand<2) throw new InvalidDataException("Use at least two independent observations before counting corrections and repairs.");
        var publicLines=plan.VisibleOutcomes
            .Concat(prediction.Evidence.Select(e=>e.Cue)).Append(response.Passage)
            .Append(response.Recall?.Label).Append(response.Recall?.Passage);
        if (publicLines.OfType<string>().Any(text=>text.Contains(prediction.Hope,StringComparison.OrdinalIgnoreCase) ||
            text.Contains(prediction.Concern,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Keep the actor's private forecasts out of visible actions and dialogue.");
        return sites;
    }

    private static RelationshipExpectations? CompileExpectations(ExpectationPlan? plan,Func<ResponseSite,StoryTrigger> bind)
    {
        if (plan==null) return null;
        var references=plan.Evidence.ToDictionary(item=>item.Site.Order,item=>bind(item.Site));
        return new(plan.FadeMinutes,plan.Evidence.Select(item=>new ExpectationEncounter(
            references[item.Site.Order],item.Effect,item.Cue,item.Weight,
            item.EarlierOrder is int earlier ? references[earlier] : null)).ToArray());
    }
}
