namespace Numa.Core;

// These counts stay in the private journal. They carry no unchosen identifiers,
// prose, undisclosed prerequisites or future facts into rendering or prompts.
public sealed record DecisionComparison(int Alternatives,int ChangedOptions,int ChangedWorld,
    int DifferentRoutes,int DifferentEndings,int Inconclusive);

public static class DecisionAnalysis
{
    internal static Reading Resolve(BookEdition book,Reading state,Scene scene,StoryAction chosen,
        IReadOnlyList<StoryAction> allowed,int? cut)
    {
        if(cut!=null || allowed.Count<2 || !ReaderIntentions.Available(scene,state) ||
            !Decision(chosen) || !Consequential(chosen) || state.Turns.Count>4096)
            return StoryEngine.ApplyResolved(book,state,chosen,cut);
        // Commit only one of these immutable candidates. Never reroll the
        // selected action, manufacture an unavailable route or run an author.
        var alternatives=allowed.Where(a=>a.Id!=chosen.Id && Decision(a) && !a.IsIncidental &&
            a.Speech.Count==0 && a.Account==null).OrderByDescending(Consequential).Take(3);
        var futures=new List<Reading>();
        int skipped=0;
        foreach(var alternative in alternatives)
        {
            try { futures.Add(StoryEngine.ApplyResolved(book,state,alternative)); }
            catch(InvalidOperationException) { skipped++; }
        }
        var result=StoryEngine.ApplyResolved(book,state,chosen,cut);
        if(futures.Count==0)return result;
        int routes=0,choices=0,world=0,endings=0,evaluated=0;
        foreach(var other in futures)
        {
            try
            {
                var horizon=(int)Math.Min(int.MaxValue,(long)Math.Max(other.Minute,result.Minute)+15);
                var a=Project(book,result,horizon);
                var b=Project(book,other,horizon);
                bool branch=a.SceneId!=b.SceneId;
                bool endA=book.ScenesById[a.SceneId].Ending;
                bool endB=book.ScenesById[b.SceneId].Ending;
                var actionsA=StoryEngine.Available(book,a).Where(Decision).Select(c=>c.Label).ToHashSet(StringComparer.Ordinal);
                var actionsB=StoryEngine.Available(book,b).Where(Decision).Select(c=>c.Label);
                if(!actionsA.SetEquals(actionsB))choices++;
                if(branch)routes++;
                if(endA!=endB || endA && (branch || a.Turns[^1].ActionId != b.Turns[^1].ActionId &&
                    (a.Turns[^1].ContinuationOf != null || b.Turns[^1].ContinuationOf != null)))endings++;
                if(!a.Facts.SequenceEqual(b.Facts) || !Balances(a).SequenceEqual(Balances(b)) ||
                    a.Turns.LastOrDefault()?.Participation != b.Turns.LastOrDefault()?.Participation ||
                    !Inventory(a).SequenceEqual(Inventory(b)) || !a.SocialHistory.SequenceEqual(b.SocialHistory) ||
                    !a.DevelopmentHistory.SequenceEqual(b.DevelopmentHistory) || !a.CharacterMemories.SequenceEqual(b.CharacterMemories) ||
                    !a.Progress.SequenceEqual(b.Progress) || !a.Events.Select(e=>(e.RuleId,e.Outcome,e.DueMinute))
                        .SequenceEqual(b.Events.Select(e=>(e.RuleId,e.Outcome,e.DueMinute))))world++;
                evaluated++;
            }
            catch(InvalidOperationException) { skipped++; }
        }
        // ApplyResolved created a fresh list for this branch.
        result.Turns[^1]=result.Turns[^1] with { Comparison=new(evaluated,choices,world,routes,endings,skipped) };
        return result;
    }

    // Older editions encode some reader controls as ordinary links with destinations or facts.
    private static bool Decision(StoryAction action)=>!action.IsReaderControl && !ReadingControls.Utility(action);

