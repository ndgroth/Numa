namespace Numa.Core;

public static partial class ProfileTimeline
{
    private sealed partial class SocialReview
    {
        private IEnumerable<ConversationBeat> Beats(Scene source, int revision)
        {
            var turn = state.Turns[revision - 1];
            foreach (var conversation in source.World?.Social?.Conversations ?? [])
            {
                if (conversation.ActionId != null && conversation.ActionId != turn.ActionId) continue;
                foreach (var beat in conversation.Beats) yield return beat;
            }
            foreach (var occurrence in state.Events.TakeLast(128))
            {
                if (occurrence.Outcome != EventOutcome.Applied || occurrence.ResolvedRevision != revision ||
                    occurrence.ResolvedMinute != occurrence.DueMinute || occurrence.DueMinute > turn.Minute ||
                    !book.EventsById.TryGetValue(occurrence.RuleId, out var rule) || rule.SiteSceneId != source.Id ||
                    rule.Exchange == null) continue;
                foreach (var beat in rule.Exchange) yield return beat;
            }
        }

        // A listener can form a hypothesis about another person's beliefs
        // or goals. Neither the belief nor its subject's private state is
        // copied into the observer's knowledge.
        private void ReadMinds()
        {
            var seen = new HashSet<(string Actor, string Subject, string? About, string Aspect, string Topic)>();
            foreach (var row in changes.Reverse())
            {
                if (row.Estimate is not { } estimate || row.ActorId == row.SubjectId ||
                    row.SubjectId != estimate.SubjectId || row.Key != estimate.Topic ||
                    !seen.Add((row.ActorId, row.SubjectId, estimate.AboutId, estimate.Aspect, estimate.Topic)) ||
                    At(row.Revision, row.SceneId) is not { } source ||
                    !Recognized(source, row.ActorId, row.SubjectId, row.Revision) ||
                    estimate.AboutId is { } about && about != row.ActorId &&
                        !Recognized(source, row.ActorId, about, row.Revision) ||
                    !CharacterDeliberation.CurrentEstimate(state, row) || !SocialDynamics.Expects(state, row.ActorId, estimate))
                    continue;

                var actor = row.ActorId;
                var subject = row.SubjectId;
                var topic = row.Key;
                bool question = row.QuestionEstimateUntil != null && estimate.Aspect == "suspicion" &&
                    estimate.AboutId == actor && direct.Contains((row.Revision, subject, actor, estimate.Text)) &&
                    estimate.Text.EndsWith('?') && SocialDynamics.Mention(" " + StoryEngine.NormalizeWords(estimate.Text) + " ", topic) >= 0;
                bool attributed = row.Kind == "estimate" && Beats(source, row.Revision).Any(b => b.Verbal &&
                    b.Inference == estimate && b.ToId == actor &&
                    Recognized(source, actor, b.SpeakerId, row.Revision) && Heard(row.Revision, source.Id, b.SpeakerId, actor, b.Text));
                bool delivered = estimate.Aspect == "heard" && estimate.AboutId == null &&
                    (history.Exchanges.Any(t => t.From == actor && t.To == subject && t.Revision == row.Revision &&
                         t.Topic == topic && t.Origin?.Item == estimate.Text) ||
                     memories[row.Revision].Any(m => m.CharacterId == actor && m.SubjectId == subject &&
                         m.Kind == "said-to" && m.Item == estimate.Text &&
                         Heard(row.Revision, row.SceneId, actor, subject, m.Item)));
                if (!question && !attributed && !delivered) continue;
                bool opposed = attributed && estimate.AboutId == null &&
                    estimate.Aspect is "belief" or "knowledge" or "claim" &&
                    KnowledgeHistory.Preferred(state, actor, topic) is { Confidential: false } own &&
                    KnowledgeHistory.Direct(own) && KnowledgeHistory.LearnedMinute(state, own) <= state.Minute &&
                    StatementMeaning.Contradicts(own.Item, estimate.Text, own.PaidDaysPerWeek);
                string judgment = (question, opposed, estimate.Aspect) switch
                {
                    (true, _, _) => "May think I know the answer",
                    (_, true, _) => "Their apparent view conflicts with my observation",
                    (_, _, "heard") => "May remember hearing this",
                    (_, _, "intention") => "May be planning to act",
                    (_, _, "desire") => "May want a particular outcome",
                    (_, _, "suspicion") => "May have doubts",
                    (_, _, "knowledge") => "May already know",
                    (_, _, "claim") => "Has given an account",
                    _ => "May hold a particular belief"
                };
                Minds.Add(new(actor, subject, estimate.AboutId, estimate.Aspect, judgment,
                    question ? "A question reached this listener directly." :
                    delivered ? "The words arrived. Agreement remains unknown." :
                    "An attributed exchange supports this interpretation.",
                    question ? 40 : delivered ? 90 : 60, row.Revision, source.Chapter, opposed ? 75 : null));
            }

            // The very fact that a request is declined is not evidence that
            // the speaker knows a private limitation. Require the precise
            // published claim and an independently supported disclosure.
            foreach (var row in changes.Reverse())
            {
                if (row.Exchange is not { Rule: > 0 } exchange || row.SceneId != site.Id ||
                    site.Exchanges is not { } rules || exchange.Rule > rules.Count ||
                    rules[exchange.Rule - 1] is not { Appraisal: { Capability: { } limit } judgment } rule ||
                    rule.TargetId != row.ActorId || row.SubjectId != site.ViewpointId ||
                    !Recognized(site, row.ActorId, row.SubjectId, row.Revision) ||
                    !exchange.Verified(book, state, row) ||
                    !direct.Any(d => d.Revision == row.Revision && d.From == row.SubjectId && d.To == row.ActorId &&
                        judgment.Claimed(d.Words)) || !limit.Evaluate(book, site, state, row.ActorId).KnownBlocked ||
                    !seen.Add((row.ActorId, row.SubjectId, null, "capability", limit.Key))) continue;
                Minds.Add(new(row.ActorId, row.SubjectId, null, "capability",
                    "Has grounds to question this claimed ability",
                    "A known limitation applies to this particular means.", 85, row.Revision, site.Chapter, 85));
            }

            // Imported dialogue often has no authored inference. A repeated
            // question can show that the other person still seeks an answer,
            // without treating the question as an admission or an answer.
            foreach (var ((actor, other), pair) in history.Encounters)
            {
                if (pair.Contacts.LastOrDefault() is not { Outcome: "Question", Context: { Channel: "opening" } context } last ||
                    state.Revision - last.Revision > 2 || last.Chapter != site.Chapter ||
                    state.Minute - state.Turns[last.Revision - 1].Minute is < 0 or >= FeelingMinutes ||
                    !Recognized(site, actor, other, last.Revision) ||
                    Minds.Any(m => m.ActorId == actor && m.SubjectId == other && m.Revision == last.Revision)) continue;
                if (!pair.Contacts.TakeLast(12).Any(c => c.Revision < last.Revision && c.Context == context)) continue;
                Minds.Add(new(actor, other, actor, "expectation", "May still expect an answer from me",
                    "The same question reached this listener again in comparable circumstances.", 55, last.Revision, last.Chapter));
            }
        }
    }
}
