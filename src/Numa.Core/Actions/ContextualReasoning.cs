namespace Numa.Core;

// The book specifies the actions whose methods require speech or secure
// handling. Live communication, custody, reach and grip checks stay shared.
public sealed record ContextDemand(string ActionId, string Evidence)
{
    public bool NeedsSpeech { get; init; }
    public string? ListenerId { get; init; }
    public bool SecureFragile { get; init; }
    public IReadOnlyList<string> Alternatives { get; init; } = [];
}

public static class ContextualReasoning
{
    internal static void Validate(BookEdition book, Scene scene, IReadOnlyDictionary<string, StoryAction> actions)
    {
        if (book.FormatVersion < 16 || scene.Ending)
            throw new BookValidationException($"'{scene.Id}' needs a playable format 16 scene for contextual rules.");
        var world = scene.World!;
        bool Supported(string id, string evidence, IReadOnlyList<string> alternatives) =>
            !string.IsNullOrEmpty(id) && actions.TryGetValue(id, out var action) &&
            evidence is { Length: >= 3 and <= 500 } && !string.IsNullOrWhiteSpace(evidence) &&
            (scene.Passage.Contains(evidence, StringComparison.Ordinal) || action.Label.Contains(evidence, StringComparison.Ordinal)) &&
            alternatives is { Count: <= 4 } && alternatives.All(a => a != null && id != a && actions.ContainsKey(a)) &&
            alternatives.Distinct().Count() == alternatives.Count;
        var controlled = new HashSet<string>();
        foreach (var window in world.Opportunities ?? [])
        {
            if (!window.Valid() || !Supported(window.ActionId, window.Evidence, window.Alternatives) ||
                window.ControlledActions().Any(id => !controlled.Add(id) || !actions.TryGetValue(id, out var action) ||
                    id != window.ActionId && action.To != null && action.To != scene.Id))
                throw new BookValidationException($"'{scene.Id}' needs distinct opportunity actions, a local citation and bounded times.");
        }

        var demands = new HashSet<string>();
        foreach (var demand in world.Contexts ?? [])
        {
            if (!demands.Add(demand.ActionId) || !Supported(demand.ActionId, demand.Evidence, demand.Alternatives) ||
                demand.ListenerId is { } listener && (!demand.NeedsSpeech || listener == scene.ViewpointId ||
                    !scene.People.Any(p => p.Id == listener && p.CanConverse)) ||
                demand.SecureFragile && !book.PhysicalItems.Any(item => item.Fragile) ||
                !demand.NeedsSpeech && !demand.SecureFragile &&
                    world.Body?.Demands.Any(d => d.ActionId == demand.ActionId && d.FreeGrips > 0) != true &&
                    world.Laws?.Any(l => l.Governs.Contains(demand.ActionId) &&
                        (l.RequiresFunction != null || l.RequiresTool != null)) != true)
                throw new BookValidationException($"'{scene.Id}' needs an evidenced method, local prerequisites and valid alternatives.");
        }
    }

    private static bool FragileInHand(BookEdition book, Scene scene, Reading state) =>
        state.PersonalItems.Any(item => item.HolderId == scene.ViewpointId && !item.Consumed &&
            item.Container == null && item.Placement == null && PhysicalItems.Type(book, item.Name)?.Fragile == true);

    private enum Obstacle { None, Speech, Fragile, Grip, Tool }

    private static Obstacle MethodObstacle(BookEdition book, Scene scene, Reading state, ContextDemand demand)
    {
        if (demand.NeedsSpeech && (!CharacterDialogue.CanQuote(scene, scene.ViewpointId) ||
            demand.ListenerId is { } listener && (!CharacterReality.ActorPresent(scene, state, listener) ||
                !CharacterDialogue.CanConvey(scene, scene.ViewpointId, listener)))) return Obstacle.Speech;
        if (demand.SecureFragile && FragileInHand(book, scene, state)) return Obstacle.Fragile;
        return Obstacle.None;
    }

    // Grips and tool availability already gate the pool. Reuse those same
    // prerequisites to explain the remaining obstacle and plan a remedy.
    private static Obstacle Constraint(BookEdition book, Scene scene, Reading state, ContextDemand demand)
    {
        var method = MethodObstacle(book, scene, state, demand);
        if (method != Obstacle.None) return method;
        if (scene.World?.Body?.Demands.FirstOrDefault(d => d.ActionId == demand.ActionId) is { FreeGrips: > 0 } handling &&
            !Embodiment.HasFreeGrips(scene, state, handling.FreeGrips)) return Obstacle.Grip;
        if (scene.World?.Laws?.Any(law => law.Governs.Contains(demand.ActionId) &&
            (law.RequiresTool != null || law.RequiresFunction != null) && !law.HasTool(book, scene, state)) == true)
            return Obstacle.Tool;
        return Obstacle.None;
    }

