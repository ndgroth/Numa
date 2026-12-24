namespace Numa.Core;

// A successful, deliberate recall can strengthen the specific experiences
// it retrieved. Simply loading a save, rendering menus or reading text cannot.
public sealed record Rehearsal(string Observer, IReadOnlyList<int> Revisions);

internal sealed class MemorySalience
{
    private readonly Reading state;
    private readonly int day;
    private readonly HashSet<int> emotional = [];
    private readonly Dictionary<int, (int Last, int Count)> rehearsals = [];

    internal MemorySalience(Reading state, string observer, int minutesPerDay = 1440, int? beforeRevision = null)
    {
        this.state = state;
        day = minutesPerDay;
        foreach (var turn in state.Turns)
        {
            if (turn.Rehearsal is not { } practice || practice.Observer != observer ||
                turn.Revision >= beforeRevision || turn.Revision > state.Revision) continue;
            foreach (var revision in practice.Revisions)
            {
                if (revision < 0 || revision >= turn.Revision) continue;
                if (rehearsals.TryGetValue(revision, out var previous) &&
                    turn.Minute - previous.Last < Math.Max(1, day / 24)) continue;
                rehearsals[revision] = (turn.Minute, Math.Min(4, previous.Count + 1));
            }
        }
        foreach (var memory in state.CharacterMemories)
            if (memory.CharacterId == observer && memory.Revision <= state.Revision &&
                (beforeRevision == null || memory.Revision < beforeRevision) &&
                IsEmotional(memory) && ReadingConcepts.Remembered(state,memory))
                emotional.Add(memory.Revision);
    }

    internal static bool IsEmotional(CharacterMemory memory) =>
        memory.Emotion != null || memory.Kind == "emotional-encounter";

    // Story days, not commands, age a memory. These are narrative weights.
    // Rehearsal gains are bounded and repeating the same query cannot farm them.
    internal int Strength(int revision, int importance, int? remindedAt = null)
    {
        int when = revision > 0 && revision <= state.Turns.Count ? state.Turns[revision - 1].Minute : 0;
        var weight = importance switch { 0 => 6, 1 => 12, 2 => 20, _ => 30 };
        if (emotional.Contains(revision)) weight = Math.Max(30, weight);
        if (rehearsals.TryGetValue(revision, out var rehearsal))
        {
            when = Math.Max(when, rehearsal.Last);
            weight += 2 * rehearsal.Count;
        }
        if (remindedAt is int recent && recent > when)
        {
            when = recent;
            weight += 2;
        }
        var days = Math.Max(0, state.Minute - when) / (double)day;
        return weight - (int)Math.Floor(2 * Math.Log2(1 + days));
    }

    internal int Strength(CharacterMemory memory)
    {
        int importance = memory.Kind switch
        {
            "noticed-attempt" or "loaned-item" or "account-correction" or "event-observation" => 2,
            "anticipation" or "unfamiliar-speech" => 0,
            _ => 1
        };
        return Strength(memory.Revision, importance);
    }
}
