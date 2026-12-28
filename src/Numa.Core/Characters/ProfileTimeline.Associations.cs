namespace Numa.Core;

// The actor remembers their own experience of the target. No remembered
// line, private motive or raw association from a story rule is exported.
public sealed record ProfileAssociation(int Revision, int Chapter, string ActorId, string? TargetId,
    string Kind, string Cue, string Episode, int Strength, int Count, bool Resolved, string Reason);

public static partial class ProfileTimeline
{
    public static IReadOnlyList<ProfileAssociation> Associations(BookEdition book, Reading state,
        string actorId, string? targetId = null)
    {
        if (!CanRecall(book, state, actorId, targetId, out var here)) return [];
        return Experiences(book, state, here).Links.Where(a => a.ActorId == actorId &&
            (targetId == null || a.TargetId == targetId) && RecallAllowed(here, state, actorId, a.TargetId))
            .OrderByDescending(a => a.Strength).ThenByDescending(a => a.Revision).Take(12).ToArray();
    }

    private static bool RecallAllowed(Scene here, Reading state, string actor, string? other) =>
        UsesBaseline(state, actor, other) && (other == null || !CharacterReality.Masked(here, state, other) &&
            !DiscreetAddress.Restricted(here, state, other));

    private static bool CanRecall(BookEdition book, Reading state, string actor, string? other, out Scene here)
    {
        here = book.FindScene(state.SceneId)!;
        return here != null && state.BookId == book.Id && state.Edition == book.Edition &&
            state.Branch == null && ReadingWorld.Position(state) < 0 && !string.IsNullOrWhiteSpace(actor) &&
            actor != other && !CharacterReality.Masked(here, state, actor) &&
            !DiscreetAddress.Restricted(here, state, actor) && (other == null ||
                !CharacterReality.Masked(here, state, other) && !DiscreetAddress.Restricted(here, state, other));
    }

    private sealed partial class PairHistory
    {
        internal readonly Dictionary<(int Revision, string Kind), int> Reminders = [];
        internal readonly Dictionary<int, string> Objects = [];
        internal readonly Dictionary<int, string> Events = [];
        internal readonly Dictionary<int, string> Sensory = [];
        // A private reaction can remind its holder of an earlier incident.
        // It is not a forecast of the other participant's conduct.
        internal readonly Dictionary<int, ProfileEpisode> Feelings = [];
    }

    private sealed partial class Evolution
    {
        internal readonly List<ProfileAssociation> Links = [];

