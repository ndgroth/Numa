namespace Numa.Core;

public static partial class ReadingWorld
{
    // Nothing about an unvisited scene, including how many steps lead there,
    // belongs in a suggestion. The first step must already have been offered.
    internal sealed record Alternative(string Purpose, string ActionId, string Label);
    internal sealed record Disruption(string ActionId, string Purpose);

    // A private purpose matches alternatives without disclosing it. The
    // reader can name only what is in this passage or a previously offered
    // choice. A switch of role, a clipped history or a different edition
    // must not supply a missing opportunity.
    private static string? KnownPurpose(BookEdition book,Reading state,Scene scene,StoryAction blocked,string passage)
    {
        if (book.AuthorPolicy?.RoutePurposes.GetValueOrDefault(blocked.Id) is not { } purpose) return null;
        if (passage.Contains(purpose,StringComparison.Ordinal) && PassageSafety.Allows(book,scene,state,purpose))
            return purpose;
        return state.Turns.TakeLast(128).Any(t=>t.FromSceneId==scene.Id && t.Revision<=state.Revision &&
            t.Minute<=state.Minute && t.Offered?.Contains(blocked.Id)==true) &&
            blocked.Label.Length<=120 && PassageSafety.Allows(book,scene,state,blocked.Label) ? blocked.Label : null;
    }

