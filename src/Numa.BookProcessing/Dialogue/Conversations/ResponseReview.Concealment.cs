using Numa.Core;

namespace Numa.BookStudio;

internal sealed partial class ResponseReview
{
    // Bind all three sightlines, the existing reviewed reply and both later
    // decisions into the same approval as the character's initiative.
    private static string? ConcealmentEvidence(StudioDraft draft,ApprovedResponse response,DevelopmentPlan plan,
        Func<int,AdaptedScene?> sceneAt,IReadOnlySet<ResponseSite>? verified=null)
    {
        if (plan.Concealment is not {} hidden) return null;
        var effect=response.Effect;
        static bool Quote(string text,string cue)=>StudioSource.Short(cue,240) && cue.Length>=6 &&
            text.Contains(cue,StringComparison.Ordinal);
        static bool Visible(AdaptedScene scene,string id)=>scene.Present.Contains(id) &&
            scene.Participants.Any(p=>p.PersonId==id && p.ObservesActions && p.Evidence.Count>0);
        if (hidden.Tactic?.Recall==null || hidden.Tactic.Recall.Order!=plan.Pursue?.Recall?.Order ||
            !StudioSource.Short(hidden.Aim,400) || !StudioSource.Short(hidden.Impression,400) ||
            hidden.Aim.Equals(hidden.Impression,StringComparison.OrdinalIgnoreCase) ||
            hidden.ObserverId==effect.ActorRole || hidden.ObserverId==effect.SubjectRole ||
            response.Spoken || !Quote(response.Passage,hidden.Tell) || hidden.WatchMinutes is <1 or >525600 ||
            sceneAt(effect.Order) is not {} opening || !Visible(opening,hidden.ObserverId) ||
            hidden.Probe==null || hidden.Correction==null || hidden.Probe.Order<=effect.Order ||
            hidden.Probe.Order>plan.Order || !hidden.Probe.CanPrecede(hidden.Correction))
            throw new InvalidDataException("Choose a visible gesture in the initial response, a third observer and two later choices in order.");
        var observer=draft.CastIdentities?.ActorFor(hidden.ObserverId,effect.Chapter);
        AdaptedScene Check(ResponseSite site,string cue)
        {
            if (verified?.Contains(site)==false || site.ActorRole!=effect.ActorRole || site.SubjectRole!=effect.SubjectRole ||
                site==response.Repair || site==response.Opportunity || sceneAt(site.Order) is not {} scene ||
                !Visible(scene,hidden.ObserverId) || !Visible(scene,site.ActorRole) ||
                draft.CastIdentities?.ActorFor(hidden.ObserverId,scene.Chapter)!=observer ||
                site.Choice<1 || site.Choice>scene.Choices.Count ||
                scene.Choices[site.Choice-1] is not {Quiet:false,Participation:null,Account:null} action ||
                !Quote(action.Outcome,cue) || site==hidden.Probe && site.Order==plan.Order &&
                    (!site.Stays || action.Minutes>=plan.Delay))
                throw new InvalidDataException("Quote the visible action in each outcome, with both people able to watch. Leave time to respond before the initiative.");
            return scene;
        }
        var probe=Check(hidden.Probe,hidden.ProbeCue);
        var correction=Check(hidden.Correction,hidden.CorrectionCue);
        var gestures=new[] {hidden.Challenge,hidden.Ordinary,hidden.Acknowledgement};
        if (gestures.Distinct(StringComparer.Ordinal).Count()!=3 ||
            gestures.Any(g=>!StudioSource.Short(g,240) || SpeechAttribution.QuotationRanges(g).Any()))
            throw new InvalidDataException("Give the observer three different visible reactions without dialogue.");
        var privateText=new[] {hidden.Aim,hidden.Impression,plan.Expectations?.Hope,plan.Expectations?.Concern,
            draft.Cast.Find(c=>c.Id==hidden.ObserverId)?.PrivateProfile}.Where(s=>!string.IsNullOrWhiteSpace(s)).ToArray();
        var publicLines=plan.VisibleOutcomes
            .Concat(gestures).Append(response.Passage).Append(response.Recall?.Label).Append(response.Recall?.Passage)
            .Append(hidden.ProbeCue).Append(hidden.CorrectionCue);
        if (publicLines.OfType<string>().Any(line=>privateText.Any(note=>line.Contains(note!,StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException("Keep the private aim, intended impression and editorial notes out of visible outcomes.");
        return ManuscriptCast.Hash(new { response.Passage, observer, sites=new[]{opening,probe,correction}
            .Select(s=>new {s.Order,s.Present,s.Participants,s.Evidence,Attention=s.World?.Social?.Attention}) });
    }
}
