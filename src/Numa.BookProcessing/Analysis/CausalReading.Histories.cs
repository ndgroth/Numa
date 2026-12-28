namespace Numa.BookStudio;

internal static partial class CausalReading
{
    // Private evidence is a projection for the history planner only. It never
    // creates a public thread, a character memory or an action on the source route.
    internal static IEnumerable<LiteraryObservation> Observations(StudioDraft draft)
    {
        var existing=draft.Literary?.Observations ?? [];
        if (draft.Causality is not {} study) return existing;
        var additional=study.Perspectives.SelectMany(p=>p.Passages).Where(p=>p.Observed && p.Order!=null)
            .Select(p=>new LiteraryObservation(p.Chapter,p.Evidence,"event","source",
                p.Evidence.Quote,[p.Name],p.Name,2));
        return existing.Concat(additional);
    }

    internal static IEnumerable<DevelopmentReview> Reviews(StudioDraft draft) =>
        (draft.Literary?.Reviews ?? []).Concat(Additional(draft)).Concat(EventReviews(draft))
            .Concat(ExcerptLinks(draft).Select(e=>e.Review));

    // Use this evidence only as the starting point of a local choice.
    // It is not a paragraph-wide dependency or a reason to reset a timer.
    internal static IEnumerable<(AdaptedScene Origin,int Chapter,string Actor,DevelopmentReview Review)>
        ExcerptLinks(StudioDraft draft)
    {
        if (draft.Causality is not {} study || draft.Literary is not {} reading) yield break;
        var mixed=MixedPassages(draft);
        foreach (var role in study.Perspectives)
        foreach (var pair in role.Findings)
        {
            if (pair is not { Decision:"supported",Discovery:{ ExcerptOrder:int order } proof }) continue;
            var start=role.Passages[pair.From-1];
            var end=role.Passages[pair.To-1];
            if (start.Order!=null || end.Order is not int target || order>=target ||
                mixed.Contains(end.Evidence.ParagraphId) || !start.Observed || !end.Observed ||
                reading.Reviews.Any(r=>Overlaps(start.Evidence,r.Earlier) && Overlaps(end.Evidence,r.Later))) continue;
            var cue=new StudioEvidence(start.Evidence.ParagraphId,proof.CauseQuote);
            if (draft.Scenes.FirstOrDefault(s=>s.Viewpoint==role.Viewpoint && s.Order==order) is not {} scene ||
                scene.Passage!=cue.Quote || !scene.Evidence.Contains(cue) || scene.InterventionAfter!=null ||
                scene.Present.Count!=0 || scene.Participants.Count!=0 || scene.Speech.Count!=0 ||
                scene.ReviewFindings.Count!=0 || !BookProjectImporter.ContainsPhrase(scene.Passage,start.Name)) continue;
            var id="excerpt-"+ManuscriptCast.Hash(new { study.Fingerprint,role.Viewpoint,cue,end })[..24];
            yield return (scene,end.Chapter,start.Name,new(id,"arc",pair.Reason,cue,end.Evidence,"consequence",pair.Mechanism!));
        }
    }

    // Expose an already approved event to the editor using the precise
    // citation. Do not feed this pair into whole-paragraph timer rules.
    private static IEnumerable<DevelopmentReview> EventReviews(StudioDraft draft)
    {
        if (draft.Causality==null || draft.Histories==null) yield break;
        foreach (var path in draft.Histories.Paths.Where(p=>p.RetainedEvent!=null))
        {
            var role=draft.Causality.Perspectives.FirstOrDefault(r=>r.Viewpoint==path.Viewpoint);
            if (role!=null && role.Findings.FirstOrDefault(f=>f.Decision=="supported" && f.EffectQuote==path.Later.Quote &&
                role.Passages[f.From-1].Evidence==path.Earlier &&
                role.Passages[f.To-1].Evidence.ParagraphId==path.Later.ParagraphId) is {} claim)
                yield return new(path.ThreadId,"arc",claim.Reason,path.Earlier,path.Later,"consequence",claim.Mechanism!);
        }
    }

    internal static IEnumerable<DevelopmentReview> Additional(StudioDraft draft)
    {
        if (draft.Causality is not {} study || draft.Literary is not {} reading) yield break;
        foreach (var role in study.Perspectives)
        foreach (var pair in role.Findings)
        {
            // The sentence-specific proposal has its own stronger criteria.
            // Never project a part of an event as a whole-paragraph cause.
            if (pair.Decision!="supported" || pair.EffectQuote!=null ||
                role.Findings.Any(other=>other.To==pair.From && other.EffectQuote!=null) ||
                role.Passages[pair.From-1].Order==null ||
                role.Passages[pair.To-1].Order==null) continue;
            var early=role.Passages[pair.From-1].Evidence;
            var late=role.Passages[pair.To-1].Evidence;
            if (reading.Reviews.Any(r=>Overlaps(early,r.Earlier) && Overlaps(late,r.Later))) continue;
            var id="cause-"+ManuscriptCast.Hash(new { study.SourceHash,role.Viewpoint,early,late })[..24];
            yield return new(id,"arc",pair.Reason,early,late,"consequence",pair.Mechanism!);
        }
    }

    internal static HashSet<string> MixedPassages(StudioDraft draft) => (draft.Causality?.Perspectives ?? [])
        .SelectMany(role=>role.Findings.Where(f=>f.EffectQuote!=null || f.Discovery?.ExcerptOrder!=null)
            .Select(f=>role.Passages[(f.EffectQuote!=null ? f.To : f.From)-1].Evidence.ParagraphId))
        .ToHashSet(StringComparer.Ordinal);

    // A broad literary thread must not circumvent a contrary source test
    // of the very same events. Keep legacy plans tied to their old evidence.
    internal static Func<DevelopmentReview,bool> PermittedLinks(StudioDraft draft)
    {
        if (draft.Causality is not { Version:>=2 } study) return _=>true;
        var excluded=study.Perspectives.SelectMany(role=>role.Findings
            .Where(f=>f.Decision is "unsupported" or "conflict" or "unverified" or "conditional")
            .Select(f=>(From:role.Passages[f.From-1].Evidence,To:role.Passages[f.To-1].Evidence))).ToArray();
        return review=>!excluded.Any(pair=>Overlaps(review.Earlier,pair.From) && Overlaps(review.Later,pair.To));
    }

    internal static IEnumerable<StudioEvidence> Uncertain(StudioDraft draft,AlternativeHistory path)
    {
        if (draft.Causality==null) yield break;
        foreach (var role in draft.Causality.Perspectives.Where(p=>p.Viewpoint==path.Viewpoint))
        foreach (var pair in role.Findings)
        {
            if (pair.EffectQuote==null && pair.Decision is not ("disputed" or "unverified" or "conflict" or "conditional")) continue;
            if (role.Passages[pair.From-1].Chapter>=path.Chapter ||
                pair.EffectQuote!=null && draft.Histories is { SeparatesEvents:true })
                yield return role.Passages[pair.To-1].Evidence;
        }
    }
}
