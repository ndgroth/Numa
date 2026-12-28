using Numa.Core;

namespace Numa.BookStudio;

// Verification retains no action text, private feeling or hidden condition.
internal sealed record PlannedDecisionProof(string Status,int Steps=0,bool FirstSuggested=false,
    bool SecondSuggested=false,bool FirstWitnessed=false,bool SecondWitnessed=false)
{
    internal bool Verified => Status == "verified";
}

internal sealed partial class AgencyPlaytest
{
    // A plan has three real paths from one visit. Testing two independent
    // pairs could accidentally use different openings or different histories.
    internal PlannedDecisionProof ProvePlan(string sceneId,string firstId,string secondId,string skipId,
        string laterSceneId,string firstLaterId,string secondLaterId,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if (sceneId == laterSceneId || book.FindScene(sceneId) is not { Ending:false } site ||
            book.FindScene(laterSceneId) is not { Ending:false } later ||
            !SameRoute(site,later) || later.Chapter < site.Chapter ||
            site.Actions.Find(a => a.Id == firstId) is not {} first ||
            site.Actions.Find(a => a.Id == secondId) is not {} second ||
            site.Actions.Find(a => a.Id == skipId) is not {} skip ||
            later.Actions.Find(a => a.Id == firstLaterId) is not {} left ||
            later.Actions.Find(a => a.Id == secondLaterId) is not {} right ||
            !Decision(first) || !Decision(second) || !Decision(left) || !Decision(right) ||
            !(ReadingControls.Continue(skip) || Decision(skip)) ||
            first.To == null || first.To == site.Id || first.To != second.To || first.To != skip.To ||
            left.To != null || right.To != null || firstId == secondId || firstId == skipId ||
            secondId == skipId || firstLaterId == secondLaterId ||
            !DistinctResults(first,second) || !DistinctResults(first,skip) || !DistinctResults(second,skip) ||
            !DistinctResults(left,right) ||
            Prerequisite(first,second,skip,left) is not {} firstKey ||
            Prerequisite(second,first,skip,right) is not {} secondKey ||
            ReadingControls.AtIntervention(later,left.Id) || ReadingControls.AtIntervention(later,right.Id))
            return new("rejected");

        var reached = false;
        foreach (var origin in Visits(site,token))
        {
            reached = true;
            var available = ReadingControls.AfterInterventions(site,StoryEngine.Available(book,origin));
            if (!Offered(available,first) || !Offered(available,second) || !Offered(available,skip)) continue;
            if (origin.Facts.Contains(firstKey) || origin.Facts.Contains(secondKey) ||
                Collision(available,left) || Collision(available,right) ||
                !PassageSafety.Allows(book,site,origin,first.Label) || !PassageSafety.Allows(book,site,origin,second.Label) ||
                OpenPath(origin,site,first) is not {} a || OpenPath(origin,site,second) is not {} b ||
                OpenPath(origin,site,skip) is not {} c) return new("rejected");
            return FollowPlan(site,later,[c,a,b],new(left,firstKey,first.EmotionalEffect != null),
                new(right,secondKey,second.EmotionalEffect != null),token);
        }
        return new(reached ? "unavailable" : "unreached");
    }

    private static bool Offered(IReadOnlyList<StoryAction> menu,StoryAction action) =>
        menu.Any(a => a.Id == action.Id && a.Label == action.Label) &&
        (ReadingControls.Continue(action) || StoryEngine.MatchAction(menu,action.Label) == action.Id);

    private static bool DistinctResults(StoryAction first,StoryAction second) =>
        StoryEngine.MatchText(first.Label) != StoryEngine.MatchText(second.Label) &&
        StoryEngine.MatchText(first.Passage) != StoryEngine.MatchText(second.Passage);

    // Check an explicit causal chain, not a correlation with scene timing.
    private static string? Prerequisite(StoryAction act,StoryAction alternative,StoryAction skip,StoryAction callback) =>
        act.Add.FirstOrDefault(id => callback.Requires.Contains(id) && callback.Remove.Contains(id) &&
            !alternative.Add.Contains(id) && !skip.Add.Contains(id));

    private static bool Collision(IReadOnlyList<StoryAction> menu,StoryAction action) =>
        Exposed(menu,action) || action.Aliases.Any(alias => menu.Any(a => StoryEngine.MatchAction([a],alias) != null));

