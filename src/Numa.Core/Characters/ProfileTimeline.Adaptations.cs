namespace Numa.Core;

// Change describes the signal already represented in this reading. It is
// not another adjustment for a consumer to apply to the actor's profile.
public sealed record ProfileAdaptation(int Revision, int Chapter, string ActorId, string? TargetId,
    string Kind, string Trait, int Change, int Count, int Strength, string Reason);

public static partial class ProfileTimeline
{
    public static IReadOnlyList<ProfileAdaptation> Adaptations(BookEdition book, Reading state,
        string actorId, string? targetId = null)
    {
        if (!CanRecall(book, state, actorId, targetId, out var here)) return [];
        return Experiences(book, state, here).Patterns.Where(a => a.ActorId == actorId &&
            (targetId == null || a.TargetId == targetId) && RecallAllowed(here, state, actorId, a.TargetId) &&
            state.Revision - a.Revision is >= 0 and <= 128 && here.Chapter - a.Chapter is >= 0 and <= 16)
            .OrderByDescending(a => a.Revision).Take(12).ToArray();
    }

    private sealed partial class Evolution
    {
        internal readonly List<ProfileAdaptation> Patterns = [];
        private sealed record Reaction(Moment At, string Trait, int Count, int Response, int Recovery, bool Eased);
        private readonly Dictionary<(string, string, ProfileOwners), Reaction> reactions = [];
        private readonly Dictionary<(string, string, ProfileOwners), (CharacterDevelopment Last, int Count)> training = [];

        private void Pattern(Moment at, string actor, string? target, string kind, string trait,
            int change, int count, int strength, string reason)
        {
            if (owners.At(actor, target, at.Scene.Chapter) != owners.At(actor, target, chapter)) return;
            Patterns.Add(new(at.Turn.Revision, at.Scene.Chapter, actor, target, kind, trait, change,
                Math.Min(count, 12), Math.Clamp(strength, 1, 100), reason));
        }

        // Only a published emotional reaction permits a change of intensity.
        // Repeating a demand, or complying, establishes no emotion by itself.
        private void React(Moment at, string actor, string trait)
        {
            if (!SameScope(at)) return;
            var other = at.Scene.ViewpointId;
            var key = (actor, other, owners.At(actor, other, at.Scene.Chapter));
            int adjustmentAtOnset = EmotionalWeight(at, actor, trait);
            int count = 1, response = 12 + adjustmentAtOnset;
            int recovery = FeelingMinutes + adjustmentAtOnset * 3;
            string reason = "A recorded emotional reaction.";
            if (reactions.TryGetValue(key, out var prior) && prior.At.Scene.Id == at.Scene.Id &&
                prior.At.Turn.ActionId == at.Turn.ActionId && prior.Trait == trait)
            {
                if (prior.At.Turn.Revision >= at.Turn.Revision || prior.At.Time >= at.Time) return;
                if ((long)at.Turn.Minute - prior.At.Turn.Minute < prior.Recovery)
                {
                    count = prior.Count + 1;
                    int adjustment = Math.Min(6, count * 2) * (prior.Eased ? -1 : 1);
                    response += adjustment;
                    recovery = Math.Clamp(recovery + 2 * adjustment, 12, 72);
                    reason = prior.Eased ? "The same trigger followed a recorded easing of the earlier reaction."
                        : "The same trigger returned before the earlier reaction had subsided.";
                    Pattern(at, actor, other, prior.Eased ? "desensitization" : "sensitization",
                        trait, adjustment, count, 35 + count * 10, reason);
                }
            }
            reactions[key] = new(at, trait, count, response, recovery, false);
            Sensitivity.Add(new(actor, other, ProfileCharacteristic.Find(trait)?.Label ?? trait,
                at.Turn.Revision, 45 + response, count, recovery,
                adjustmentAtOnset == 0 ? reason : reason + " Earlier temperament affects the intensity and recovery time."));
            if (Pair(at, actor, other) is { } pair)
                pair.Feelings[at.Turn.Revision] = new(at.Turn.Revision, at.Scene.Chapter, at.Scene.Id, trait,
                    "A recorded incident affected this person.", "The reaction belonged to this encounter.",
                    45 + response, null, [actor]);
            Add(at, actor, null, trait, response, 53 + response, reason, recovery: recovery);
        }

