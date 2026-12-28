using Numa.Core;

namespace Numa.BookStudio;

internal static partial class AlternativeHistories
{
    private sealed record Preservation(StudioEvidence Evidence,StudioEvidence Cause,bool Before);

    // An event inside a paragraph can be used as a single intervention
    // target. It is not a paragraph-wide dependency for any other route.
    private static IEnumerable<Candidate> SeparateEvents(StudioDraft draft,ImportedBook source)
    {
        if (draft.Causality is not {} study || draft.Literary is not {} reading) yield break;
        var index=new SceneEvidenceIndex(source);
        foreach (var role in study.Perspectives)
        {
            var route=draft.Scenes.Where(s=>s.Viewpoint==role.Viewpoint).OrderBy(s=>s.Order).ToArray();
            if (route.DistinctBy(s=>s.Order).Count()!=route.Length) continue;
            foreach (var group in role.Findings.GroupBy(f=>f.To))
            {
                if (group.OrderBy(f=>f.From).ToArray() is not [var prior,var later] ||
                    prior is not { Decision:"supported",EffectQuote:{} independent } ||
                    later is not { Decision:"supported",EffectQuote:{} prevented }) continue;

                // Only intervene after the independent cause has already
                // occurred. A shorter route cannot skip its setup.
                var start=role.Passages[prior.From-1];
                var choice=role.Passages[later.From-1];
                var end=role.Passages[later.To-1];
                if (!start.Observed || !choice.Observed || !end.Observed ||
                    start.Order==null || choice.Order==null || end.Order==null ||
                    start.Order>=choice.Order || choice.Order>=end.Order ||
                    !index.Locate(end.Evidence,end.Chapter,out var paragraph,out _) ||
                    paragraph.Text!=end.Evidence.Quote ||
                    FullBookCompiler.Sentences(paragraph.Text) is not [var first,var second] ||
                    !IndependentSentence(first) || !IndependentSentence(second) ||
                    !(first==independent && second==prevented || first==prevented && second==independent))
                    continue;

                var at=Array.FindIndex(route,s=>s.Order==choice.Order);
                if (at<0 || at+1>=route.Length || route[at+1].Order!=end.Order ||
                    !source.Chapters.SkipWhile(c=>c.Number!=choice.Chapter).Skip(1).Take(1).Any(c=>c.Number==end.Chapter))
                    continue;
                var origin=route[at];
                var target=route[at+1];
                if (!Standalone(origin,false,choice.Evidence) || !Standalone(target,false,end.Evidence) ||
                    !IsIndependentReturn(target) || !SameSite(origin,target) ||
                    target.Passage!=paragraph.Text || target.SourceContext!=paragraph.Text ||
                    SpeechAttribution.QuotationRanges(paragraph.Text).Any()) continue;

                var mixed=end.Evidence.ParagraphId;
                if (reading.Reviews.Any(r=>r.Later.ParagraphId==mixed || r.Earlier.ParagraphId==mixed) ||
                    role.Findings.Any(f=>f.Decision!="unsupported" &&
                        (f.To==later.From && f.From==prior.From || f.From==later.From && f.To!=later.To)) ||
                    draft.EventRules.Any(r=>r.SiteSceneId==EditionCompiler.RouteSceneId(role.Viewpoint,at+1) ||
                        !string.IsNullOrWhiteSpace(r.Evidence) && paragraph.Text.Contains(r.Evidence,StringComparison.Ordinal))) continue;

                var keep=new Preservation(new(mixed,independent),start.Evidence,first==independent);
                var id="event-"+ManuscriptCast.Hash(new { study.Fingerprint,role.Viewpoint,choice,end,keep })[..24];
                yield return new(id,origin,choice.Name,end.Chapter,choice.Evidence,new(mixed,prevented),[],
                    null,null,0,keep);
            }
        }
    }

    private static bool IndependentSentence(string sentence) =>
        sentence.Length>0 && sentence[^1] is '.' or '!' or '?' or '…' &&
        sentence.Count(char.IsLetter)>=8 && !sentence.Any(char.IsControl);

    // The writer supplies only the new material. Review the same complete
    // scene that the compiler will actually display on either decision.
    private static HistoryStory? Assemble(Candidate candidate,HistoryStory? story)
    {
        if (story==null || candidate.Preserve is not {} kept) return story;
        if (!Short(story.Reckoning,550))
            throw new InvalidDataException("A short replacement is required for the prevented event.");
        return story with { Reckoning=kept.Before ? kept.Evidence.Quote+" "+story.Reckoning :
            story.Reckoning+" "+kept.Evidence.Quote };
    }

    private static bool Preserved(Candidate candidate,HistoryStory story,Preservation kept)
    {
        var retained=kept.Evidence.Quote;
        var scene=story.Reckoning;
        if (kept.Before ? !scene.StartsWith(retained+" ",StringComparison.Ordinal) :
            !scene.EndsWith(" "+retained,StringComparison.Ordinal)) return false;
        var replacement=kept.Before ? scene[(retained.Length+1)..] : scene[..^(retained.Length+1)];
        if (!Short(replacement,550)) return false;
        var source=StudioSource.Key(candidate.Later.Quote);
        var unchanged=StudioSource.Key(retained);
        var actions=new[] { story.Prepare,story.Withdraw,story.Commit,story.Pursue,story.Relent };
        var endings=new[] { story.Close,story.Fulfil,story.Combine };
        var words=actions.SelectMany(Words).Concat(endings.SelectMany(e=>new[]{ e.Label,e.Outcome,e.Title,e.Passage }))
            .Concat([story.Goal,story.Dilemma,replacement]).Select(StudioSource.Key);
        return !words.Any(text=>text.Contains(source,StringComparison.Ordinal) ||
            text.Contains(unchanged,StringComparison.Ordinal));
    }

    // Later world and possession preparation can introduce a timed event,
    // a handoff or a new observer. Drop just the optional route in that
    // case. Persisted plans still undergo strict validation in Problems.
    private static HistoryPreparation RecheckEvents(StudioDraft draft,ImportedBook source,HistoryPreparation plan)
    {
        var candidates=Select(draft,source);
        var paths=plan.Paths.Where(path=>path.RetainedEvent==null || candidates.Any(c=>
            c.Preserve!=null && c.ThreadId==path.ThreadId && c.Origin.Viewpoint==path.Viewpoint &&
            c.Origin.Order==path.OriginOrder && path with { Dependencies=c.Dependencies }==Bind(c,path.Story))).ToArray();
        return plan with { Paths=paths,InvalidReplies=plan.InvalidReplies+plan.Paths.Count-paths.Length };
    }
}