    internal static bool Eligible(BookEdition book, Scene scene, Reading state, string actionId) =>
        scene.World?.Contexts?.FirstOrDefault(demand => demand.ActionId == actionId) is not { } context ||
        MethodObstacle(book, scene, state, context) == Obstacle.None;

    // Storage is a separate, optional commitment. Capacity, names, ownership,
    // carried state and availability are checked again when the reader acts.
    internal static StoryAction? Prepare(BookEdition book, Scene scene, Reading state)
    {
        if (scene.World?.Contexts == null) return null;
        foreach (var context in scene.World.Contexts)
        {
            var obstacle = Constraint(book, scene, state, context);
            if (obstacle is not (Obstacle.Fragile or Obstacle.Grip)) continue;
            var target = scene.Actions.First(a => a.Id == context.ActionId);
            if (!target.Requires.All(state.Facts.Contains) || target.Forbids.Any(state.Facts.Contains) ||
                !PassageSafety.Allows(book, scene, state, target.Label)) continue;
            var step = IncidentalActions.StowHeld(book, scene, state, obstacle == Obstacle.Fragile, context.ActionId);
            if (step != null) return step;
        }
        return null;
    }

    public static InvalidOperationException? Blocked(BookEdition book, Scene scene, Reading state, string request,
        IReadOnlyList<StoryAction> allowed)
    {
        if (scene.World is not { } world || world.Opportunities == null && world.Contexts == null ||
            !ReaderIntentions.Available(scene, state) || state.SceneId != scene.Id ||
            StoryEngine.MatchAction(scene.Actions, request) is not { } id || allowed.Any(a => a.Id == id)) return null;
        var target = scene.Actions.First(a => a.Id == id);
        if (!target.Requires.All(state.Facts.Contains) || target.Forbids.Any(state.Facts.Contains) ||
            !PassageSafety.Allows(book, scene, state, target.Label)) return null;
        var french = ReaderIntentions.InFrench(request) || StoryEnvironment.French(book);
        var alternatives = new List<string>();
        string? reason = null;
        var window = world.Opportunities?.FirstOrDefault(o => o.Controls(id));
        if (window != null && !OpportunityWindows.Eligible(scene, state, id) &&
            OpportunityWindows.Status(scene, state, window.ActionId) is { } status)
        {
            reason = status switch
            {
                OpportunityStatus.Expired => french ? "Le délai est passé." : "The deadline has passed.",
                OpportunityStatus.Withdrawn when window.UntilWait =>
                    french ? "La disponibilité doit être confirmée." : "Availability needs checking after the wait.",
                OpportunityStatus.Withdrawn => french ? "L’offre a été retirée." : "The offer has been withdrawn.",
                OpportunityStatus.Reserved => french ? "Une réservation est déjà en cours." : "A reservation is already active.",
                _ when id == window.ReserveAction && !french => "There isn't enough time to finish the reservation before the offer expires.",
                _ => french ? "Cette modification est indisponible." : "That change is unavailable at this stage."
            };
            if (id == window.ReserveAction) alternatives.Add(window.ActionId);
            if (window.ReopenAction != null) alternatives.Add(window.ReopenAction);
            alternatives.AddRange(window.Alternatives);
        }
        else if (world.Contexts?.FirstOrDefault(context => context.ActionId == id) is { } context)
        {
            var obstacle = Constraint(book, scene, state, context);
            reason = obstacle switch
            {
                Obstacle.Speech => french ? "Il faut pouvoir parler ici." : "This requires speaking and being understood here.",
                Obstacle.Fragile => french ? "Il faut protéger l’objet fragile avant ce trajet." :
                    "The fragile item needs to be secured for this route.",
                Obstacle.Grip => french ? "Il faut libérer une prise." : "Free a grip before trying this.",
                Obstacle.Tool => french ? "Il manque un outil utilisable." : "A suitable tool must be within reach and usable.",
                _ => null
            };
            if (obstacle is Obstacle.Grip or Obstacle.Fragile)
                alternatives.AddRange(allowed.Where(a => a.FollowUp == FollowUpKind.Store && a.ItemUpdate != null &&
                    (obstacle == Obstacle.Grip || PhysicalItems.Type(book, a.ItemUpdate.Name)?.Fragile == true)).Select(a => a.Id));
            alternatives.AddRange(context.Alternatives);
        }
        if (reason == null) return null;
        var options = alternatives.Distinct().Select(key => allowed.FirstOrDefault(a => a.Id == key))
            .OfType<StoryAction>().Where(a => StoryEngine.MatchAction(allowed, a.Label) == a.Id &&
                PassageSafety.Allows(book, scene, state, a.Label))
            .Take(StoryEngine.MaximumSuggestions).Select(a => a.Label).ToArray();
        return options.Length == 0 ? new InvalidOperationException(reason) : new ClarificationNeeded(options, reason);
    }
}
