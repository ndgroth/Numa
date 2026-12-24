namespace Numa.Core;

public static partial class ReadingConcepts
{
    // A reviewed transition stays inside a single reading. It can change its
    // own state and offered steps, never the edition's facts or item rights.
    internal static bool CanInfer(BookEdition book, Scene scene, Reading state, StoryAction use) =>
        !use.IsConcept &&
        ReaderIntentions.Freedom(state) == NarrativeFreedom.Free && ReaderIntentions.Available(scene, state) &&
        scene.ReplyReturn == null && state.Concepts.Count(c => c.Rule != null) < 64 &&
        use.SourceUse is { InferenceEvidence: { } citation, ConsumedOnUse: false, Observation: null } method &&
        (method.Discovered
            ? ActionDiscovery.Methods(book, scene, state).Any(a => a.Id == use.Id && a.SourceUse == method && a.ItemUpdate == use.ItemUpdate)
            : book.FormatVersion >= SceneItemUse.InferenceFormat && WorldRules.CanReach(scene, state, method.ItemId) &&
              use.ItemUpdate is { Consumed: false, LentBy: null } item && item.SourceId == method.ItemId &&
              scene.Capabilities?.Abilities.Contains(use.Label, StringComparer.OrdinalIgnoreCase) == true) &&
        WorldRules.ItemCondition(state, method.ItemId) == null &&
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
            StoryEngine.MatchAction(existing, use.Label) != use.Id || use.UseTarget is not { } item ||
            rule.Memory != null || rule.Evidence == null || !PhysicalItems.NamesItem(rule.Evidence, item) ||
            !SceneContinuity.Passage(scene, state).Contains(rule.Evidence, StringComparison.Ordinal) ||
            rule.States is not { Count: >= 2 and <= 4 } || rule.States.Any(s => s == null || s.Holder != null ||
                s.Blocked is not { Count: 0 }) ||
            rule.Steps is not [{ } first, ..] || rule.Steps.Count > 4 || first.Action != use.Label || first.Minutes != use.Minutes ||
            rule.Steps.Any(step => step?.Action == null || !PhysicalItems.NamesItem(step.Action, item) ||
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

    private static bool CanFollowItem(BookEdition book, Scene scene, Reading state, ConceptChange start)
    {
        if (scene.Id != start.SceneId) return false;
        if (start.Discovered)
            return SameContext(book, scene, state, start) &&
                SupportsDiscovery(book, scene, state, start.Rule!, start.SourceItemId);
        return PhysicalItems.LocalUses(scene, state).Concat(ActionDiscovery.Methods(book, scene, state))
            .Any(use => use.SourceUse?.ItemId == start.SourceItemId &&
                use.Label == start.Rule!.Steps[0].Action && StillApplies(book, scene, state, start, use));
    }

    internal static bool SupportsDiscovery(BookEdition book, Scene scene, Reading state, ConceptRule rule, string? itemId)
    {
        if (rule.Memory != null || rule.States is not { Count: >= 2 and <= 4 } ||
            rule.States.Any(s => s == null || s.Holder != null || s.Blocked is not { Count: 0 }) ||
            rule.Steps is not { Count: >= 1 and <= 4 } || !Text(rule.Evidence, 240) ||
            ActionDiscovery.ReviewTargets(book, scene, state).FirstOrDefault(i => i.ItemId == itemId) is not { } target ||
            !PhysicalItems.NamesItem(rule.Evidence, target.Name)) return false;
        var passage = SceneContinuity.Passage(scene, state);
        var start = passage.IndexOf(rule.Evidence, StringComparison.Ordinal);
        return start >= 0 && start == passage.LastIndexOf(rule.Evidence, StringComparison.Ordinal) &&
            !SpeechAttribution.QuotationRanges(passage).Any(q => q.Start.Value < start + rule.Evidence.Length && q.End.Value > start) &&
            PassageSafety.Allows(book, scene, state, rule.Evidence) &&
            rule.Steps.All(s => s != null && Text(s.Action, 120) && s.Minutes is >= 0 and <= 60 &&
                (itemId == null ? s.RequiresTool == null : PhysicalItems.NamesItem(s.Action, target.Name)) &&
                IncidentalActions.ParsePickup(s.Action) == null);
    }

    // Keep only the public conditions that can affect this character. Future
    // steps may resume when those conditions return, even after a save or fork.
    private static string[] Circumstances(BookEdition book, Scene scene, Reading state) =>
        [state.Environment?.Kind ?? "", state.Environment?.Summary ?? "",
            .. Situations.Visible(book, scene, state, limit: 8).Order(StringComparer.Ordinal),
            .. CharacterGrowth.Visible(book, scene, state).Order(StringComparer.Ordinal)];

    private static bool SameContext(BookEdition book, Scene scene, Reading state, ConceptChange start) =>
        ReaderIntentions.Freedom(state) == NarrativeFreedom.Free && start.ActorId == scene.ViewpointId &&
        start.ItemCircumstances != null && start.ItemCircumstances.SequenceEqual(Circumstances(book, scene, state));

    private static bool StillApplies(BookEdition book, Scene scene, Reading state, ConceptChange start, StoryAction use) =>
        SameContext(book, scene, state, start) &&
        use.SourceUse?.InferenceEvidence is { } citation && WorldRules.ItemCondition(state, start.SourceItemId!) == null &&
        !WorldRules.UnderExposure(scene, state, start.SourceItemId!) &&
        SceneContinuity.Passage(scene, state) is { } passage && passage.Contains(citation, StringComparison.Ordinal) &&
        passage.Contains(start.Rule!.Evidence, StringComparison.Ordinal) &&
        PassageSafety.Allows(book, scene, state, start.Rule.Evidence);
}
