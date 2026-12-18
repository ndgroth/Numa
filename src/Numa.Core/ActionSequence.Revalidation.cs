using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial record ActionSequence
{
    // A reference limits a later confirmation. It never grants permission to
    // act, even when the same label appears in the new scene.
    internal sealed record StepReference(string Text, string? ActionId, string? Label, string? ContactId);

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string? ActorId { get; init; }

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal IReadOnlyList<StepReference>? References { get; init; }

    private static ActionSequence Prepare(BookEdition book, Reading state, IReadOnlyList<StoryAction> available,
        IReadOnlyList<string> steps)
    {
        var scene = book.FindScene(state.SceneId)!.At(state);
        var route = scene;
        var references = new List<StepReference>();
        for (int i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var reference = Describe(scene, state, available, step);
            if (reference.ActionId != null || reference.ContactId != null) references.Add(reference);

            // A later step can name an action unlocked by an earlier one.
            // Follow only explicit destinations, without simulating a turn
            // or exposing any future choices in a question or saved plan.
            var action = available.FirstOrDefault(a => a.Id == reference.ActionId);
            if (route.Id != scene.Id || action == null)
            {
                var declared = route.Actions.Concat(book.Rules.Where(r => r.AppliesTo(route)).Select(r => r.Action)).ToArray();
                var id = StoryEngine.MatchAction(declared, step);
                action = declared.FirstOrDefault(a => a.Id == id) ?? Paraphrase(declared, step) ?? action;
            }
            if (i > 0 && action == null && !RecognizedStep(route, step))
                throw new InvalidOperationException(ReaderIntentions.InFrench(step)
                    ? "Je ne reconnais pas une des étapes suivantes. Reformulez-la avant de commencer."
                    : "I don't recognize one of the later steps. Rephrase it before starting.");
            if (action?.To is { } next && book.FindScene(next) is { } destination) route = destination;
        }
        return new(0, steps) { ActorId = scene.ViewpointId, References = references.Count == 0 ? null : references };
    }

    private static bool RecognizedStep(Scene scene, string step)
    {
        ReaderIntentions.ValidateUtterance(step);
        return ReaderIntentions.IsControl(step) || CharacterDialogue.IsDirectUtterance(step) ||
            CharacterDialogue.QuotedRequest(scene, step) != null ||
            ReaderIntentions.RequestedWork(step) != null || PhysicalItems.WaitMinutes(step, out _) != null ||
            IncidentalActions.ParsePickup(step) != null ||
            CommandPhrasing.Parse(step, true) is { } phrase && CommandPhrasing.IsVerb(phrase.Verb);
    }

    private static StepReference Describe(Scene scene, Reading state, IReadOnlyList<StoryAction> available, string step)
    {
        var request = ReaderIntentions.Capture(scene, state, available, step);
        var id = StoryEngine.MatchAction(available, step);
        if (id == null)
        {
            ReaderIntentions.CheckConstraints(request);
            // A second "then" can split an embedded conditional into a guard
            // and an unconditional command. Keep those clauses inseparable.
            if (request.Condition != null || StoryEngine.MatchText(step).Split(' ', 2)[0] is "if" or "when" or "si" or "quand")
                throw new InvalidOperationException(ReaderIntentions.InFrench(step) || step.StartsWith("si ", StringComparison.OrdinalIgnoreCase)
                    ? "Précisez la condition et son action dans une seule demande."
                    : "Give the condition and its action together as a separate request.");
            id = Paraphrase(available, step)?.Id;
        }
        var label = id == null ? null : available.First(action => action.Id == id).Label;
        return new(step, id, label, request.TargetId);
    }

    private static bool Disrupted(Reading state, Scene scene)
    {
        for (var i = state.ClockHistory.Count - 1; i >= 0; i--)
        {
            var entry = state.ClockHistory[i];
            if (entry.Revision != state.Revision) break;
            if (entry.Interrupted) return true;
        }
        for (var i = state.CharacterMemories.Count - 1; i >= 0; i--)
        {
            var memory = state.CharacterMemories[i];
            if (memory.Revision != state.Revision) break;
            if (memory.Kind == "event-observation" && memory.CharacterId == scene.ViewpointId) return true;
        }
        return CharacterReality.Interrupted(state);
    }

    private ActionSequence Recheck(BookEdition book, Reading state, IReadOnlyList<StoryAction>? available = null)
    {
        if (Next is not { } step) return this;
        var scene = book.FindScene(state.SceneId)!.At(state);
        if (ActorId != null && scene.ViewpointId != ActorId)
            return new(Completed, [], "The viewpoint changed.");
        if (Work == null && state.Turns.Count > 0 && (ActionTiming.WasInterrupted(state.Turns[^1]) || Disrupted(state, scene)))
            return this with { Stopped = "Something changed during the action. Decide what to do next." };
        available ??= StoryEngine.Available(book, state);
        StepReference actual;
        try { actual = Describe(scene, state, available, step); }
        catch (InvalidOperationException failure) { return this with { Stopped = failure.Message }; }

        var expected = References?.FirstOrDefault(reference => reference.Text == step);
        if (expected?.ContactId != null && actual.ContactId != expected.ContactId)
            return this with { Stopped = ReaderIntentions.InFrench(step)
                ? "L’interlocuteur a changé. Précisez à qui vous souhaitez parler."
                : "The listener changed. Name the person you want to address." };
        if (expected?.ActionId != null && (actual.ActionId != expected.ActionId || actual.Label != expected.Label) ||
            actual.ActionId == null && StoryEngine.NamesPreparedAction(book, state, step))
            return this with { Stopped = ReaderIntentions.InFrench(step)
                ? "L’étape suivante n’est plus disponible. Le plan est en attente."
                : "The next step is unavailable. The remaining plan is on hold." };
        return this;
    }
}
