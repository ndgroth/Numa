namespace Numa.Core;

// This is a relative priority, never a probability of agreement.
public sealed record ProfileObjective(string Kind, int Priority, string Aim, string Tactic,
    IReadOnlyList<ProfileFactor> Factors, int? FromRevision = null, int? PerceivedContempt = null);

public static partial class ProfileTimeline
{
    public static IReadOnlyList<ProfileObjective> Objectives(BookEdition book, Reading state,
        string actorId, string targetId)
    {
        if (!Enabled(book, state) || actorId == targetId || book.FindScene(state.SceneId) is not { } scene)
            return [];
        var here = scene.At(state);
        if (!ReaderIntentions.Available(here, state) || ReaderIntentions.Freedom(state) != NarrativeFreedom.Free ||
            here.ViewpointId != targetId && here.ViewpointId != actorId) return [];
        string other = here.ViewpointId == targetId ? actorId : targetId;
        if (here.People.Find(p => p.Id == other) is not { } partner ||
            !SocialInteractions.Recognized(here, state, partner) || DiscreetAddress.Restricted(here, state, other))
            return [];
        return Priorities(book, here, state, actorId, targetId, Active(book, state, actorId, targetId));
    }

    private static IReadOnlyList<ProfileObjective> Priorities(BookEdition book, Scene here, Reading state,
        string actor, string other, ActiveProfile profile)
    {
        if (!profile.Enabled) return [];
        var goals = new List<ProfileObjective>();
        bool history = UsesBaseline(state, actor, other);
        var episodes = history ? Episodes(book, state, actor, other) : [];
        var incident = episodes.FirstOrDefault(e => !e.Resolved && e.Strength >= 45 &&
            e.Kind is "breach" or "pressure" or "concern" or "rebuff");
        var support = episodes.FirstOrDefault(e => e.Strength >= 35 && e.Kind is "support" or "gratitude" or "repair");
        var perceived = history ? Perception(book, state, actor, other) : null;
        var situation = Situation(book, state, actor, other, false);
        bool publicSetting = situation.InCompany;
        var motives = new Motives(book, state, actor, other, profile, situation);

        void Want(string kind, string aim, string tactic, Signal? cause, int urgency = 0,
            ProfileEpisode? episode = null, ProfilePerception? impression = null)
        {
            if (cause == null && episode == null && impression == null) return;
            int weight = Math.Max(cause?.Strength ?? 0, episode?.Strength ?? impression?.Perceived ?? 0);
            ProfileFactor[] factors = cause == null ? [] : cause.Second == null ? [cause.First] : [cause.First, cause.Second];
            goals.Add(new(kind, Math.Clamp(weight + urgency, 0, 100), aim, tactic, factors,
                episode?.Revision ?? impression?.LatestRevision, impression?.Perceived));
        }

        if (incident != null)
        {
            bool lasting = TurningPoints(book, state, actor, other)
                .Any(p => p.Revision == incident.Revision && p.Change < 0);
            Want("boundary", "Protect a boundary", "Ask for an explanation before going further.",
                Strongest(profile, "selfControl", "suspicion", "resentment"), lasting ? 20 : 12, incident);
        }
        if (perceived is { Perceived: >= 60, Confidence: >= 35 })
            Want("caution", "Avoid another slight", "Test the other person's intentions.",
                Strongest(profile, "skepticism", "attention"), 6, impression: perceived);
        if (history && incident == null && !publicSetting &&
            Expectations(book, state, actor, other).FirstOrDefault() is { Surprise: >= 50 } unexpected &&
            unexpected.Revision >= state.Revision - 1 && unexpected.Actual != "Refusal")
            goals.Add(new("reconsider", Math.Min(100, unexpected.Significance + 18),
                "Understand an unexpected response", "Check what changed before relying on the earlier pattern.",
                [], unexpected.Revision));
        if (history && !publicSetting &&
            Associations(book, state, actor, other).FirstOrDefault(m => !m.Resolved && m.Strength >= 50) is { } reminder)
        {
            bool supportive = reminder.Episode is "support" or "repair" or "gratitude";
            if (supportive || reminder.Episode is "concern" or "breach" or "pressure")
                goals.Add(new(supportive ? "cooperation" : "caution", reminder.Strength,
                    supportive ? "Acknowledge earlier help" : "Check a familiar concern",
                    supportive ? "Invite the other person to explain." : "Check the circumstances before continuing.",
                    [], reminder.Revision));
        }
        // A noticeable change can prompt a question without assigning
        // motive, changing a private score or revealing the cited words.
        if (history && incident == null && !publicSetting &&
            ObservedTraits(book, state, actor, other)
                .Select(key => Perception(book, state, actor, other, key))
                .OfType<ProfilePerception>().Where(p => p.Change > 0 && p.LatestRevision >= state.Revision - 1)
                .MaxBy(p => p.Change) is { } shift)
            goals.Add(new("clarification", shift.Change, "Understand a change in the conversation",
                "Ask what changed before drawing a conclusion.", [], shift.LatestRevision));
        Want("privacy", "Keep information private", "Defer a sensitive answer.",
            motives.Strong("privacy"), publicSetting ? 12 : -16);
        if (publicSetting)
            Want("standing", "Avoid public embarrassment", "Move the conversation out of company.",
                Strongest(profile, "pride", "vanity"), 5);
        Want("authority", "Keep the initiative", "Take the lead with a question.",
            Strongest(profile, "authority", "coerciveness"));
        Want("cooperation", "Keep the other person involved", "Invite them to explain what they need.",
            Strongest(profile, "loyalty", "trust", "kindness", "compassion", "duty"), support == null ? -5 : 6, support);
        Want("influence", "Steer the discussion", "Draw out the other person's position first.",
            motives.Strong("influence"), -5);
        Want("interest", "Protect a personal interest", "Clarify the proposed benefit and cost.",
            motives.Strong("interest"), -10);
        return goals.OrderByDescending(g => g.Priority).DistinctBy(g => g.Kind).Take(3).ToArray();
    }

