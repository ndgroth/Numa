namespace Numa.BookStudio;

internal static partial class CastNetwork
{
    private sealed record Note(int Chapter,string Actor,string? Target,StudioEvidence Source,string Kind,
        string? Interpretation,bool Reviewed=true);

    // Reuse publication validation. A saved interpretation must survive the
    // current edition's identity, chronology, dissent and quotation checks.
    private static IEnumerable<Note> Notes(StudioDraft draft,ImportedBook source,CancellationToken token)
    {
        if (draft.Literary is not {} reading || reading.SourceHash!=source.Sha256) yield break;
        if (CharacterStudies.Problems(draft,source).Count==0)
        {
            foreach (var actor in draft.Cast)
            {
                token.ThrowIfCancellationRequested();
                foreach (var finding in CharacterStudies.UsableFindings(actor.Study))
                {
                    if (finding.Basis is not ("source" or "inference")) continue;
                    yield return new(finding.Chapter,actor.Id,finding.Toward,finding.Evidence,
                        $"{finding.Aspect} ({finding.Basis})",finding.Statement);
                    if (finding.Earlier is {} earlier)
                        yield return new(0,actor.Id,null,earlier,"Earlier evidence",null);
                }
            }
            foreach (var arc in reading.Outlook?.Arcs ?? [])
            foreach (var point in arc.Points)
                yield return new(point.Chapter,arc.ActorId,arc.TowardId,point.Evidence,
                    $"Outlook · {arc.Dimension}",point.Cue);
            foreach (var episode in reading.Influence?.Episodes ?? [])
            {
                yield return new(episode.Attempt.Chapter,episode.ActorId,episode.RecipientId,episode.Attempt.Evidence,
                    "Attempt to influence",episode.Attempt.Cue);
                foreach (var step in episode.Steps)
                    yield return new(step.Citation.Chapter,step.ActorId,
                        step.ActorId==episode.RecipientId && step.Kind is "response" or "trust" ? episode.ActorId : null,
                        step.Citation.Evidence,$"Influence · {step.Kind}",step.Value);
            }
        }

        // A playable proposal is a possibility. It can identify useful
        // social context but cannot fill a gap in the character study.
        token.ThrowIfCancellationRequested();
        if (draft.Initiatives is {} initiative && InitiativeReview.Problems(draft,source).Count==0)
            foreach (var goal in initiative.Goals)
            {
                yield return new(goal.Chapter,goal.ActorId,goal.SourceId,goal.Evidence,
                    "Possible inquiry",goal.Objective,false);
                foreach (var visit in goal.Revisits ?? [])
                    yield return new(visit.Chapter,goal.ActorId,visit.ContactId,visit.Evidence,
                        "Possible follow-up",visit.Purpose,false);
                if (goal.Sharing is {} share)
                    yield return new(goal.Chapter,goal.ActorId,share.RecipientId,share.Evidence,
                        "Possible report",null,false);
            }

        token.ThrowIfCancellationRequested();
        if (draft.Ambitions is not {} study || AmbitionReview.Problems(draft,source).Count!=0) yield break;
        foreach (var segment in study.Segments ?? [study])
        {
            foreach (var contest in segment.Plans)
            {
                yield return new(contest.Chapter,contest.First.ActorId,contest.Second.ActorId,contest.First.Evidence,
                    "Possible competition",contest.First.Aim,false);
                yield return new(contest.Chapter,contest.Second.ActorId,contest.First.ActorId,contest.Second.Evidence,
                    "Possible competition",contest.Second.Aim,false);
            }
            if (segment.Circle is not {} circle) continue;
            int at=segment.Plans[1].Chapter;
            yield return new(at,circle.WitnessId,circle.ListenerId,circle.Report,
                "Possible testimony",null,false);
            if (circle.Confidence is {} confidence)
                yield return new(at,circle.ListenerId,circle.WitnessId,confidence,
                    "Grounds for trust",null,false);
            yield return new(at,circle.ListenerId,circle.HelperId,circle.SharedAim,
                "Possible cooperation",circle.Interpretation,false);
        }
    }
}