        private void Associate(BookEdition book, Reading state, Scene scene, Dictionary<int, Moment> actual)
        {
            if (Encounters.Count == 0 || state.Branch != null || ReadingWorld.Position(state) >= 0 ||
                scene.Interventions.Count != 0 || scene.ReplyReturn != null || PovChoices.IsPicker(book, scene)) return;
            var here = scene.At(state);
            int entry = state.Turns.TakeLast(HistoryLimit).LastOrDefault(t => t.SceneId == scene.Id &&
                t.FromSceneId != scene.Id && actual.ContainsKey(t.Revision))?.Revision ?? 0;
            var lines = BehaviorLines.TakeLast(256).ToLookup(l => (l.Revision, l.Target, l.Actor), l => l.Words);
            foreach (var ((actor, target), pair) in Encounters)
            {
                if (actor != here.ViewpointId && target != here.ViewpointId) continue;
                string other = actor == here.ViewpointId ? target : actor;
                if (here.People.Find(p => p.Id == other) is not { } person ||
                    !SocialInteractions.Recognized(here, state, person) || DiscreetAddress.Restricted(here, state, other) ||
                    !UsesBaseline(state, actor, target)) continue;
                var recent = pair.Recent(state, Day).Concat(pair.Feelings.Values.TakeLast(12)).Where(e =>
                    (state.Revision - e.Revision is >= 0 and <= 128 || pair.Unsettled.Contains(e.Revision) ||
                        pair.BrokenAgreements.Contains(e.Revision)) &&
                    actual.TryGetValue(e.Revision, out var at) && SameScope(at))
                    .OrderByDescending(e => e.Revision).Take(12).ToArray();
                if (recent.Length == 0) continue;
                RepeatedPressure(book, state, actor, target, recent);
                var matches = new List<(ProfileEpisode Episode, string Kind, string Cue, int Weight)>();
                foreach (var e in recent)
                {
                    if (e.Revision >= state.Revision) continue;
                    var origin = actual[e.Revision].Scene;
                    if (e.Revision < entry && (origin.Id == here.Id ||
                        origin.PlaceId != null && origin.PlaceId == here.PlaceId))
                        matches.Add((e, "place", "Return to the same place", 6));
                    if (pair.Objects.TryGetValue(e.Revision, out var item) &&
                        here.Possessions.Any(p => p.Id == item && p.HolderId == actor) &&
                        state.PersonalItems.Any(p => p.SourceId == item && p.HolderId == actor &&
                            !p.Consumed && p.Container == null))
                        matches.Add((e, "object", "The same guarded object", 10));
                    if (lines[(e.Revision, actor, target)].Intersect(lines[(state.Revision, actor, target)],
                            StringComparer.Ordinal).Any())
                        matches.Add((e, "phrase", "The same words were addressed to this person", 12));
                    if (pair.Events.TryGetValue(e.Revision, out var id) && pair.Events.GetValueOrDefault(state.Revision) == id)
                        matches.Add((e, "event", "The same event was witnessed again", 12));
                    if (pair.Sensory.TryGetValue(e.Revision, out var sense))
                        matches.Add((e, sense == "heard" ? "sound" : "sight",
                            sense == "heard" ? "The same sound was heard again" : "The same sight recurred", 10));
                    if (origin.Id == here.Id && actual.TryGetValue(state.Revision, out var latest) &&
                        latest.Scene.Id == origin.Id && latest.Turn.ActionId == actual[e.Revision].Turn.ActionId &&
                        origin.Actions.Any(a => a.Id == latest.Turn.ActionId) &&
                        recent.Any(r => r.Revision == state.Revision && r.Kind == e.Kind))
                        matches.Add((e, "action", "The same decision was observed again", 10));
                }
                foreach (var group in matches.GroupBy(m => (m.Kind, m.Episode.Kind, m.Episode.Resolved)))
                {
                    var match = group.First();
                    var episode = match.Episode;
                    int count = group.Select(m => m.Episode.Revision).Distinct().Count();
                    int age = Math.Clamp((state.Minute - actual[episode.Revision].Turn.Minute) / Day, 0, 60);
                    int boost = Math.Max(1, match.Weight + Math.Min(6, (count - 1) * 2) - age);
                    if (!episode.Resolved)
                    {
                        // Multiple cues for the same encounter can reinforce
                        // its importance only once, without changing history.
                        var key = (episode.Revision, episode.Kind);
                        pair.Reminders[key] = Math.Max(pair.Reminders.GetValueOrDefault(key), boost);
                    }
                    Links.Add(new(episode.Revision, episode.Chapter, actor, target, match.Kind, match.Cue, episode.Kind,
                        Math.Clamp(episode.Strength + (episode.Resolved ? 0 : boost) - age, 1, 100),
                        count, episode.Resolved, episode.Resolved ? "The earlier incident was addressed." : episode.Event));
                }
            }
            Links.Sort(static (a, b) => a.Strength == b.Strength
                ? b.Revision.CompareTo(a.Revision) : b.Strength.CompareTo(a.Strength));
        }

