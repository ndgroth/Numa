using Numa.Core;

namespace Numa.Web.Services;

// A private inspection projects possible consequences of verified encounters.
// Never include dialogue, private beliefs or a prediction in a writer request.
public sealed record CharacterForecast(string Continuity,string Emotion,string Relationship)
{
    private static readonly CharacterForecast Unknown=new(
        "No recent pattern to compare.",
        "No clear evidence of an emotional shift.",
        "Too little shared history to predict a change.");

    public static CharacterForecast For(CharacterInspection inspection)
    {
        var mind=inspection.Mind;
        if (mind.Revision<1 || mind.Minute<0 || string.IsNullOrWhiteSpace(mind.TargetId) ||
            string.IsNullOrWhiteSpace(mind.ActorId) || mind.TargetId==mind.ActorId) return Unknown;
        bool Recent(int turn)=>turn>0 && turn<=mind.Revision && mind.Revision-turn<=24;
        var journey=inspection.Journey is {FirstTurn:>0,OpenIncidents:>=0,ActsOfSupport:>=0} path &&
            path.FirstTurn<=path.LatestTurn && Recent(path.LatestTurn) &&
            path.TurningPoints is {Length:>0 and <=12} && path.TurningPoints[^1]==path.LatestTurn &&
            path.TurningPoints.All(t=>t>=path.FirstTurn && t<=path.LatestTurn) ? path : null;
        var cue=mind.Interpretations.Take(8).Where(i=>Recent(i.Revision) && i.Minute>=0 && i.Minute<=mind.Minute &&
                i.Status is "tentative" or "reinforced" && i.Confidence is >=50 and <=100 && i.RevisitedAt==null)
            .MaxBy(i=>i.Revision);
        // A static disposition, even a strong one, cannot stand in for contact.
        if (journey==null && cue==null) return Unknown;
        if (journey is {Course:"repaired" or "pressure withdrawn"} && cue?.Revision<journey.LatestTurn)
            cue=null;
        var expected=mind.Expectation is {Status:"tentative" or "reinforced" or "revised",Samples:>=2 and <=8,
            Confidence:>=60 and <=100,FirstTurn:>0} prior && prior.FirstTurn<prior.LatestTurn &&
            Recent(prior.LatestTurn) && prior.LatestTurn>=Math.Max(journey?.LatestTurn??0,cue?.Revision??0)
            ? prior : null;

        var continuity=journey switch
        {
            {OpenIncidents:>0,Course:"support after a breach"} =>
                $"Support through turn {journey.LatestTurn} leaves a breach open. Check any claim of full trust.",
            {OpenIncidents:>0} =>
                $"A breach remained open at turn {journey.LatestTurn}. Sudden forgiveness needs a repair.",
            {Course:"pressure withdrawn"} =>
                $"Pressure ended at turn {journey.LatestTurn}. Relief alone does not establish trust.",
            _=>cue?.Impulse switch
            {
                "verify" or "pause" or "distance" =>
                    $"The exchange at turn {cue.Revision} suggests caution. An abrupt welcome needs a reason.",
                "listen" when cue.Status=="reinforced" =>
                    $"Openness persisted through turn {cue.Revision}. Check an unexplained hostile reply.",
                _=>Unknown.Continuity
            }
        };
        var relationship=journey switch
        {
            {OpenIncidents:>0} when expected?.Expected=="pressure" =>
                $"Pressure recurred across {expected.Samples} encounters. More pressure may deepen the distance.",
            {OpenIncidents:>0,ActsOfSupport:>0,Course:"support after a breach"} =>
                $"Support through turn {journey.LatestTurn} may reopen conversation while trust remains unsettled.",
            {OpenIncidents:>0} =>
                $"A further demand may harden the boundary that was still open at turn {journey.LatestTurn}.",
            {Course:"repaired"} =>
                $"The repair at turn {journey.LatestTurn} may make a cautious approach easier.",
            {Course:"pressure withdrawn"} =>
                $"After the withdrawal at turn {journey.LatestTurn}, a question may meet less resistance than another demand.",
            {Course:"sustained support",ActsOfSupport:>=2} when cue?.Impulse is not ("verify" or "pause" or "distance") =>
                $"After {journey.ActsOfSupport} acts of support, another offer of help may be easier to hear.",
            _=>expected?.Expected switch
            {
                "pressure" or "a need for caution" =>
                    $"Across {expected.Samples} encounters, the pattern suggests more guarded replies.",
                "cooperation" => $"Across {expected.Samples} encounters, cooperation looks more likely to continue.",
                _=>Unknown.Relationship
            }
        };
        return new(continuity,Transition(mind),relationship);
    }

    private static string Transition(CharacterConsciousness mind)
    {
        // Opposing feelings can coexist. Only flag an abrupt replacement
        // unsupported by a later resolution, never the coexistence itself.
        var recent=mind.Emotions.Take(8).Where(e=>!e.Suppressed && e.Intensity is >=45 and <=100 &&
            e.Minute>=0 && mind.Minute-e.Minute is >=0 and <=60 &&
            e.Revision>=1 && mind.Revision-e.Revision is >=0 and <=3).ToArray();
        var last=recent.Where(e=>e.Kind is "apprehension" or "unease" or "fear" or "anxiety" or
            "anger" or "resentment").MaxBy(e=>e.Revision);
        if (last==null) return Unknown.Emotion;
        if (recent.Any(e=>e.Kind=="relief" && e.Revision>last.Revision))
            return $"Relief after turn {last.Revision} can ease tension without erasing it.";
        var warmth=recent.Where(e=>e.Kind is "warmth" or "gratitude" or "attachment").MaxBy(e=>e.Revision);
        if (warmth!=null && warmth.Revision!=last.Revision)
            return $"Warmth at turn {warmth.Revision} and tension at turn {last.Revision} can coexist. Check any complete reversal.";
        return $"Tension from turn {last.Revision} is still recent. A sudden return to ease needs support.";
    }
}