    // A menu can prioritise an already available first step without
    // predicting future actions or changing the set of valid choices.
    internal static HashSet<string>? PurposeAlternatives(BookEdition book,Scene scene,Reading state,
        IReadOnlyList<StoryAction> eligible)
    {
        if (book.AuthorPolicy is not { Reconvergence:true,RoutePurposes.Count:>1 } policy ||
            state.Branch!=null || Position(state)>=0 || state.Environment!=null ||
            ReaderIntentions.Freedom(state)!=NarrativeFreedom.Free || scene.Interventions.Count!=0 ||
            scene.ReplyReturn!=null || scene.Ending || scene.ViewpointId=="source-narrator" ||
            AuthorialIntegrity.Protected(book,scene) || PovChoices.IsPicker(book,scene)) return null;
        bool Fits(StoryAction action) => action.To is { } id && id!=scene.Id &&
            !action.IsIncidental && !action.IsAlternateEnding && action.HistoryReturn==null &&
            action.Participation==null && action.ParticipationRequires==null &&
            book.FindScene(id) is { Ending:false,Interventions.Count:0,ReplyReturn:null } target &&
            target.ViewpointId==scene.ViewpointId && target.HistoryScope==scene.HistoryScope &&
            target.Chapter>=scene.Chapter && !AuthorialIntegrity.Protected(book,target) &&
            book.ProfileIdentities.At(scene.ViewpointId,null,target.Chapter)==
                book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter);
        var routes=scene.Actions.Where(a=>policy.RoutePurposes.ContainsKey(a.Id) && Fits(a)).Take(65).ToArray();
        if (routes.Length is <2 or >64) return null;
        var passage=SceneContinuity.Passage(scene,state);
        var lost=routes.Where(a=>Gated(scene,a) && !eligible.Any(ready=>ready.Id==a.Id) &&
            KnownPurpose(book,state,scene,a,passage)!=null).Select(a=>policy.RoutePurposes[a.Id])
            .Distinct(StringComparer.Ordinal).Take(2).ToArray();
        if (lost is not [var goal]) return null;
        return routes.Where(a=>policy.RoutePurposes[a.Id]==goal && eligible.Contains(a) &&
            !a.EffectiveRemovals.Any(policy.ProtectedFacts.Contains) &&
            PassageSafety.Allows(book,scene,state,a.Label)).Select(a=>a.Id).ToHashSet(StringComparer.Ordinal);
    }

    // An authored method must cite the current passage. An older edition
    // can instead establish a purpose by actually offering the action before
    // the reader lost its prerequisite. Private purposes are never consulted.
    internal static Disruption? InterruptedGoal(BookEdition book, Reading state, string? actionId = null)
    {
        if (book.AuthorPolicy?.Reconvergence==false || state.Branch != null || Position(state) >= 0 || state.Environment != null ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free || state.Turns.Count is 0 or > 4096 ||
            book.FindScene(state.SceneId) is not { Ending:false, Interventions.Count:0, ReplyReturn:null } scene ||
            scene.ViewpointId == "source-narrator" || PovChoices.IsPicker(book,scene) ||
            AuthorialIntegrity.Protected(book,scene)) return null;
        var exits = scene.Actions.Where(a => a.To != null && a.To != scene.Id && Gated(scene,a) &&
            !ReadingControls.Utility(a) && (actionId == null || a.Id == actionId)).Take(64).ToArray();
        if (exits.Length == 0) return null;
        var available = actionId == null ? StoryEngine.Available(book,state) : [];
        var passage = SceneContinuity.Passage(scene,state);
        Disruption? found = null;
        foreach (var exit in exits)
        {
            if (available.Any(a => a.Id == exit.Id) ||
                book.FindScene(exit.To!) is not { Ending:false } destination ||
                destination.ViewpointId != scene.ViewpointId || destination.HistoryScope != scene.HistoryScope) continue;
            var purpose = KnownPurpose(book,state,scene,exit,passage) ??
                (exit.Method is { } method && passage.Contains(method.Evidence,StringComparison.Ordinal) &&
                PassageSafety.Allows(book,scene,state,method.Evidence) ? method.Outcome :
                state.Turns.TakeLast(128).Any(t => t.FromSceneId == scene.Id && t.Offered?.Contains(exit.Id) == true)
                    ? exit.Label : null);
            if (purpose is not { Length: > 0 and <= 120 } || !PassageSafety.Allows(book,scene,state,purpose)) continue;
            if (found != null && found.Purpose != purpose) return null;
            found ??= new(exit.Id,purpose);
        }
        return found;
    }

    internal static Alternative? Reconnection(BookEdition book, Reading state,
        IReadOnlyDictionary<string,string> offered, Func<string,bool> windowed, Disruption? pursuing = null)
    {
        if (book.AuthorPolicy?.Reconvergence==false || state.BookId != book.Id || state.Edition != book.Edition || state.Branch != null || Position(state) >= 0 ||
            state.Turns.Count > 4096 || offered.Count == 0 || ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful ||
            book.FindScene(state.SceneId) is not { Ending:false, Interventions.Count:0, ReplyReturn:null } origin ||
            origin.ViewpointId == "source-narrator" || PovChoices.IsPicker(book, origin) ||
            windowed(origin.Id) || AuthorialIntegrity.Protected(book,origin)) return null;

        var exits = origin.Actions.Where(a => a.To != null && a.To != origin.Id && !ReadingControls.Utility(a) &&
            (a.Method != null || a.Add.Count > 0 || a.Id == pursuing?.ActionId ||
                book.AuthorPolicy?.RoutePurposes.ContainsKey(a.Id)==true)).Take(64).ToArray();
        if (exits.Length < 2 && pursuing == null) return null;
        var pool = StoryEngine.Available(book,state);
        var passage = SceneContinuity.Passage(origin,state);
        var seen = StoryEngine.Visited(state);
        bool Safe(string value) => PassageSafety.Allows(book,origin,state,value);
        var attempts = 0;
        foreach (var blocked in exits)
        {
            if (pursuing != null && blocked.Id != pursuing.ActionId || seen.Contains(blocked.To!) ||
                book.FindScene(blocked.To!) is not { Ending:false } meeting || !Fits(meeting) ||
                !Gated(origin,blocked)) continue;
            var required = blocked.Add.Where(id => meeting.Actions.Any(a => a.Requires.Contains(id))).ToArray();
            if (pool.FirstOrDefault(a => a.Id == blocked.Id) is { } restored)
            {
                // Only an actual engine change can reopen the original gate.
                if (pursuing != null && Move(origin,restored) && Safe(restored.Label) &&
                    StoryEngine.MatchAction(pool,restored.Label) == restored.Id &&
                    StoryEngine.Suggest(book,state).Any(a => a.Id == restored.Id && a.Label == restored.Label) &&
                    LeadsBack(state,restored,meeting,required,3))
                    return new(pursuing.Purpose,restored.Id,restored.Label);
                continue;
            }
            // A cited method declares a purpose in the current encounter. In
            // older books an earlier offer and a shared, public downstream
            // prerequisite can establish the same link without a method.
            var code=book.AuthorPolicy?.RoutePurposes.GetValueOrDefault(blocked.Id);
            var visible=KnownPurpose(book,state,origin,blocked,passage);
            var purpose = blocked.Method is { } method && passage.Contains(method.Evidence,StringComparison.Ordinal) &&
                Safe(method.Evidence) && Safe(method.Outcome) ? method.Outcome : null;
            if (visible == null && purpose == null && !state.Turns.TakeLast(128).Any(t => t.FromSceneId == origin.Id &&
                t.Offered?.Contains(blocked.Id) == true)) continue;
            foreach (var step in pool)
            {
                if (!offered.TryGetValue(step.Id, out var label) || step.Label != label || !Move(origin,step) ||
                    !Safe(label) || StoryEngine.MatchAction(pool,label) != step.Id) continue;
                var goal = code!=null ? book.AuthorPolicy!.RoutePurposes.GetValueOrDefault(step.Id)==code
                        ? visible ?? purpose : null :
                    purpose != null && step.Method?.Outcome == purpose ? purpose :
                    required.Where(step.Add.Contains).Select(id => book.FactsById.GetValueOrDefault(id))
                        .FirstOrDefault(f => f != null && FactVisibility.ForViewpoint(f,origin) &&
                            passage.Contains(f.Label,StringComparison.Ordinal) && Safe(f.Label))?.Label;
                if (goal == null) continue;
                if (LeadsBack(state,step,meeting,required,3))
                    return new(goal,step.Id,step.Label);
                if (attempts >= 16) return null;
            }
        }
        return null;

        bool Fits(Scene scene) => scene.ViewpointId == origin.ViewpointId && scene.HistoryScope == origin.HistoryScope &&
            scene.Interventions.Count == 0 && scene.ReplyReturn == null && !scene.Ending &&
            (book.AuthorPolicy==null || !AuthorialIntegrity.Protected(book,scene) &&
                book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter)==
                book.ProfileIdentities.At(origin.ViewpointId,null,origin.Chapter)) &&
            !windowed(scene.Id) && !PovChoices.IsPicker(book,scene);

        bool Move(Scene from, StoryAction move) =>
            move.To is { } to && to != from.Id && !move.IsIncidental && !move.IsAlternateEnding &&
            !ReadingControls.Utility(move) && move.Participation == null && move.ParticipationRequires == null &&
            move.ContinuationOf == null && move.HistoryReturn == null && from.Actions.Contains(move) &&
            book.FindScene(to) is { } destination && Fits(destination) && destination.Chapter >= from.Chapter;

        // This is a private bounded feasibility check. Never copy a projected
        // fact, possession, event, or turn into the actual reading.
        bool LeadsBack(Reading before, StoryAction move, Scene meeting, string[] required, int remaining)
        {
            if (attempts++ >= 16 || move.To == origin.Id) return false;
            try
            {
                var after = StoryEngine.ApplyResolved(book,before,move);
                if (book.AuthorPolicy?.ProtectedFacts.Any(id=>before.Facts.Contains(id)!=after.Facts.Contains(id))==true)
                    return false;
                if (after.SceneId != move.To || after.Branch != null || Position(after) >= 0 ||
                    after.Turns[^1].ActionId != move.Id || ActionTiming.WasInterrupted(after.Turns[^1])) return false;
                if (after.SceneId == meeting.Id)
                {
                    if (!required.All(after.Facts.Contains)) return false;
                    var onward = StoryEngine.Available(book,after);
                    return meeting.Actions.Any(a => a.To != null && a.To != meeting.Id &&
                        (required.Length == 0 || a.Requires.Any(required.Contains)) &&
                        onward.Any(current => current.Id == a.Id));
                }
                if (remaining <= 1 || attempts >= 16 || book.FindScene(after.SceneId) is not { } site) return false;
                return StoryEngine.Suggest(book,after).Any(next => Move(site,next) &&
                    LeadsBack(after,next,meeting,required,remaining-1));
            }
            catch (InvalidOperationException) { return false; }
        }
    }

    // Identify declared dependencies only. Available remains the authority
    // for the value of a balance, access, knowledge or another actor's trust.
    private static bool Gated(Scene scene, StoryAction action) =>
        action.Requires.Count > 0 || action.Forbids.Count > 0 || action.SituationRequires.Count > 0 ||
        action.ArcRequires.Count > 0 || action.KnowledgeRequires != null || action.BeliefRequires != null ||
        action.Held != null || action.Object != null || action.PerspectiveRequires != null ||
        action.MessageRequires != null || action.DisclosureRequires != null || action.TeamRequires != null ||
        scene.World?.Requirements.Any(r => r.ActionId == action.Id) == true ||
        scene.World?.Social?.Requirements.Any(r => r.ActionId == action.Id) == true ||
        scene.World?.Routes.Any(r => r.ActionId == action.Id && (r.RequiresFact != null || r.BlockedBy.Count != 0)) == true;
}