    private static Inclination? GoalReply(BookEdition book, Reading state, string actor, string target,
        ActiveProfile profile, string words, bool pressure)
    {
        var scene = book.FindScene(state.SceneId)!.At(state);
        if (scene.People.Find(p => p.Id == actor) is not { } person ||
            !SocialInteractions.Recognized(scene, state, person) || DiscreetAddress.Restricted(scene, state, actor))
            return null;
        foreach (var goal in Priorities(book, scene, state, actor, target, profile))
        {
            if (goal.Priority < 60) continue;
            bool earlier = goal.FromRevision < state.Revision;
            SocialDecision? response = goal.Kind switch
            {
                "boundary" when earlier => pressure ? SocialDecision.Decline : SocialDecision.AskForEvidence,
                "caution" when earlier => SocialDecision.Clarify,
                "clarification" when !pressure => SocialDecision.Clarify,
                "reconsider" when !pressure => SocialDecision.Clarify,
                "privacy" or "standing" when KnowledgeHistory.InCompany(scene, state, actor, target) =>
                    SocialDecision.Defer,
                "cooperation" when earlier && !pressure => SocialDecision.Invite,
                "influence" when pressure => SocialDecision.Probe,
                "authority" when pressure => SocialDecision.AskForEvidence,
                "interest" when ProfileIntent.ReadLabel(words).Gain => SocialDecision.Clarify,
                _ => null
            };
            if (response.HasValue)
                return new(response, ReactionFor(book, state, goal, pressure));
        }
        return null;
    }

    internal static ProfileReaction ReactionFor(BookEdition book, Reading state, ProfileObjective goal,
        bool pressure = false) => new("goal", Elapsed(book, state), pressure, goal.Factors)
        { Objective = goal.Kind, EpisodeRevision = goal.FromRevision, Impression = goal.PerceivedContempt };
}