    private Reading? OpenPath(Reading origin,Scene site,StoryAction action)
    {
        if (Play(book,origin,action) is not {} result || result.SceneId != action.To) return null;
        var restored = EditionPlaytest.Restore(result);
        var recorded = result.Turns[^1];
        var saved = restored.Turns[^1];
        if (restored.SceneId != result.SceneId || restored.Revision != result.Revision ||
            !restored.Facts.SequenceEqual(result.Facts) || saved.Passage != recorded.Passage ||
            saved.ActionId != action.Id || saved.Label != action.Label || saved.FromSceneId != site.Id ||
            saved.SceneId != result.SceneId || saved.Revision != restored.Revision || saved.Minute != result.Minute ||
            string.IsNullOrWhiteSpace(saved.Passage)) return null;
        if (action.EmotionalEffect is not {} effect) return restored;
        if (!CharacterReality.ActorPresent(site,origin,effect.CharacterId) ||
            CharacterReality.Masked(site,origin,effect.CharacterId)) return null;
        // A pre-existing feeling or another person's account cannot stand in
        // for the new contact on this action.
        var receipt = restored.CharacterMemories.LastOrDefault(m => m.Revision == saved.Revision &&
            m.SceneId == site.Id && m.CharacterId == effect.CharacterId && m.SubjectId == site.ViewpointId &&
            m.Kind == "emotional-encounter" && m.TriggerActionId == action.Id);
        return receipt is { ReportedBy:null,Confidential:false,FollowedUp:false } &&
            receipt.Emotion == effect.Emotion && receipt.Item == effect.Memory && KnowledgeHistory.Current(restored,receipt)
                ? restored : null;
    }

    private sealed record Return(StoryAction Action,string Prerequisite,bool Witnessed);

    private PlannedDecisionProof FollowPlan(Scene site,Scene later,Reading[] paths,Return first,Return second,
        CancellationToken token)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { site.Id };
        for (int step=1;step<=Horizon;step++)
        {
            token.ThrowIfCancellationRequested();
            var scene = book.FindScene(paths[0].SceneId)!;
            if (paths.Any(s => s.SceneId != scene.Id) || !SameRoute(site,scene) || scene.Chapter < site.Chapter ||
                !seen.Add(scene.Id)) return new("separated",step);
            if (scene.Ending) return new("unreached",step);
            for (int i=0;i<paths.Length;i++)
                if (paths[i].Facts.Contains(first.Prerequisite) != (i==1) ||
                    paths[i].Facts.Contains(second.Prerequisite) != (i==2)) return new("rejected",step);
            if (scene.Id == later.Id) return CheckReturn(later,paths,first,second,step,token);
            if (step == Horizon) break;
            var options = paths.Select(s => StoryEngine.Available(book,s)).ToArray();
            if (options.Any(menu => Collision(menu,first.Action) || Collision(menu,second.Action))) return new("rejected",step);
            if (!ContinueTogether(scene,paths,options,later.Id)) return new("separated",step);
        }
        return new("limited",Horizon);
    }

    private PlannedDecisionProof CheckReturn(Scene scene,Reading[] paths,Return left,Return right,
        int step,CancellationToken token)
    {
        var (first,second) = (left.Action,right.Action);
        var skip = EditionPlaytest.Restore(paths[0]);
        var a = EditionPlaytest.Restore(paths[1]);
        var b = EditionPlaytest.Restore(paths[2]);
        if (!PassageSafety.Allows(book,scene,a,first.Passage) || !PassageSafety.Allows(book,scene,b,second.Passage) ||
            ConfirmAction(book,scene,a,first,[b,skip]) is not {} tookFirst) return new("rejected",step);
        token.ThrowIfCancellationRequested();
        if (ConfirmAction(book,scene,b,second,[a,skip]) is not {} tookSecond ||
            tookFirst.SceneId != scene.Id || tookSecond.SceneId != scene.Id ||
            StoryEngine.MatchText(tookFirst.Turns[^1].Passage) == StoryEngine.MatchText(tookSecond.Turns[^1].Passage))
            return new("rejected",step);

        // Skipping either optional return or using it must still allow the
        // original way forward. Do not equate reconvergence with lost progress.
        Reading[] continuations = [skip,a,b,tookFirst,tookSecond];
        var menus = continuations.Select(s => StoryEngine.Available(book,s)).ToArray();
        if (tookFirst.Facts.Contains(left.Prerequisite) || tookSecond.Facts.Contains(right.Prerequisite) ||
            menus.Skip(3).Any(m => Collision(m,first) || Collision(m,second))) return new("repeatable",step);
        if (Collision(menus[0],first) || Collision(menus[0],second) || Collision(menus[1],second) ||
            Collision(menus[2],first)) return new("rejected",step);
        token.ThrowIfCancellationRequested();
        if (!ContinueTogether(scene,continuations,menus,null)) return new("separated",step);
        return new("verified",step,StoryEngine.Suggest(book,a).Any(c => c.Id == first.Id && c.Label == first.Label),
            StoryEngine.Suggest(book,b).Any(c => c.Id == second.Id && c.Label == second.Label),left.Witnessed,right.Witnessed);
    }

    private bool ContinueTogether(Scene scene,Reading[] paths,IReadOnlyList<StoryAction>[] menus,string? target)
    {
        // The unaltered branch picks the ordinary onward move. A shared
        // detour is not a substitute if a follow-up blocks that move.
        if (Forward(book,scene,menus[0],null,target) is not {} onward ||
            menus.Skip(1).Any(menu => !menu.Any(a => a.Id == onward.Id && a.Label == onward.Label && a.To == onward.To)))
            return false;
        for (int i=0;i<paths.Length;i++)
        {
            if (Play(book,paths[i],onward) is not {} next || next.SceneId != onward.To) return false;
            paths[i] = next;
        }
        return true;
    }
}