        // Different actions can share an authored sensory cue. Match direct
        // observations in the same channel, never private action prose.
        private void SensoryReminders(BookEdition book, Reading state, Dictionary<int, Moment> actual,
            CharacterMemory[] memories, Func<Moment, string, string, bool> known)
        {
            if (!actual.TryGetValue(state.Revision, out var now) || !SameScope(now) ||
                !memories.Any(m => m.Revision == state.Revision && m.Kind is "heard-action" or "witnessed-action")) return;
            var current = new HashSet<(string Observer, string Actor, string Sense, string Evidence)>();
            foreach (var m in memories.Where(m => state.Revision - m.Revision <= 128 &&
                         m.Kind is "heard-action" or "witnessed-action").OrderByDescending(m => m.Revision))
            {
                if (!Encounters.TryGetValue((m.CharacterId, m.SubjectId), out var pair)) continue;
                var at = actual[m.Revision];
                if (!SameScope(at) || !known(at, m.CharacterId, m.SubjectId) ||
                    at.Scene.Actions.Find(a => a.Id == at.Turn.ActionId) is not
                        { IsIncidental: false, Participation: null } action) continue;
                var sight = book.VisibleActions.GetValueOrDefault((at.Scene.Id, action.Id));
                if ((sight?.Excerpt ?? action.Hearing?.Sight ?? action.WitnessSummary) is not { Length: > 0 } cue ||
                    ObservedChannel(at.Scene, action, m, cue, sight != null || action.Hearing != null) is not { } sense) continue;
                var key = (m.CharacterId, m.SubjectId, sense, cue);
                if (m.Revision == state.Revision) current.Add(key);
                else if ((at.Scene.Id, action.Id) != (now.Scene.Id, now.Turn.ActionId) && current.Contains(key))
                    pair.Sensory[m.Revision] = sense;
            }
        }

        private void WitnessedEvents(BookEdition book, Reading state, Dictionary<int, Moment> actual,
            CharacterMemory[] memories, Func<Moment, string, string, bool> known)
        {
            if (state.Events.Count == 0) return;
            var applied = state.Events.TakeLast(HistoryLimit)
                .Where(e => e.Outcome == EventOutcome.Applied && e.ResolvedMinute == e.DueMinute &&
                    e.ResolvedRevision >= e.CauseRevision && e.DueMinute <= state.Minute)
                .Select(e => (e.RuleId, e.ResolvedRevision, e.ResolvedMinute)).ToHashSet();
            var reactions = state.SocialHistory.TakeLast(HistoryLimit)
                .Where(r => r is { Kind: "reaction", Attitude: not null })
                .ToLookup(r => (r.SceneId, r.Key, r.Revision, r.ActorId, r.SubjectId));
            foreach (var m in memories)
            {
                if (m.Kind != "event-observation" || m.EventId is not { } id || m.ObservedAt is not int minute ||
                    !applied.Contains((id, m.Revision, minute)) ||
                    !book.EventsById.TryGetValue(id, out var rule) || rule.ActorId != m.SubjectId ||
                    rule.SiteSceneId != m.SceneId || !rule.Witnesses.Contains(m.CharacterId) ||
                    rule.Discoveries.All(d => d.SceneId != m.SceneId || d.Text != m.Item) ||
                    rule.Reactions?.FirstOrDefault(r => r.ObserverId == m.CharacterId) is not { } response ||
                    !reactions[(m.SceneId, id, m.Revision, m.CharacterId, m.SubjectId)]
                        .Any(r => r.Minute == minute && r.Detail == response.Association)) continue;
                var at = actual[m.Revision];
                if (!SameScope(at) || !known(at, m.CharacterId, m.SubjectId) ||
                    Pair(at, m.CharacterId, m.SubjectId) is not { } pair ||
                    !pair.Events.TryAdd(m.Revision, id)) continue;
                if (response.Trust < 0 || response.Suspicion > 0)
                    pair.Remember(at, "concern", "A witnessed event caused concern.",
                        "A reason to check a similar situation.", 55, [m.CharacterId]);
                else if (response.Trust > 0 || response.Loyalty > 0)
                    pair.Remember(at, "support", "A witnessed event reinforced trust.",
                        "A reason to remember earlier support.", 55, [m.CharacterId]);
            }
        }
    }
}
