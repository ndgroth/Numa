using Numa.Core;

namespace Numa.BookStudio;

internal sealed record ExpectationComparison(string Full,string Control,int OmittedChapter,string Outcome);
internal sealed record SubtextComparison(string Outcome,AudienceReview Audience)
{
    internal bool WitnessRecorded=>Audience.Seen;
}

internal sealed partial class AgencyPlaytest
{
    private sealed record ExpectationStep(Scene Scene,StoryAction Action,ThemeAnnotation? Signal);

    // Take all cited decisions once, then fork at an actual visit. Replaying the
    // same suffix keeps a later change of route from masquerading as a memory.
    internal ExpectationComparison? CompareExpectation(ThemeAnnotation row,IReadOnlyList<ThemeAnnotation> readings,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (row.Expectation is not {} proposal || !row.Valid(book) || proposal.Signals is not { Count:>=2 and <=6 })
            return null;
        var target=book.FindScene(row.Site.SceneId)!;
        var rule=proposal.Bind(row,readings);
        if (!rule.Valid(book,target)) return null;
        return CompareHistory(row,readings,proposal.Signals.Select(s=>s.Chapter),token,
            state=>rule.Evaluate(book,target,state)?.Phase)?.Comparison;
    }

    internal SubtextComparison? CompareSubtext(ThemeAnnotation row,IReadOnlyList<ThemeAnnotation> readings,
        CancellationToken token)
    {
        if (row.Subtext is not {} proposal || !row.Valid(book) || !proposal.Valid(book,row,readings)) return null;
        var earlier=readings.Single(r=>r.Chapter==proposal.EarlierChapter);
        var pair=CompareHistory(row,readings,[earlier.Chapter],token,state=>
            state.Turns.TakeLast(4096).Any(t=>t.FromSceneId==earlier.Site.SceneId && t.ActionId==earlier.Site.ActionId &&
                t.Passage.Contains(earlier.OutcomeCue,StringComparison.Ordinal)) ? "experienced" : null,identical:true);
        if (pair is not {} result) return null;
        var target=book.FindScene(row.Site.SceneId)!;
        var after=result.After;
        var decision=target.Actions.Single(a=>a.Id==row.Site.ActionId);
        var audience=AudienceReview.Review(target,decision,after,proposal);
        if (proposal.Perception is {Spoken:{} words,RoleId:{} observer} study)
        {
            var first=target.RehearseListener(book,result.Before,decision,observer,study.Source,words,study.Gesture);
            var other=target.RehearseListener(book,result.Control,decision,observer,study.Source,words,study.Gesture);
            if (first!=null && first==other) audience=audience with {Trial=first};
        }
        return new(result.Comparison.Outcome,audience);
    }

