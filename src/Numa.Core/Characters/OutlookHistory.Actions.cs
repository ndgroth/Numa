namespace Numa.Core;

public static partial class OutlookHistory
{
    // An edition can make a particular passage conditional on actual
    // practice. Identical names or matching language never create a link.
    public static bool CanLink(Scene scene,PerspectiveEvidence entry) =>
        entry.ExperienceKey is { Length: > 0 } && entry.TowardId == null &&
        (entry.ParticipantId == null || entry.ParticipantId != scene.ViewpointId &&
            scene.People.Any(p => p.Id == entry.ParticipantId && !p.Masked && !string.IsNullOrWhiteSpace(p.Name))) &&
        PerspectiveEvidence.Outlook(entry.Kind) && Experiences(scene,entry).Any(e => e != null &&
            Math.Sign(e.Delta) == PerspectiveEvidence.OutlookDelta(entry.Kind) &&
            scene.Actions.Any(a => a.Id == e.ActionId && (PerspectiveEvidence.Lane(entry.Kind) == "confidence" ||
                a.To == null || a.To == scene.Id)));

    private static IReadOnlyList<Experience> Experiences(Scene scene,PerspectiveEvidence entry)
    {
        var dimension = PerspectiveEvidence.Lane(entry.Kind);
        var actor = entry.ParticipantId ?? scene.ViewpointId;
        if (dimension == "confidence")
            return scene.World?.Development?.FirstOrDefault(t => t is { Kind:"confidence",Adaptation:null } &&
                t.Actor(scene) == actor && t.Key == entry.ExperienceKey)?.Experiences ?? [];
        if (dimension is "fear" or "boundary")
            return scene.World?.Reality?.Dispositions.FirstOrDefault(d => d is { DecayMinutes:null,Stimulus:null } &&
                d.Kind == dimension && d.ActorId == actor && d.Key == entry.ExperienceKey)?.Experiences ?? [];
        return [];
    }

    // Lazily indexed per projection. Neither a visit nor choosing a label
    // proves that a track actually moved, in particular at its limits.
    internal sealed class ActionReceipts
    {
        private readonly HashSet<(int Revision,string Key,int Direction,bool Development)> earned = [];
        private readonly HashSet<int> witnessed = [];

        internal ActionReceipts(Reading state,string actor,bool companion)
        {
            Turn? TurnAt(int revision,string scene)
            {
                if (revision < 1 || revision > state.Revision || revision > state.Turns.Count) return null;
                var turn = state.Turns[revision-1];
                return turn.Revision == revision && turn.FromSceneId == scene && turn.Minute <= state.Minute ? turn : null;
            }

            // Companion practice needs delivery to that character on the
            // actual turn as well as a matching change to their own scale.
            if (companion)
                foreach (var memory in state.CharacterMemories.TakeLast(4096))
                    if (memory.CharacterId == actor && !Attention.Partial(memory) &&
                        TurnAt(memory.Revision,memory.SceneId) is { } turn &&
                        !(memory.ObservedAt > turn.Minute || memory.ReceivedAt > turn.Minute))
                        witnessed.Add(memory.Revision);

            foreach (var entry in state.DevelopmentHistory.TakeLast(4096))
            {
                if (entry.ActorId != actor || entry.PractisedAt != null || entry.Previous == entry.Level ||
                    TurnAt(entry.Revision,entry.SceneId)?.ActionId != entry.ActionId) continue;
                earned.Add((entry.Revision,entry.Key,entry.Level.CompareTo(entry.Previous),true));
            }

            var levels = new Dictionary<string,int>(StringComparer.Ordinal);
            foreach (var entry in state.ExperienceHistory.TakeLast(4096))
            {
                if (entry.ActorId != actor || entry.Kind != "disposition" || entry.ReplacedBy != null ||
                    entry.Revision > state.Revision || entry.Minute > state.Minute) continue;
                if (levels.TryGetValue(entry.Key,out var previous) && previous != entry.Level &&
                    TurnAt(entry.Revision,entry.SceneId) is { } turn && turn.SceneId == entry.SceneId &&
                    turn.Minute == entry.Minute)
                    earned.Add((entry.Revision,entry.Key,entry.Level.CompareTo(previous),false));
                levels[entry.Key] = entry.Level;
            }
        }

        internal bool Confirms(Scene scene,Turn turn,PerspectiveEvidence entry)
        {
            int direction = PerspectiveEvidence.OutlookDelta(entry.Kind);
            bool development = PerspectiveEvidence.Lane(entry.Kind) == "confidence";
            return entry.ExperienceKey != null && (entry.ParticipantId == null || witnessed.Contains(turn.Revision)) &&
                earned.Contains((turn.Revision,entry.ExperienceKey,direction,development)) &&
                Experiences(scene,entry).Any(e => e.ActionId == turn.ActionId && Math.Sign(e.Delta) == direction);
        }
    }
}
