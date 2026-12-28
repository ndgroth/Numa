namespace Numa.Core;

public sealed record ProfileOpportunity(int Revision, int Chapter, string ActorId, string TargetId,
    int OriginRevision, int OriginChapter, string Kind, string Status, string Reason);

public static partial class ProfileTimeline
{
    // Explain the current decision and the receipts that actually exist.
    // Re-evaluating a past visit with today's roster would invent a blocker.
    public static IReadOnlyList<ProfileOpportunity> Opportunities(BookEdition book, Reading state,
        string actorId, string? targetId = null)
    {
        if (!CanRecall(book, state, actorId, targetId, out var scene) || state.Turns.Count != state.Revision ||
            !Enabled(book, state) || ReaderIntentions.Freedom(state) != NarrativeFreedom.Free) return [];
        var plans = Intentions(book, state, actorId, targetId);
        var completed = DeliveredInitiatives(state, actorId);
        var events = new List<ProfileOpportunity>();
        var here = scene.At(state);
        foreach (var plan in plans)
        {
            void Record(int revision, int chapter, string status, string reason) =>
                events.Add(new(revision, chapter, actorId, plan.TargetId, plan.OriginRevision, plan.Chapter,
                    plan.Kind, status, reason));
            if (plan.OriginRevision < state.Revision)
                Record(plan.OriginRevision, plan.Chapter, "waiting", plan.Motivation);
            if (completed.TryGetValue((plan.TargetId, plan.OriginRevision), out var reply) &&
                book.FindScene(reply.SceneId) is { } site && site.HistoryScope == scene.HistoryScope)
            {
                bool started = reply.Response == "initiative";
                Record(reply.Revision, site.Chapter, started ? "delivered" : "responded",
                    started ? "The character spoke first. Both parties recorded the same line." :
                        "The speaker returned to the earlier question and received a reply.");
                continue;
            }
            if (plan.Status == "fulfilled") continue;
            string result = plan.Status switch
            {
                "expired" => "expired",
                "abandoned" => "closed",
                "ready" => "ready",
                _ when plan.Kind == "respect" || plan.TargetId == here.ViewpointId &&
                    SocialInteractions.IntentionBlock(book, here, state, actorId) != null => "blocked",
                _ => "waiting"
            };
            string reason = plan.Explanation;
            if (result == "ready" && state.Turns.LastOrDefault() is { } last)
            {
                if (PovChoices.ChapterOpening(book, here) != null)
                    reason = "The linked passage stays intact. A later private exchange can resume this subject.";
                else if (SocialDynamics.Transcript(state) != null)
                    reason = "Another exchange already took this turn. The plan is still open.";
                else if (last.FromSceneId == last.SceneId)
                    reason = "The channel is open. The next eligible pause can give the character a turn.";
            }
            Record(state.Revision, here.Chapter, result, reason);
        }
        return events.OrderByDescending(e => e.Revision).ThenByDescending(e => e.OriginRevision).Take(32).ToArray();
    }
}