    private (ExpectationComparison Comparison,Reading After,Reading Before,Reading Control)? CompareHistory(ThemeAnnotation row,
        IReadOnlyList<ThemeAnnotation> readings,IEnumerable<int> chapters,CancellationToken token,
        Func<Reading,string?> classify,bool identical=false)
    {
        token.ThrowIfCancellationRequested();
        var target=book.FindScene(row.Site.SceneId)!;
        var decision=target.Actions.Single(a=>a.Id==row.Site.ActionId);
        var signals=new List<ExpectationStep>();
        foreach (var chapter in chapters)
        {
            if (readings.Where(r=>r.Chapter==chapter).Take(2).ToArray() is not [var prior] ||
                prior.Chapter>=row.Chapter || signals.Count>0 && prior.Chapter<=signals[^1].Scene.Chapter ||
                !prior.Valid(book) || book.FindScene(prior.Site.SceneId) is not {} scene || !SameRoute(target,scene)) return null;
            signals.Add(new(scene,scene.Actions.Single(a=>a.Id==prior.Site.ActionId),prior));
        }
        var path=ExpectationPath(signals,target,decision,token);
        if (path.Length is 0 or >24) return null;
        foreach (var origin in DecisionVisits(path[0].Scene,path[0].Action,token).Take(4))
        {
            var forks=new List<(ExpectationStep Step,Reading Before)>();
            var state=origin;
            foreach (var step in path)
            {
                token.ThrowIfCancellationRequested();
                if (ApproachExpectation(state,step.Scene,origin.Revision,token) is not {} before ||
                    PlayExpectationStep(step,before) is not {} next) break;
                state=next;
                if (step.Signal!=null) forks.Add((step,before));
            }
            if (forks.Count!=signals.Count ||
                ApproachExpectation(state,target,origin.Revision,token) is not {} reached) continue;
            var full=EditionPlaytest.Restore(reached);
            if (!SignalsRestored(full,null) || classify(full) is not {} phase ||
                classify(reached)!=phase || Finish(full) is not {} after) continue;
            var outcome=after.Turns[^1].Passage;
            for (int i=forks.Count-1;i>=0;i--)
            {
                var (step,before)=forks[i];
                foreach (var branch in OmitExpectation(step,before,full,signals,token))
                {
                    var restored=EditionPlaytest.Restore(branch);
                    var control=classify(restored);
                    if (control==phase || !SignalsRestored(restored,step) ||
                        classify(branch)!=control || Finish(restored) is not {} alternative) continue;
                    var same=alternative.Turns[^1].Passage==outcome;
                    if (identical && !same) continue;
                    return (new(phase,control ?? "unseen",step.Scene.Chapter,
                        same ? outcome : row.OutcomeCue),after,full,restored);
                }
            }
        }
        return null;

        bool SignalsRestored(Reading state,ExpectationStep? omitted)
        {
            int seen=0,chapter=0;
            foreach (var turn in state.Turns.TakeLast(4096))
            {
                var matching=signals.FirstOrDefault(s=>s.Scene.Id==turn.FromSceneId && s.Action.Id==turn.ActionId);
                if (matching==null) continue;
                if (matching==omitted || matching.Scene.Chapter<=chapter ||
                    !turn.Passage.Contains(matching.Signal!.OutcomeCue,StringComparison.Ordinal)) return false;
                chapter=matching.Scene.Chapter;
                seen++;
            }
            return seen==signals.Count-(omitted==null ? 0 : 1);
        }

        Reading? Finish(Reading before)
        {
            token.ThrowIfCancellationRequested();
            var study=identical ? row.Subtext?.Perception : null;
            if (study!=null && !SceneContinuity.Passage(target,before).Contains(study.Source,StringComparison.Ordinal))
                return null;
            if (!ExpectationCue(target,before,row) ||
                !Offered(ReadingControls.AfterInterventions(target,StoryEngine.Available(book,before)),decision) ||
                ConfirmAction(book,target,before,decision,[],includeMenu:true) is not {} after) return null;
            var text=after.Turns[^1].Passage;
            return text.Contains(row.OutcomeCue,StringComparison.Ordinal) &&
                (study==null || text.Contains(study.Outcome,StringComparison.Ordinal)) ? after : null;
        }
    }

