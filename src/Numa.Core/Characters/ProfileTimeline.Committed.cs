namespace Numa.Core;

// Bound to the delivered action, never to the next scene's hypothetical choices.
// The same receipt can follow a fork only when its turn survives the cut.
internal sealed record CommittedObservation(int Version, int Revision, string FromSceneId, string SceneId,
    string ActionId, int Minute, ExchangeAssessment? Exchange, ConductAssessment? Conduct,
    IReadOnlyList<ObserverOutlook>? Outlooks)
{
    internal bool Matches(Turn turn) => Version == 1 && Revision == turn.Revision && Minute == turn.Minute &&
        FromSceneId == turn.FromSceneId && SceneId == turn.SceneId && ActionId == turn.ActionId &&
        turn is { ObservedExchange: null, ObservedConduct: null, ObserverOutlooks: null } &&
        (Exchange == null) != (Conduct == null) &&
        (turn.Audit == null || turn.Audit.Actor == (Exchange?.SubjectId ?? Conduct?.ActorId)) &&
        (Outlooks == null || Outlooks.Count <= 16 && Outlooks.All(o => o is
            { Attention: >= 0 and <= 100, Goodwill: >= -100 and <= 100 } && o.ObserverId != o.ActorId));
}

public static partial class ProfileTimeline
{
    internal static Reading WithCommittedObservation(BookEdition book, Reading saved, Reading assessed)
    {
        if (saved.ProfileObservation != null || saved.Id != assessed.Id || saved.BookId != assessed.BookId ||
            saved.Edition != assessed.Edition || saved.Revision != assessed.Revision || saved.Revision <= 0 ||
            saved.SceneId != assessed.SceneId || saved.Minute != assessed.Minute ||
            saved.Turns.Count != saved.Revision || assessed.Turns.Count != saved.Revision) return saved;
        var original = saved.Turns[^1];
        var update = assessed.Turns[^1];
        if (book.AuthorPolicy is { } policy && (!policy.PersonalityChanges ||
            book.FindScene(original.FromSceneId) is not { } origin || AuthorialIntegrity.Protected(book,origin) ||
            update.ObservedExchange is { } spoken && (AuthorialIntegrity.CharacterProtected(book,spoken.ActorId) ||
                AuthorialIntegrity.CharacterProtected(book,spoken.SubjectId)) ||
            update.ObservedConduct is { } acted && (AuthorialIntegrity.CharacterProtected(book,acted.ActorId) ||
                acted.TargetId is { } target && AuthorialIntegrity.CharacterProtected(book,target)))) return saved;
        if (original.Revision != saved.Revision || original.SceneId != saved.SceneId ||
            (update with { ObservedExchange = null, ObservedConduct = null, ObserverOutlooks = null }) != original)
            return saved;
        var receipt = new CommittedObservation(1, original.Revision, original.FromSceneId, original.SceneId,
            original.ActionId, original.Minute, update.ObservedExchange, update.ObservedConduct, update.ObserverOutlooks);
        if (!receipt.Matches(original)) return saved;
        if (receipt.Exchange is { } exchange)
        {
            if (Delivered(book, saved) is not { } lines || lines.ActorId != exchange.ActorId ||
                lines.SubjectId != exchange.SubjectId || exchange.Unavailable ||
                !ValidObservations(lines.Opening, lines.Reply, exchange.Observations)) return saved;
        }
        else if (receipt.Conduct is not { Cues: not null } conduct || ConductFor(book, saved) is not { } input ||
            input.ActorId != conduct.ActorId || input.TargetId != conduct.TargetId || input.Kind != conduct.Kind ||
            !ValidConduct(input.Sample, conduct.Cues)) return saved;
        return saved with { ProfileObservation = receipt };
    }

    // StoryAudit has already allocated the next turn list. Only its new last
    // slot is owned by this writer. No old turn or shared list is modified.
    internal static Reading SealObservation(Reading before, Reading next)
    {
        if (before.ProfileObservation is not { } observation) return next;
        if (before.Id == next.Id && before.Revision > 0 && before.Turns.Count == before.Revision &&
            next.Revision == before.Revision + 1 && next.Turns.Count == next.Revision &&
            next.Turns[^1].FromSceneId == before.SceneId && next.Turns[^1].Revision == next.Revision &&
            observation.Matches(before.Turns[^1]) && observation.Matches(next.Turns[^2]))
            next.Turns[^1] = next.Turns[^1] with { PriorProfileObservation = observation };
        return next with { ProfileObservation = null };
    }

    internal static Reading ForkObservations(Reading original, Reading fork)
    {
        var observation = original.BookId == fork.BookId && original.Edition == fork.Edition &&
            fork.Revision > 0 && fork.Revision <= original.Turns.Count && fork.Turns.Count == fork.Revision &&
            ObservationAt(original, fork.Revision - 1) is { } found && found.Matches(fork.Turns[^1]) ? found : null;
        return fork with { ProfileObservation = observation };
    }

    private static CommittedObservation? ObservationAt(Reading state, int index)
    {
        var turn = state.Turns[index];
        if (turn.Revision != index + 1) return null;
        var next = index + 1 < state.Turns.Count ? state.Turns[index + 1] : null;
        if (next != null && (next.Revision != index + 2 || next.FromSceneId != turn.SceneId)) return null;
        // Between Apply and Audit the prior assessment is still on the
        // reading, but menu ranking must see its effect on the preceding turn.
        var receipt = next?.PriorProfileObservation ??
            (index >= state.Turns.Count - 2 ? state.ProfileObservation : null);
        return receipt != null && receipt.Matches(turn) ? receipt : null;
    }

    // Only profile consumers see the projected copy. Evolution reconstructs
    // the actual delivery, speaker, audience and evidence on every reload.
    private static Turn AssessedTurn(BookEdition book, Reading state, int index)
    {
        var turn = state.Turns[index];
        if (ObservationAt(state, index) is not { } receipt ||
            book.FindScene(turn.FromSceneId)?.ViewpointId != (receipt.Exchange?.SubjectId ?? receipt.Conduct?.ActorId))
            return turn;
        return turn with { ObservedExchange = receipt.Exchange, ObservedConduct = receipt.Conduct,
            ObserverOutlooks = receipt.Outlooks };
    }
}
