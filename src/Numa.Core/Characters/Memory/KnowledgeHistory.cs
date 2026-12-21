namespace Numa.Core;

public sealed record KnowledgeRequirement(string Topic, string Status, string? Text = null);

// Validity describes the observer's grounds for relying on a statement.
// A private change elsewhere in the world cannot reveal itself through a menu.
public static partial class KnowledgeHistory
{
    internal static void Validate(BookEdition book)
    {
        foreach (var action in book.Scenes.SelectMany(s => s.Actions).Concat(book.Rules.Select(r => r.Action)))
        {
            if (action.Account?.ValidForMinutes is int duration &&
                (book.FormatVersion < 18 || duration is < 1 or > 5256000 || action.Account.Basis == "cover"))
                throw new BookValidationException($"'{action.Id}' needs a dated observation or report in format 18.");
            if (action.KnowledgeRequires is { } requirement &&
                (book.FormatVersion < 18 || string.IsNullOrWhiteSpace(requirement.Topic) ||
                    requirement.Topic.Length > 80 || requirement.Topic.Any(char.IsControl) ||
                    requirement.Text != null && (string.IsNullOrWhiteSpace(requirement.Text) ||
                        requirement.Text.Length > 600 || requirement.Text.Any(char.IsControl)) ||
                    requirement.Status is not ("current" or "stale" or "changed")))
                throw new BookValidationException($"'{action.Id}' needs a valid knowledge requirement in format 18.");
        }
    }

    public static int ObservedMinute(Reading state, CharacterMemory memory) =>
        memory.ObservedAt ?? (memory.Revision > 0 && memory.Revision <= state.Turns.Count
            ? state.Turns[memory.Revision - 1].Minute : 0);

    internal static int LearnedMinute(Reading state, CharacterMemory memory) =>
        memory.ReceivedAt ?? ObservedMinute(state,memory);

    public static bool Stale(Reading state, CharacterMemory memory)
    {
        if (memory.Search!=null && Inspection.Reopened(state,memory)) return true;
        if (memory.ValidUntil <= state.Minute || memory.LocationBound &&
            (memory.SceneId != state.SceneId || state.Turns.Skip(memory.Revision).Any(t => t.SceneId != memory.SceneId)))
            return true;
        // A fresh inspection supersedes this observer's earlier reading of
        // a changing condition. Private world state never enters the test.
        if (memory.Topic == null || !CharacterRecall.IsAccount(memory)) return false;
        bool datedObservation = (memory.ValidUntil != null || memory.Change != null) &&
            memory.Kind is "account-observed" or "account-correction";
        for (int i = state.CharacterMemories.Count - 1; i >= 0; i--)
        {
            var later = state.CharacterMemories[i];
            if (later.Revision < memory.Revision || ReferenceEquals(memory,later)) break;
            if (later.Revision <= state.Revision && later.CharacterId == memory.CharacterId &&
                later.Topic == memory.Topic && (later.Change != null || datedObservation) && Direct(later) &&
                ObservedMinute(state,later) >= ObservedMinute(state,memory) &&
                LearnedMinute(state,later) <= state.Minute &&
                ReadingConcepts.Remembered(state,later)) return true;
        }
        return false;
    }

    public static bool Current(Reading state, CharacterMemory memory) =>
        memory.Revision <= state.Revision && !((memory.ReceivedAt ?? memory.ObservedAt) > state.Minute) &&
            !Stale(state,memory) && !CorrectionHistory.Superseded(state,memory) && ReadingConcepts.Remembered(state,memory);

    public static bool Matches(Reading state, string observer, KnowledgeRequirement? condition)
    {
        if (condition == null) return true;
        var evidence = Evidence(state,observer,condition.Topic);
        var assessment = Weigh(state,evidence);
        if (assessment is not { Best: { } latest, Rival: null } ||
            condition.Text != null && !StatementMeaning.Equivalent(latest.Item,condition.Text,latest.PaidDaysPerWeek)) return false;
        if (condition.Status == "stale") return Stale(state,latest);
        if (!Current(state,latest)) return false;
        if (condition.Status == "changed")
            return Direct(latest) && evidence.FirstOrDefault(m => Direct(m) &&
                !(m.Change != null && StatementMeaning.Equivalent(m.Item,latest.Item)) &&
                (ObservedMinute(state,m) < ObservedMinute(state,latest) ||
                    (latest.Change != null || m.Change != null) && m.Revision < latest.Revision)) is { } old &&
                (latest.Change != null || old.Change != null
                    ? !StatementMeaning.Equivalent(latest.Item,old.Item) : StatementMeaning.Disagree(latest,old));
        return true;
    }

    internal static string Dated(Reading state, CharacterMemory memory)
    {
        int at = ObservedMinute(state,memory);
        string when = memory.ReceivedAt is int received && received > at
            ? $"From minute {at}, received at minute {received}" : $"Last known at minute {at}";
        return $"{when} · {IncidentalActions.MemoryDescription(memory)}";
    }

    public static string Describe(Reading state, CharacterMemory memory) =>
        Stale(state, memory) ? Dated(state,memory) : IncidentalActions.MemoryDescription(memory);
}
