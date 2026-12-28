namespace Numa.Core;

public sealed record ProfileStability(string Trait, int? Resistance, int Anchors,
    int Experiences, int Retained, long Days, string Stage);

public static partial class ProfileTimeline
{
    // One estimate per trait, direction and point in story time. No future
    // anchors, author adjustments, or physical steps are training examples.
    private static (int? Resistance, int Count) Stability(IReadOnlyList<ProfilePoint> curve, long at)
    {
        int left = 0, right = curve.Count;
        while (left < right)
        {
            int mid = left + (right - left) / 2;
            if (Position(curve[mid]) <= at) left = mid + 1;
            else right = mid;
        }
        int count = 0, movement = 0, previous = 0;
        for (int i = right - 1; i >= Math.Max(0, right - 24) && count < 10; --i)
        {
            var point = curve[i];
            if (point.EditRevision != null || point.Evidence == "Author baseline") continue;
            if (count != 0) movement += Math.Abs(previous - point.Value);
            previous = point.Value;
            count++;
        }
        return count < 3 ? (null, count) : (Math.Clamp(85 - 2 * movement / (count - 1), 15, 85), count);
    }

    private sealed partial class ExperienceCurve
    {
        internal (int Retained, int Experiences, long Days) LastingPattern()
        {
            var memory = MemoryAt(now);
            return (memory.Retained, memory.Repetitions,
                memory.FirstMinute == null || memory.Last == null ? 0 :
                Math.Max(0L, (long)history.MinuteAt(memory.Last.Revision) - memory.FirstMinute.Value) / history.Day);
        }
    }

    private sealed partial class Evolution
    {
        internal int MinuteAt(int revision) => journal[revision - 1].Minute;
    }

    public static ProfileStability? Persistence(BookEdition book, Reading state, string actor, string? other, string trait)
    {
        if (!Enabled(book, state) || !UsesBaseline(state, actor, other) ||
            !CanRecall(book, state, actor, other, out var here) || !RecallAllowed(here, state, actor, other)) return null;
        var history = Experiences(book, state, here);
        var key = history.Current(actor, other, ProfileCharacteristic.CatalogKey(trait));
        var (basis, curve) = Project(book, here, history, key);
        var (resistance, count) = Stability(basis, Position(here.Chapter, history.Elapsed));
        var (retained, repetitions, days) = curve?.LastingPattern() ?? default;
        if (count == 0 && repetitions == 0) return null;
        string stage = repetitions >= 5 && days >= 14 && Math.Abs(retained) >= 4 ? "Sustained change" :
            retained != 0 ? "Learned tendency" : repetitions > 0 ? "Recent experience" : "Recorded disposition";
        return new(trait, resistance, count, repetitions, retained, days, stage);
    }
}