    // A proposed signal or the final decision may itself require an earlier,
    // unrelated choice. Include an unambiguous producer as a shared step.
    private ExpectationStep[] ExpectationPath(List<ExpectationStep> signals,Scene target,StoryAction decision,
        CancellationToken token)
    {
        var steps=signals.ToList();
        var needs=steps.Append(new(target,decision,null)).SelectMany(s=>s.Action.Requires.Select(f=>(Fact:f,s.Scene.Chapter)))
            .GroupBy(n=>n.Fact).ToDictionary(g=>g.Key,g=>g.Min(n=>n.Chapter));
        if (needs.Count==0) return [..steps];
        var sources=new Dictionary<string,ExpectationStep?>();
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene.Chapter>target.Chapter || !SameRoute(target,scene)) continue;
            foreach (var action in scene.Actions)
            foreach (var fact in action.Add)
            {
                if (!needs.TryGetValue(fact,out int until) || scene.Chapter>until ||
                    !Decision(action) || ReadingControls.AtIntervention(scene,action.Id)) continue;
                if (!sources.TryAdd(fact,new(scene,action,null))) sources[fact]=null;
            }
        }
        foreach (var source in sources.Values.OfType<ExpectationStep>())
            if (!(source.Scene==target && source.Action==decision) &&
                !steps.Any(step=>step.Scene==source.Scene && step.Action==source.Action)) steps.Add(source);
        return steps.OrderBy(s=>s.Scene.Chapter).ThenBy(s=>s.Action.To!=null && s.Action.To!=s.Scene.Id)
            .ThenBy(s=>s.Signal!=null).ToArray();
    }

    private Reading? ApproachExpectation(Reading state,Scene target,int startRevision,CancellationToken token)
    {
        var visited=new HashSet<string>(StringComparer.Ordinal);
        while (state.SceneId!=target.Id)
        {
            token.ThrowIfCancellationRequested();
            if (state.Revision-startRevision>=ApproachLimit(book) || !visited.Add(state.SceneId) ||
                book.FindScene(state.SceneId) is not { Ending:false } scene || !SameRoute(target,scene)) return null;
            // An optional detour earned by just one history would prevent the
            // control from taking the same intervening steps. Prefer open paths.
            var options=StoryEngine.Available(book,state);
            var next=Forward(book,scene,options.Where(a=>a.Requires.Count==0).ToArray(),null,target.Id) ??
                Forward(book,scene,options,null,target.Id);
            if (next==null || Play(book,state,next) is not {} advanced) return null;
            state=advanced;
        }
        return state;
    }

    private bool ExpectationCue(Scene scene,Reading state,ThemeAnnotation note) =>
        SceneContinuity.Passage(scene,state).Contains(note.Site.Quote,StringComparison.Ordinal) &&
        PassageSafety.Allows(book,scene,state,note.Site.Quote);

    private Reading? PlayExpectationStep(ExpectationStep step,Reading before)
    {
        var menu=ReadingControls.AfterInterventions(step.Scene,StoryEngine.Available(book,before));
        if (!Offered(menu,step.Action) || !VisibleLabel(book,step.Scene,before,step.Action,true) ||
            step.Signal!=null && !ExpectationCue(step.Scene,before,step.Signal) ||
            Play(book,before,step.Action) is not {} played ||
            step.Signal!=null && !played.Turns[^1].Passage.Contains(step.Signal.OutcomeCue,StringComparison.Ordinal))
            return null;
        return played;
    }

    private IEnumerable<Reading> OmitExpectation(ExpectationStep omitted,Reading before,Reading full,
        IReadOnlyList<ExpectationStep> signals,CancellationToken token)
    {
        var scene=omitted.Scene;
        var menu=ReadingControls.AfterInterventions(scene,StoryEngine.Available(book,before));
        foreach (var control in menu.Where(a=>a.Id!=omitted.Action.Id && (Decision(a) || ReadingControls.Continue(a)) &&
            scene.Actions.Any(c=>c.Id==a.Id) && Offered(menu,a) && VisibleLabel(book,scene,before,a,true))
            .OrderByDescending(ReadingControls.Continue).ThenByDescending(a=>a.To==omitted.Action.To).Take(3))
        {
            token.ThrowIfCancellationRequested();
            if (Play(book,before,control) is not {} state) continue;
            int index=before.Revision+1;
            var destination=full.Turns[index-1].SceneId;
            // A local signal followed by Continue is compared with Continue
            // alone. Conversely an alternative local action needs its own exit.
            if (state.SceneId!=destination && destination==scene.Id)
            {
                if (index>=full.Turns.Count || full.Turns[index].ActionId!=control.Id ||
                    full.Turns[index].SceneId!=state.SceneId) continue;
                index++;
            }
            else if (state.SceneId!=destination)
            {
                if (state.SceneId!=scene.Id ||
                    StoryEngine.Available(book,state).FirstOrDefault(a=>ReadingControls.Continue(a) && a.To==destination) is not {} exit ||
                    Play(book,state,exit) is not {} moved || moved.SceneId!=destination) continue;
                state=moved;
            }
            for (;index<full.Turns.Count;index++)
            {
                token.ThrowIfCancellationRequested();
                var recorded=full.Turns[index];
                if (recorded.FromSceneId!=state.SceneId || book.FindScene(state.SceneId) is not {} here ||
                    !SameRoute(scene,here) || here==scene && recorded.ActionId==omitted.Action.Id ||
                    StoryEngine.Available(book,state).FirstOrDefault(a=>a.Id==recorded.ActionId && a.Label==recorded.Label) is not {} action)
                    break;
                var signal=signals.FirstOrDefault(s=>s.Scene==here && s.Action.Id==action.Id);
                var next=signal==null ? Play(book,state,action) : PlayExpectationStep(signal,state);
                if (next==null || next.SceneId!=recorded.SceneId) break;
                state=next;
            }
            if (index==full.Turns.Count && state.SceneId==full.SceneId) yield return state;
        }
    }
}
