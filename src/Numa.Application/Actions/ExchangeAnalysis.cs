using Numa.Core;

namespace Numa.Web.Services;

public interface IExchangeReader
{
    Task<IReadOnlyList<ExpressedTrait>?> ReadAsync(string opening, string reply, CancellationToken token);
}

public interface IConductReader
{
    Task<IReadOnlyList<ConductCue>?> ReadAsync(ConductSample sample, CancellationToken token);
}

internal static class ExchangeAnalysis
{
    // Analyze a delivered event once. Replaying a reading consumes the saved
    // observations and never asks a model to score the same event again.
    internal static async Task<Reading> ObserveAsync(BookEdition book, Reading state,
        IExchangeReader reader, CancellationToken token)
    {
        if (state.Turns.LastOrDefault() is not { ObservedExchange: null, ObservedConduct: null } turn ||
            ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful ||
            ProfileTimeline.Delivered(book, state) is not { } lines) return state;
        var scores = await reader.ReadAsync(lines.Opening, lines.Reply, token);
        if (scores != null && !ProfileTimeline.ValidObservations(lines.Opening, lines.Reply, scores)) return state;
        var updated = state with { Turns = [.. state.Turns] };
        updated.Turns[^1] = turn with
        {
            ObservedExchange = new(lines.ActorId, lines.SubjectId, [.. scores ?? []]) { Unavailable = scores == null }
        };
        return updated;
    }

    private static ProfileTimeline.ConductInput? Sample(BookEdition book, Reading state, string rendered)
    {
        if (state.Turns.LastOrDefault() is not { ObservedExchange: null, ObservedConduct: null } turn ||
            ReaderIntentions.Freedom(state) == NarrativeFreedom.Faithful || state.Environment != null ||
            state.Branch != null || ProfileTimeline.ConductFor(book, state) is not { } input ||
            !rendered.Contains(turn.Passage, StringComparison.Ordinal)) return null;
        return input;
    }

    internal static bool CanObserveConduct(BookEdition book, Reading state, string rendered) =>
        Sample(book,state,rendered) != null;

    internal static async Task<Reading> ConductAsync(BookEdition book, Reading state, string rendered,
        IConductReader reader, CancellationToken token)
    {
        if (Sample(book,state,rendered) is not { } input) return state;
        var turn = state.Turns[^1];
        var scores = await reader.ReadAsync(input.Sample, token);
        if (!ProfileTimeline.ValidConduct(input.Sample, scores)) scores = null;
        var updated = state with { Turns = [.. state.Turns] };
        updated.Turns[^1] = turn with
        {
            ObservedConduct = new(input.ActorId, input.TargetId, input.Kind, scores?.ToArray())
        };
        return updated;
    }
}
