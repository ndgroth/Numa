namespace Numa.Core;

// A crowded menu can otherwise bury a consequence under older, equally
// eligible decisions. Rank only the options already allowed by the engine.
internal sealed class DecisionEvidence
{
    private readonly HashSet<string> facts = new(StringComparer.Ordinal);
    private readonly HashSet<string> situations = new(StringComparer.Ordinal);
    private readonly HashSet<string> arcs = new(StringComparer.Ordinal);

    internal static DecisionEvidence? Latest(BookEdition book, Scene scene, Reading state)
    {
        if (state.Turns.LastOrDefault() is not { } last || last.SceneId != scene.Id ||
            book.FindScene(last.FromSceneId) is not { } origin || origin.ViewpointId != scene.ViewpointId) return null;
        var evidence = new DecisionEvidence();
        // The journal audit is added after menu preparation. Use the same
        // edition action and observable state both before and after reload.
        var prior = origin.Actions.Find(a => a.Id == last.ActionId) ??
            book.RulesByAction.GetValueOrDefault(last.ActionId)?.Action;
        if (prior != null && !ActionTiming.WasInterrupted(last))
        {
            foreach (var id in prior.Add)
                if (FactVisibility.ForViewpoint(book.FactsById[id], scene)) evidence.facts.Add(id);
        }
        foreach (var change in state.SituationHistory.TakeLast(32))
            if (change.Revision == state.Revision && change.KnownTo.Contains(scene.ViewpointId))
                evidence.situations.Add(change.SituationId);
        foreach (var progress in state.Progress.TakeLast(32))
            if (progress.Revision == state.Revision && progress.Change.KnownTo.Contains(scene.ViewpointId))
                evidence.arcs.Add(progress.Change.ArcId);
        return evidence;
    }

    internal bool Supports(StoryAction action) =>
        action.Requires.Any(facts.Contains) || action.SituationRequires.Any(s => situations.Contains(s.SituationId)) ||
        action.ArcRequires.Any(a => arcs.Contains(a.ArcId));
}