        private void Ease(Moment at, string actor)
        {
            var other = at.Scene.ViewpointId;
            var key = (actor, other, owners.At(actor, other, at.Scene.Chapter));
            if (!SameScope(at) || !reactions.TryGetValue(key, out var prior) || prior.Eased ||
                prior.At.Scene.Id != at.Scene.Id || prior.At.Turn.Revision >= at.Turn.Revision ||
                at.Turn.Topic == null || at.Turn.Topic != prior.At.Turn.Topic ||
                at.Scene.Actions.Find(a => a.Id == at.Turn.ActionId)?.Topic != at.Turn.Topic ||
                at.Scene.Actions.Find(a => a.Id == prior.At.Turn.ActionId)?.Topic != at.Turn.Topic ||
                Changes.GetValueOrDefault(RecordKey(actor, null, prior.Trait, at.Scene.Chapter))?
                    .LastOrDefault()?.Revision != prior.At.Turn.Revision ||
                at.Turn.Minute < prior.At.Turn.Minute || at.Turn.Minute - prior.At.Turn.Minute >= prior.Recovery) return;
            reactions[key] = prior with { Eased = true };
            if (Pair(at, actor, other) is { } pair &&
                pair.Feelings.TryGetValue(prior.At.Turn.Revision, out var original))
                pair.Feelings[original.Revision] = original with { ResolvedAt = at.Turn.Revision, Strength = original.Strength / 3 };
            int amount = (int)Math.Round(prior.Response * (prior.Recovery - (at.Turn.Minute - prior.At.Turn.Minute)) /
                (double)prior.Recovery, MidpointRounding.AwayFromZero);
            if (amount <= 0) return;
            const string reason = "A recorded moment of relief eased the earlier reaction.";
            Add(at, actor, null, prior.Trait, -amount, 0, reason, easing: true);
            Pattern(at, actor, other, "recovery", prior.Trait, -amount, prior.Count, 50, reason);
        }

        private void RepeatedPressure(BookEdition book, Reading state, string actor, string target,
            ProfileEpisode[] recent)
        {
            var pressure = recent.Where(e => !e.Resolved && e.Kind == "pressure").DistinctBy(e => e.Revision).ToArray();
            if (pressure.Length < 2) return;
            var latest = pressure[0];
            var effect = Turning.FirstOrDefault(e => e.ActorId == actor && e.TargetId == target &&
                e.Revision == latest.Revision && e.Change < 0);
            if (effect == null) return;
            bool withdrew = latest.SceneId == state.SceneId && book.FindScene(state.SceneId) is { } site &&
                site.ViewpointId == target && CharacterDialogue.CanConvey(site, actor, target) &&
                Attention.SoundReaches(site, state, actor, target) &&
                CharacterDeliberation.Withdrawn(book, state, actor, target) &&
                state.SocialHistory.TakeLast(128).Any(e => e.Revision == latest.Revision && e.ActorId == actor &&
                    e.SubjectId == target && e.SceneId == latest.SceneId && e is { DeliberateReply: true, Response: "silent" });
            Patterns.Add(new(latest.Revision, latest.Chapter, actor, target, withdrew ? "avoidance" : "sensitization",
                effect.Trait, effect.Change, pressure.Length, latest.Strength, withdrew
                    ? "The listener stopped answering after repeated direct pressure."
                    : "An earlier demand was still unresolved when pressure returned."));
        }

        // A projected level or an action label alone is insufficient. Verify
        // the progression, spacing and inactivity against the published track.
        private void Practised(Moment at, DevelopmentTrack track, CharacterDevelopment receipt,
            string trait, int change)
        {
            if (!SameScope(at)) return;
            var actor = at.Scene.ViewpointId;
            var key = (actor, track.Key, owners.At(actor, null, at.Scene.Chapter));
            bool previous = training.TryGetValue(key, out var progress);
            var last = previous ? progress.Last : null;
            if (receipt.Encounter != track.Adaptation?.Encounter ||
                track.Adaptation != null && receipt.PractisedAt != at.Turn.Minute ||
                last != null && (last.Revision >= at.Turn.Revision ||
                    last.PractisedAt is int prior && at.Turn.Minute - prior < track.Adaptation?.MinimumSpacing) ||
                receipt.Previous != (last?.Level ?? track.Initial) ||
                (receipt.AfterInactivity ?? receipt.Previous) != CharacterGrowth.LevelAt(last, at.Turn.Minute, track)) return;
            int count = previous && receipt.AfterInactivity == null ? progress.Count + 1 : 1;
            training[key] = (receipt, count);
            if (count < 2) return;
            Pattern(at, actor, null, trait == "confidence" ? "confidence" : "practice", trait, change, count,
                Math.Abs(receipt.Level - track.Initial) * 10, trait == "confidence"
                    ? "Repeated practice changed confidence on this task."
                    : "Repeated work advanced a documented skill.");
        }
    }
}
