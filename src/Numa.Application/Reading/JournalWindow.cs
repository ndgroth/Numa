using Numa.Core;

namespace Numa.Web.Services;

public sealed record ReadingEdition(string BookId, string Edition, string Digest)
{
    public static ReadingEdition From(SavedRun save) => new(save.State.BookId, save.State.Edition, save.EditionDigest);
}

// Moments and incoming turns for a contiguous interval. The state still
// describes the reading head. A window is for projection, never for writes.
public sealed record JournalWindow(StoredRun Row, int FirstTurn)
{
    public const int Limit = 128;
    public SavedRun Save => Row.Save;
    public int CurrentTurn => Save.State.Revision;
    public int LastTurn => FirstTurn + Save.Moments.Count - 1;

    public static void Validate(int? firstTurn, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(firstTurn.GetValueOrDefault());
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Limit);
    }

    public static JournalWindow From(StoredRun row, int? firstTurn, int count)
    {
        Validate(firstTurn, count);
        var save = row.Save;
        var first = firstTurn ?? Math.Max(0, save.Moments.Count - count);
        if (first >= save.Moments.Count) throw new KeyNotFoundException("That turn is unavailable.");
        var length = Math.Min(count, save.Moments.Count - first);
        var moments = save.Moments.GetRange(first, length);
        var turns = save.State.Turns.GetRange(Math.Max(0, first - 1), length - (first == 0 ? 1 : 0));
        var media = save.JournalMediaChanges ?? ReadingEnvironmentChange.FromTurns(save.State.Turns).ToArray();
        return new(row with { Save = save with { Moments = moments,
            JournalArrivalMinute = first > 0 && first + length == save.Moments.Count ? save.SceneArrivalMinute() : null,
            State = save.State with { Turns = turns, MediaChanges = media } } }, first);
    }
}
