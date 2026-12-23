namespace Numa.Core;

public static partial class ReadingConcepts
{
    // A reviewed transition stays inside a single reading. It can change its
    // own state and offered steps, never the edition's facts or item rights.
    internal static bool CanInfer(BookEdition book, Scene scene, Reading state, StoryAction use) =>
        book.FormatVersion >= SceneItemUse.InferenceFormat && !use.IsConcept &&
        ReaderIntentions.Freedom(state) == NarrativeFreedom.Free && ReaderIntentions.Available(scene, state) &&
        scene.ReplyReturn == null && state.Concepts.Count(c => c.Rule != null) < 64 &&
        use.SourceUse is { InferenceEvidence: { } citation, ConsumedOnUse: false } method &&
        use.ItemUpdate is { Consumed: false, LentBy: null } item && item.SourceId == method.ItemId &&
        scene.Capabilities?.Abilities.Contains(use.Label, StringComparer.OrdinalIgnoreCase) == true &&
        WorldRules.CanReach(scene, state, method.ItemId) && WorldRules.ItemCondition(state, method.ItemId) == null &&
        !WorldRules.UnderExposure(scene, state, method.ItemId) &&
        scene.World?.Laws?.Any(law => law.Operation?.Targets.Contains(method.ItemId) == true) != true &&
        !WorldLaws.NamesOperation(scene, use.Label) && !Denied(scene, state, use) &&
        Embodiment.Eligible(scene, state, use) &&
        SceneContinuity.Passage(scene, state).Contains(citation, StringComparison.Ordinal) &&
        PassageSafety.Allows(book, scene, state, citation) && PassageSafety.Allows(book, scene, state, use.Label);

    internal static StoryAction ProposeItem(BookEdition book, Reading state, StoryAction use, ConceptRule rule,
        string visible) => ValidateProposal(book, state, rule, visible, use);

    private static StoryAction VerifyItem(BookEdition book, Scene scene, Reading state, IReadOnlyList<StoryAction> existing,
        StoryAction selected, ConceptRule rule)
    {
        if (existing.FirstOrDefault(a => a.Id == selected.Id) is not { } use ||
            !CanInfer(book, scene, state, use) || use.SourceUse != selected.SourceUse || use.ItemUpdate != selected.ItemUpdate ||
            StoryEngine.MatchAction(existing, use.Label) != use.Id || use.ItemUpdate is not { } item ||
            rule.Memory != null || rule.Evidence == null || !PhysicalItems.NamesItem(rule.Evidence, item.Name) ||
            !SceneContinuity.Passage(scene, state).Contains(rule.Evidence, StringComparison.Ordinal) ||
            rule.States is not { Count: >= 2 and <= 8 } || rule.States.Any(s => s == null || s.Holder != null ||
                s.Blocked is not { Count: 0 }) ||
            rule.Steps is not [{ } first, ..] || first.Action != use.Label || first.Minutes != use.Minutes ||
            rule.Steps.Any(step => step?.Action == null || !PhysicalItems.NamesItem(step.Action, item.Name) ||
                step.Action.IndexOfAny([';', '?', '“', '”', '"', '«', '»']) >= 0 ||
                IncidentalActions.ParsePickup(step.Action) != null || ReaderIntentions.IsControl(ReaderIntentions.Normalize(step.Action))))
            throw new InvalidOperationException("The proposed consequence does not match this available item and method.");
        foreach (var step in rule.Steps)
            ReaderIntentions.ValidateUtterance(step.Action);
        return use;
    }

    private static StoryAction ItemTransition(StoryAction use, int origin, ConceptStep step, ConceptRule? rule = null) =>
        new()
        {
            Id = use.Id, Label = use.Label, Aliases = use.Aliases, ItemUpdate = use.ItemUpdate,
            SourceUse = use.SourceUse, Minutes = use.Minutes, Passage = step.Outcome,
            Concept = new(origin, step.To, rule)
        };

    internal static (StoryAction Action, Reading State) CommitItem(BookEdition book, Reading state,
        StoryAction proposed, string visible)
    {
        if (proposed.Concept is not { NewRule: { } rule } transition || transition.Origin != state.Revision + 1)
            throw new InvalidOperationException("The proposed interaction has expired.");
        var verified = ProposeItem(book, state, proposed, rule, visible);
        return (verified, StoryEngine.ApplyResolved(book, state, verified));
    }

    // Ordinary uses remain unchanged. After a discovery the original command
    // is available again only if the mechanism has returned to its initial state.
    internal static StoryAction? CurrentUse(BookEdition book, Scene scene, Reading state, StoryAction use)
    {
        if (use.SourceUse?.InferenceEvidence == null || state.Concepts.Count == 0) return use;
        foreach (var (start, latest) in Current(state, scene.ViewpointId))
        {
            if (start.SourceItemId != use.SourceUse.ItemId || start.SceneId != scene.Id ||
                start.ActorId != scene.ViewpointId || start.Rule!.Steps[0].Action != use.Label) continue;
            var first = start.Rule.Steps[0];
            return latest.Value == first.From && Ready(scene, state, first) &&
                StillApplies(book, scene, state, start, use) && PassageSafety.Allows(book, scene, state, first.Outcome)
                ? ItemTransition(use, start.Origin, first) : null;
        }
        return use;
    }

    private static bool CanFollowItem(BookEdition book, Scene scene, Reading state, ConceptChange start) =>
        scene.ItemUses != null && scene.Id == start.SceneId &&
        PhysicalItems.LocalUses(scene, state).Any(use => use.SourceUse?.ItemId == start.SourceItemId &&
            use.Label == start.Rule!.Steps[0].Action && StillApplies(book, scene, state, start, use));

    private static bool StillApplies(BookEdition book, Scene scene, Reading state, ConceptChange start, StoryAction use) =>
        ReaderIntentions.Freedom(state) == NarrativeFreedom.Free && start.ActorId == scene.ViewpointId &&
        StoryEnvironment.At(state, start.Revision) == state.Environment &&
        use.SourceUse?.InferenceEvidence is { } citation && WorldRules.ItemCondition(state, start.SourceItemId!) == null &&
        !WorldRules.UnderExposure(scene, state, start.SourceItemId!) &&
        SceneContinuity.Passage(scene, state) is { } passage && passage.Contains(citation, StringComparison.Ordinal) &&
        passage.Contains(start.Rule!.Evidence, StringComparison.Ordinal) &&
        PassageSafety.Allows(book, scene, state, start.Rule.Evidence);
}
