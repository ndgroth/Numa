namespace Numa.Core;

// Older compilers emitted reader controls as ordinary links. Keep their IDs
// for saved histories, but reserve suggestion slots for decisions.
public static class ReadingControls
{
    public static bool Continue(StoryAction action) => action.To != null &&
        (action.Passage == "The moment passes." && action.Label.StartsWith("Continue as ", StringComparison.Ordinal) ||
         action.Label == "Continue reading" && action.Id.StartsWith("role.", StringComparison.Ordinal));

    public static bool Rejoin(StoryAction action) => action.To != null &&
        action.Id.StartsWith("rejoin-role.", StringComparison.Ordinal);

    public static bool PassageLink(StoryAction action) => Continue(action) || Rejoin(action);

    public static bool Memory(StoryAction action) =>
        !action.IsEncounterDecision &&
        action.Id.StartsWith("role.", StringComparison.Ordinal) &&
        (action.Label is "Commit this moment to memory" or "Remember the words" or "Recall the earlier encounter" ||
         action.Passage.StartsWith("The detail is recorded: ", StringComparison.Ordinal) ||
         action.Id.EndsWith(".recall", StringComparison.Ordinal) &&
         action.Label.StartsWith("Recall the ", StringComparison.Ordinal) &&
         action.Id.StartsWith("role.source-narrator.", StringComparison.Ordinal));

    public static bool Navigation(StoryAction action) => PassageLink(action) ||
        action.Id.StartsWith("at-role.", StringComparison.Ordinal) ||
        action.Id.StartsWith("switch-role-", StringComparison.Ordinal) ||
        action.Id.StartsWith("enter-role.", StringComparison.Ordinal);

    public static bool Utility(StoryAction action) => Navigation(action) || Memory(action);

    // A paragraph choice belongs to its authored pause, even if its other
    // prerequisites still hold after the reader has moved past that pause.
    public static bool AtIntervention(Scene scene, string actionId) =>
        scene.Interventions.Any(marker => marker.ActionId == actionId);

    public static IReadOnlyList<StoryAction> AfterInterventions(Scene scene, IReadOnlyList<StoryAction> available) =>
        scene.Interventions.Count == 0 ? available :
            available.Where(action => !AtIntervention(scene, action.Id)).ToArray();

    public static string ContinueLabel(StoryAction link, IReadOnlyList<StoryAction> available, string usual) =>
        Continue(link) && available.Any(a => a.IsEncounterDecision && a.To == link.To)
            ? "Continue without keeping this memory" : usual;
}