    // Two hypothetical arrivals may assign different technical IDs to the
    // same physical object. Compare story identity and custody instead.
    private static IEnumerable<object> Inventory(Reading r)=>r.PersonalItems.Select(i=>
        new {i.SourceId,i.Name,i.OriginSceneId,i.HolderId,i.Container,i.CarrierId,i.AttachedAt,i.Placement,i.LentBy,i.Consumed,i.OriginalOwnerId});
    private static bool Consequential(StoryAction action)=>!action.IsIncidental &&
        (action.Add.Count+action.Remove.Count+action.SituationChanges.Count+action.ArcChanges.Count>0 ||
         action.Participation!=null || action.Pursuit!=null || action.Handoff!=null || action.Exchange!=null || action.EmotionalEffect!=null ||
         action.Document!=null || action.Message!=null || action.Carrier!=null || action.Team!=null || action.Inspection!=null ||
         action.Account?.Basis=="cover" || action.Timing!=null || action.To!=null);
    private static Reading Project(BookEdition book,Reading state,int horizon)=>
        book.ScenesById[state.SceneId].Ending || !book.HasMessages && !state.Events.Any(e=>e.Outcome==EventOutcome.Pending && e.DueMinute<=horizon)
            ? state : StoryAudit.Wait(book,state,horizon);
    private static IEnumerable<(string Id,decimal? Amount)> Balances(Reading state)=>
        state.SituationHistory.AsEnumerable().Reverse().Where(s=>!s.Observation)
            .DistinctBy(s=>s.SituationId).OrderBy(s=>s.SituationId,StringComparer.Ordinal).Select(s=>(s.SituationId,s.Value));

    // Trace an actual disclosed change back to a recorded act. A hidden
    // cause or a different actor's intent never becomes an explanation.
    public static IReadOnlyList<string> ObservedCauses(BookEdition book,Reading state)
    {
        var scene=book.FindScene(state.SceneId)!.At(state);
        if(!ReaderIntentions.Available(scene,state))return [];
        var viewer=scene.ViewpointId;
        var known=FactVisibility.ForPrompt(book,scene,state).ToDictionary(f=>f.Id,f=>f.Label);
        var history=state.Turns;
        var results=new List<string>();
        var seen=new HashSet<string>();
        foreach(var turn in history.TakeLast(128).Reverse())
        {
            if(turn.Audit is not {} audit || audit.Actor!=viewer || book.FindScene(turn.FromSceneId) is not { Interventions.Count:0 } origin ||
                origin.ViewpointId!=viewer)continue;
            foreach(var change in audit.Changes)
            {
                if(!change.KnownTo.Contains(viewer) || change.CauseRevision<=0 || change.CauseRevision>turn.Revision ||
                    change.CauseRevision>history.Count)continue;
                var cause=history[change.CauseRevision-1];
                if(book.FindScene(cause.FromSceneId) is not { Interventions.Count:0 } causeScene ||
                    causeScene.ViewpointId!=viewer || cause.ActionId is "reader-detour" or "reader:instruction" or "correct-reading" ||
                    cause.Label.Length>160)continue;
                string? detail=null;
                if(change.Kind=="fact" && change.Effect=="established" && known.TryGetValue(change.Subject,out var label))
                    detail=label;
                if(change.Kind=="situation" && book.SituationsById.TryGetValue(change.Subject,out var def) &&
                    state.SituationHistory.FindLast(s=>s.SituationId==def.Id && s.KnownTo.Contains(viewer)) is {Observation:false} current &&
                    current.Revision==turn.Revision && current.Cause is SituationCause.Action or SituationCause.Event)
                {
                    var prior=state.SituationHistory.FindLast(s=>s.SituationId==def.Id && s.KnownTo.Contains(viewer) && s.Revision<turn.Revision);
                    if(prior?.Value==current.Value)continue;
                    string Value(decimal? value)=>value?.ToString(System.Globalization.CultureInfo.InvariantCulture)??"—";
                    detail=def.ShowValue && prior!=null ? $"{def.Label} · {Value(prior.Value)} → {Value(current.Value)}" : def.Label;
                }
                // Delayed effects need a witnessed causal link. Observing two
                // events in isolation is not proof of their connection.
                if(detail==null || cause.Revision!=turn.Revision &&
                    !state.Events.Any(e=>e.CauseRevision==cause.Revision && e.ResolvedRevision==turn.Revision &&
                        e.Witnesses.Contains(viewer) && e.Outcome==EventOutcome.Applied &&
                        book.EventsById.TryGetValue(e.RuleId,out var rule) && rule.Trigger?.ActionId==cause.ActionId))continue;
                if(!PassageSafety.Allows(book,scene,state,detail) || !PassageSafety.Allows(book,scene,state,cause.Label) ||
                    !seen.Add(change.Kind+"/"+change.Subject))continue;
                results.Add($"{cause.Label} → {detail}");
                if(results.Count>=4)return results;
            }
        }
        return results;
    }
}
