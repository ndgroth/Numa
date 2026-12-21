namespace Numa.Core;

// The private memory is written for its holder. Only LaterBehavior and the optional
// follow-up are written for the other participant to observe.
public sealed record EmotionalEffect(string CharacterId, string Emotion, string Memory, string LaterBehavior,
    string FollowupLabel = "", string FollowupPassage = "")
{
    public List<string> FollowupAliases { get; init; } = [];
    public List<SpokenSpan> FollowupSpeech { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Text(CharacterId, 120) && Text(Emotion, 80) && Text(Memory, 400) &&
        Text(LaterBehavior, 400) &&
        (FollowupLabel=="" && FollowupPassage=="" && FollowupAliases is {Count:0} && FollowupSpeech is {Count:0} ||
         Text(FollowupLabel, 160) && Text(FollowupPassage, 900) &&
         FollowupAliases is { Count: <= 4 } && FollowupAliases.All(a => Text(a, 160)) &&
         FollowupAliases.Distinct(StringComparer.OrdinalIgnoreCase).Count() == FollowupAliases.Count);

    private static bool Text(string? value, int limit) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= limit;
}

public static class EmotionalContinuity
{
    internal static Reading Remember(Reading reading, Scene origin, StoryAction action)
    {
        if (action.EmotionalEffect is { } effect)
        {
            var receiver = origin.People.Single(p => p.Id == effect.CharacterId);
            var memory = new CharacterMemory(receiver.Id, origin.ViewpointId, "emotional-encounter", effect.Memory,
                origin.Id, reading.Revision, receiver.SubjectName)
            { Emotion = effect.Emotion, TriggerActionId = action.Id };
            return reading with { CharacterMemories = [.. reading.CharacterMemories, memory] };
        }
        if (action.FollowupOfRevision is { } revision)
        {
            var memories = reading.CharacterMemories.Select(m => m.Revision == revision && m.SubjectId == origin.ViewpointId &&
                Retained(reading, m) ? m with { FollowedUp = true } : m).ToList();
            return reading with { CharacterMemories = memories };
        }
        return reading;
    }

    private static bool RecognizesContact(Scene scene, Reading reading, string id) =>
        CharacterReality.ActorPresent(scene, reading, id) && !CharacterReality.Masked(scene, reading, id);

    private static bool Retained(Reading reading, CharacterMemory memory) =>
        memory.Kind == "emotional-encounter" && memory.Revision <= reading.Revision &&
        KnowledgeHistory.LearnedMinute(reading, memory) <= reading.Minute && ReadingConcepts.Remembered(reading, memory);

    internal static IEnumerable<string> FeelingsFor(Scene scene, Reading reading)
    {
        var present = scene.People.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        // A settled encounter is still remembered. Select the latest reaction
        // before checking settlement, so an older feeling cannot take its place.
        return reading.CharacterMemories.AsEnumerable().Reverse().Where(m => m.CharacterId == scene.ViewpointId &&
            present.Contains(m.SubjectId) && Retained(reading, m))
            .DistinctBy(m => m.SubjectId).Where(m => !m.FollowedUp && m.Emotion != null &&
                RecognizesContact(scene, reading, m.SubjectId))
            .Select(m => m.Emotion!);
    }

    private static bool AtSamePlace(Scene first, Scene other) =>
        first.Chapter == other.Chapter && (first.PlaceId != null && other.PlaceId != null
            ? first.PlaceId == other.PlaceId : first.Location.Equals(other.Location, StringComparison.OrdinalIgnoreCase));

    private static bool LaterEncounter(BookEdition book, Scene scene, Reading reading, CharacterMemory memory)
    {
        var origin = book.ScenesById[memory.SceneId];
        if (!AtSamePlace(origin, scene)) return true;
        // A person can leave and return while the viewpoint stays in one room.
        // Present contact is checked by AtReunion. An entrance alone is not a reunion.
        if (scene.World?.Reality is { Encounters.Count: > 0 } &&
            reading.ExperienceHistory.Exists(e => e.SceneId == scene.Id && e.Kind == "encounter" &&
                e.SubjectId == memory.CharacterId && e.State == "exit" && e.Revision >= memory.Revision &&
                e.Revision <= reading.Revision && e.Minute <= reading.Minute)) return true;
        // A new camera angle in one shared encounter doesn't mature the response.
        // Count an intervening scene only when at least one of these people was there.
        for (int i = reading.Turns.Count - 1; i >= Math.Max(0, memory.Revision - 1); i--)
        {
            var turn = reading.Turns[i];
            if (turn.Revision > reading.Revision || turn.Minute > reading.Minute ||
                turn.SceneId == turn.FromSceneId || turn.SceneId == scene.Id) continue;
            var other = book.ScenesById[turn.SceneId];
            bool Has(string id) => other.ViewpointId == id || other.People.Any(p => p.Id == id);
            var actor = Has(memory.SubjectId);
            var recipient = Has(memory.CharacterId);
            if (actor != recipient || actor && !AtSamePlace(origin, other)) return true;
        }
        return false;
    }

    private static IEnumerable<(CharacterMemory Memory, EmotionalEffect Effect)> AtReunion(BookEdition book, Scene scene, Reading reading)
    {
        if (scene.Ending || scene.People.Count == 0 || book.EmotionalEffects.Count == 0) yield break;
        var remaining = scene.People.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        for (int i = reading.CharacterMemories.Count - 1; i >= 0 && remaining.Count > 0; i--)
        {
            var m = reading.CharacterMemories[i];
            if (m.SubjectId != scene.ViewpointId || !Retained(reading, m) || !remaining.Remove(m.CharacterId)) continue;
            // A private feeling needs only its holder's recognition. Acting on a shared
            // history at a reunion requires both participants to recognize each other.
            if (!RecognizesContact(scene, reading, m.CharacterId) ||
                CharacterReality.Identity(reading, m.CharacterId, m.SubjectId) is { State: not "recognized" }) continue;
            // A newer response replaces the older disposition, even after its follow-up is settled.
            if (!m.FollowedUp && m.TriggerActionId != null && book.EmotionalEffects.TryGetValue((m.SceneId, m.TriggerActionId), out var effect)
                && effect.CharacterId == m.CharacterId && LaterEncounter(book, scene, reading, m)) yield return (m, effect);
        }
    }

    public static IEnumerable<string> ObservableBehavior(BookEdition book, Scene scene, Reading reading) =>
        AtReunion(book, scene, reading).Where(entry => PassageSafety.AllowsReunion(book, scene, reading,
            entry.Memory, entry.Effect.LaterBehavior)).Select(entry => entry.Effect.LaterBehavior);

    internal static IEnumerable<StoryAction> Followups(BookEdition book, Scene scene, Reading reading)
    {
        foreach (var (memory, effect) in AtReunion(book, scene, reading))
        {
            bool Safe(string text) => PassageSafety.AllowsReunion(book, scene, reading, memory, text);
            if (effect.FollowupLabel.Length == 0 || !Safe(effect.FollowupLabel) || !Safe(effect.FollowupPassage) ||
                !effect.FollowupAliases.All(Safe)) continue;
            // Attribution is validated at the original encounter. A third
            // speaker may no longer be present, recognizable or understood.
            if (effect.FollowupSpeech.Any(s =>
                s.CharacterId != scene.ViewpointId && !RecognizesContact(scene, reading, s.CharacterId) ||
                !CharacterDialogue.CanQuote(scene, s.CharacterId))) continue;
            yield return new StoryAction
            {
                Id = $"emotional-followup-{memory.Revision}",
                Label = effect.FollowupLabel,
                Aliases = effect.FollowupAliases,
                Passage = effect.FollowupPassage,
                Speech = effect.FollowupSpeech,
                FollowupOfRevision = memory.Revision,
                CharacterReaction = true
            };
        }
    }
}
