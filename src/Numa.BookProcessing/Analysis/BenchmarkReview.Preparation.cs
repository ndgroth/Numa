using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed partial record BenchmarkReview
{
    internal static async Task<StudioDraft> PrepareAsync(StudioDraft draft,ImportedBook source,IReadOnlyList<string> roles,
        EditionBenchmark? reference,IStoryProvider provider,string cache,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!draft.IncludesCompleteSource || draft.Literary?.SourceHash!=source.Sha256 ||
            Valid(draft,source) || draft.DecisionReview!=null || draft.Direction!=null) return draft;
        progress?.Report(new("Checking the first edition",0,1,"Comparing prepared scenes and playing a sample of opening decisions."));
        if (ConsequenceEditing.TryCompile(draft,source,roles,token) is not {} first) return draft;
        var before=await EditionBenchmark.MeasureAsync(first,token);
        if (!before.Matches(first)) return draft;
        if (reference?.Valid()!=true) reference=null;
        var priorities=Prioritize(before,reference);
        int additions=0;
        var rounds=new List<ImprovementRound>();
        var current=before;
        var limit=draft.Literary.WholeBook?.Hierarchy?.Depth=="comprehensive" ? 3 : 2;
        while (rounds.Count<limit && priorities.Contains("World completeness"))
        {
            token.ThrowIfCancellationRequested();
            var gap=Compare(current,reference).Single(m=>m.Subject.Area=="World completeness");
            var measure=gap.Subject;
            if (measure.Passed==measure.Total || gap.Difference is >=0) break;
            var candidate=await BenchmarkWorld.RevisitAsync(draft,source,provider,cache,progress,token);
            var changes=candidate.Scenes.Zip(draft.Scenes).Where(p=>p.First!=p.Second).Select(p=>p.First).ToArray();
            if (changes.Length==0)
            {
                rounds.Add(new(0,0,measure.Passed,measure.Passed,"No additional scene had unambiguous evidence."));
                break;
            }
            if (changes.Length>3 || changes.Any(s=>s.Details.Count!=1) ||
                ConsequenceEditing.TryCompile(candidate,source,roles,token) is not {} improved ||
                !ConfirmInspections(first,improved,candidate,changes,token))
            {
                rounds.Add(new(changes.Length,0,measure.Passed,measure.Passed,"The candidate failed compilation or inspection replay."));
                break;
            }
            var after=await EditionBenchmark.MeasureAsync(improved,token);
            if (!after.Matches(improved) || after.Played<current.Played ||
                !after.Measures.Zip(current.Measures).All(p=>p.First.Total>=p.Second.Total &&
                    p.First.Passed>=p.Second.Passed+(p.First.Area=="World completeness" ? changes.Length : 0)))
            {
                rounds.Add(new(changes.Length,0,measure.Passed,measure.Passed,"The replay failed to confirm a gain without regression."));
                break;
            }
            draft=candidate;
            first=improved;
            current=after;
            additions+=changes.Length;
            rounds.Add(new(changes.Length,changes.Length,measure.Passed,measure.Passed+changes.Length,
                "Inspection, typed input, reload and onward play verified."));
            if (changes.Length<3) break;
        }
        int exchanges=0;
        if (before.Played==0 || priorities.Any(p=>p is "Reader agency" or "Relationship intelligence" or "Causal understanding"))
        {
            var revision=ExchangeReview.Improve(draft,source,roles,first,token);
            if (revision!=draft && ConsequenceEditing.TryCompile(revision,source,roles,token) is {} package)
            {
                var after=await EditionBenchmark.MeasureAsync(package,token);
                if (after.Matches(package) && after.Played>=current.Played &&
                    after.Measures.Zip(current.Measures).All(m=>m.First.Total>=m.Second.Total && m.First.Passed>=m.Second.Passed) &&
                    await ReplayAsync(before,package,progress,token)==before.Controls.Count)
                {
                    exchanges=revision.Scenes.Zip(draft.Scenes).Count(p=>p.First!=p.Second);
                    draft=revision;
                }
            }
        }
        progress?.Report(new("First edition checked",1,1,
            $"{priorities.Length} review priorities. {additions} additional inspections verified."));
        var review=new BenchmarkReview(1,source.Sha256,"",before,reference,priorities,0,additions)
            {WorldAdditions=additions,Rounds=rounds,ExchangeAdditions=exchanges};
        return review.Finish(draft);
    }

    internal async Task<StudioDraft> ConfirmAsync(StudioDraft baseline,StudioDraft candidate,ImportedBook source,
        IReadOnlyList<string> roles,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Before.Controls.Count==0 || baseline==candidate) return Finish(candidate);
        int preserved=ConsequenceEditing.TryCompile(candidate,source,roles,token) is {} package
            ? await ReplayAsync(Before,package,progress,token) : 0;
        bool reverted=preserved!=Before.Controls.Count;
        var retained=reverted ? baseline with {Routing=candidate.Routing} : candidate;
        return (this with {Preserved=preserved,Reverted=reverted}).Finish(retained);
    }

    private static async Task<int> ReplayAsync(EditionBenchmark before,StoryPackage package,
        IProgress<StudioProgress>? progress,CancellationToken token)
    {
        int preserved=0;
        var edition=VirtualReaders.Edition(package);
        foreach (var original in before.Controls)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Replaying original decisions",preserved,before.Controls.Count,
                "Checking the same viewpoint, opening, actions and earned opportunities after revision."));
            RouteComparison? result;
            try
            {
                result=(await MatchedHistory.SearchRouteAsync(edition,original.Role,original.First.Id,
                    original.Second.Id,token,original.Chapter,original.SceneId)).Comparison;
            }
            catch (InvalidOperationException) {break;}
            if (result==null || !Preserves(original,result)) break;
            preserved++;
        }
        return preserved;
    }

    internal static bool Preserves(RouteComparison original,RouteComparison result)
    {
        if (result.SceneId!=original.SceneId || result.Role!=original.Role || result.ScenarioId!=original.ScenarioId ||
            result.First.Id!=original.First.Id || result.Second.Id!=original.Second.Id ||
            result.First.Label!=original.First.Label || result.Second.Label!=original.Second.Label ||
            !result.Approach.SequenceEqual(original.Approach) || !result.Result.Reloaded) return false;
        foreach (var proof in original.Result.VerifiedChoices)
            if (!result.Result.VerifiedChoices.Any(p=>p.Verified && p.Step==proof.Step && p.Branch==proof.Branch &&
                p.ActionId==proof.ActionId && p.Label==proof.Label)) return false;
        foreach (var step in original.Result.Steps.Where(s=>s.Step>0 && s.SharedAction!=null))
        {
            var prior=step.Differences.Where(d=>d is "knowledge" or "social context" or "development" or
                "conditions" or "possessions" or "character outlook").ToArray();
            if (prior.Length>0 && !result.Result.Steps.Any(s=>s.Step==step.Step && s.SharedAction==step.SharedAction &&
                prior.All(s.Differences.Contains))) return false;
        }
        return true;
    }

    internal StudioDraft Finish(StudioDraft draft)
    {
        var complete=this with
        {
            Revisited=draft.Direction?.Targets.Count??0,
            Repairs=WorldAdditions+ExchangeAdditions+(draft.DecisionReview?.Verified.Count??0)
        };
        return draft with {BenchmarkReview=complete with {Fingerprint=complete.Stamp(draft)}};
    }

    private static bool ConfirmInspections(StoryPackage original,StoryPackage edition,StudioDraft draft,
        AdaptedScene[] changes,CancellationToken token)
    {
        var probe=new AgencyPlaytest(edition);
        var prior=new AgencyPlaytest(original);
        foreach (var scene in changes)
        {
            token.ThrowIfCancellationRequested();
            int position=draft.Scenes.Count(s=>s.Viewpoint==scene.Viewpoint && s.Order<scene.Order);
            var id=EditionCompiler.RouteSceneId(scene.Viewpoint,position);
            if (edition.Book.FindScene(id) is not {} target || original.Book.FindScene(id) is not {} earlier ||
                prior.HistoryVisits(earlier,token).FirstOrDefault() is not {} baseline ||
                probe.HistoryVisits(target,token).FirstOrDefault() is not {} entry) return false;
            var detail=scene.Details[0];
            var command="inspect "+detail.Name;
            var menu=StoryEngine.Available(edition.Book,entry);
            if (StoryEngine.ResolveCustom(original.Book,baseline,command)!=null ||
                StoryEngine.ResolveCustom(edition.Book,entry,command) is not {} inspect ||
                !menu.Any(m=>m.Id==inspect && m.Passage==detail.Description) ||
                !StoryEngine.Available(original.Book,baseline).All(m=>menu.Any(n=>n.Id==m.Id && n.Label==m.Label)))
                return false;
            try
            {
                var restored=EditionPlaytest.Restore(StoryEngine.Apply(edition.Book,entry,inspect));
                if (restored.SceneId!=id || restored.Turns[^1].Passage!=detail.Description ||
                    !StoryEngine.Available(edition.Book,restored).Any(m=>m.To!=null && m.To!=id)) return false;
            }
            catch (InvalidOperationException) { return false; }
        }
        return true;
    }
}
