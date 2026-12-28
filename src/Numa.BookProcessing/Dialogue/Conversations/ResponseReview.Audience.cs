using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class ResponseReview
{
    private static string? AudienceEvidence(StudioDraft draft,string actor,AdaptedScene site,DevelopmentPlan plan)
    {
        if (plan.Audience is not {} audience) return null;
        if (audience.Conditions is not {Count:>=1 and <=AudienceCondition.Limit})
            throw new InvalidDataException("Choose one to four conditions at the later encounter.");
        var members=new HashSet<(string,string)>();
        foreach (var rule in audience.Conditions)
        {
            if (rule==null || rule.ObserverId==actor || rule.ObserverId==site.Viewpoint ||
                !site.Present.Contains(rule.ObserverId) || !members.Add((rule.ObserverId,rule.Condition)) ||
                !StudioSource.Short(rule.Cue,240) || rule.Cue.Length<6 || !site.Passage.Contains(rule.Cue,StringComparison.Ordinal) ||
                !site.Participants.Any(p=>p.PersonId==rule.ObserverId && p.Evidence.Count>0 &&
                    (rule.Condition!="watching" || p.ObservesActions) && (rule.Condition!="earshot" || p.HearsSpeech)))
                throw new InvalidDataException("Choose a distinct observer and condition with a cited opportunity in this encounter.");
        }
        if (audience.Conditions.Any(c=>c.Tactic=="reveal")!=(audience.Reveal!=null) ||
            audience.Conditions.Any(c=>c.Tactic=="divert")!=(audience.Divert!=null) ||
            audience.HoldByDefault && audience.Reveal==null && audience.Divert==null)
            throw new InvalidDataException("Match each audience tactic to a visible response and leave a possible action.");
        foreach (var option in new[] {audience.Reveal,audience.Divert}.OfType<DevelopmentOption>())
            if (option.Recall==null || option.Recall.Order!=plan.Pursue?.Recall?.Order)
                throw new InvalidDataException("Use the same return scene for each audience response.");
        var identities=audience.Conditions.Select(rule=>new {rule.ObserverId,
            Person=draft.CastIdentities?.ActorFor(rule.ObserverId,site.Chapter)});
        return ManuscriptCast.Hash(new { identities,Attention=site.World?.Social?.Attention,
            Reality=site.World?.Reality,Senses=site.World?.Senses,Witnesses=site.World?.WitnessSenses,site.Capabilities });
    }
}
