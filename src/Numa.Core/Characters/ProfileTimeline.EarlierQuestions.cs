namespace Numa.Core;

public static partial class ProfileTimeline
{
    private sealed partial class Evolution
    {
        // Full change projection stays bounded. When a long gap consists
        // mostly of travel, the much smaller direct exchange history can
        // still establish a pending question. Do not copy words into a new
        // save field or restore old emotional deltas and expired forecasts.
        private void EarlierQuestions(BookEdition book, Reading state, Scene here, int first,
            string next, int until)
        {
            if (first < 1 || first != state.Turns.Count - HistoryLimit || state.SocialHistory.Count == 0 ||
                state.CharacterMemories.Count == 0 || state.ExperienceHistory.Count > HistoryLimit) return;
            int floor = Math.Max(1, state.Revision - HistoryLimit * 4 + 1);
            // Do not jump over a missing part of the evidence. A later
            // withdrawal or refusal must always win over an old question.
            if (state.CharacterMemories.Count > HistoryLimit)
                floor = Math.Max(floor, state.CharacterMemories[^HistoryLimit].Revision + 1);
            if (state.SocialHistory.Count > HistoryLimit)
                floor = Math.Max(floor, state.SocialHistory[^HistoryLimit].Revision + 1);
            if (floor > first) return;

            var replies = state.SocialHistory.TakeLast(HistoryLimit).Reverse()
                .Where(e => e.Revision >= floor && e.Revision <= first && e.Kind == "exchange")
                .Where(e => e.Response is "clarifying" or "Ask" or "clarify")
                .Take(32).ToArray();
            if (replies.Length == 0) return;
            var memories = state.CharacterMemories.TakeLast(HistoryLimit).ToArray();
            // Walk backward only through a continuous sequence of complete
            // clarifications. An unverified later delivery blocks the older
            // suffix even if it would otherwise refer to a different topic.
            var pending = memories.Where(m => m.Revision <= first && m.Kind is "heard-from" or "said-to")
                .GroupBy(m => (m.CharacterId, m.SubjectId))
                .ToDictionary(g => g.Key, g => new Queue<int>(g.Select(m => m.Revision).Distinct().OrderDescending()));
            // Validate just the chain of references, once, back to the
            // earliest candidate. No older narrative or actions are evaluated.
            int earliest = replies.Min(e => e.Revision);
            for (int i = first - 1; i >= earliest - 1; i--)
            {
                var t = state.Turns[i];
                if (t.Revision != i + 1 || t.SceneId != next || t.Minute > until ||
                    !scenes.ContainsKey(t.FromSceneId)) { earliest = i + 2; break; }
                next = t.FromSceneId;
                until = t.Minute;
            }
            var byTurn = memories.ToLookup(m => m.Revision);
            foreach (var reply in replies)
            {
                int revision = reply.Revision;
                if (revision < earliest) continue;
                var turn = state.Turns[revision - 1];
                var actor = reply.ActorId;
                var other = reply.SubjectId;
                if (!pending.TryGetValue((actor, other), out var left) || !left.TryPeek(out int a) || a != revision ||
                    !pending.TryGetValue((other, actor), out var right) || !right.TryPeek(out int b) || b != revision ||
                    turn.FromSceneId != turn.SceneId || turn.SceneId != reply.SceneId || turn.Minute != reply.Minute ||
                    turn.ReportedSpeech || turn.Participation != null || turn.Interior != null ||
                    ActionTiming.WasInterrupted(turn) || turn.Attempt?.Result is "failure" or "partial" ||
                    book.FindScene(turn.SceneId) is not { } site || site.Chapter > here.Chapter ||
                    site.HistoryScope != here.HistoryScope || site.ViewpointId != other ||
                    site.People.Find(p => p.Id == actor) is not { CanConverse: true, Masked: false, LocalAddress: false } ||
                    owners.At(actor, other, site.Chapter) != owners.At(actor, other, here.Chapter) ||
                    state.ExperienceHistory.Any(e => e.Kind == "identity" && e.State != "recognized" &&
                        e.Revision <= state.Revision && (e.ActorId == actor && e.SubjectId == other ||
                        e.ActorId == other && e.SubjectId == actor))) continue;
                var receipts = byTurn[revision];
                if (receipts.Any(m => m.Kind == "overheard-speech")) continue;
                var opening = receipts.FirstOrDefault(m => m.Kind == "said-to" && m.CharacterId == other && m.SubjectId == actor);
                var answer = receipts.FirstOrDefault(m => m.Kind == "said-to" && m.CharacterId == actor && m.SubjectId == other);
                if (opening?.Item is not { Length: > 0 and <= 600 } prompt ||
                    answer?.Item is not { Length: > 0 and <= 600 } words || !Spoken(turn, other, prompt) ||
                    !SpokenResponse(reply, actor, words) ||
                    !ExchangeReceipt.DirectDelivery(memories, revision, site.Id, turn.Minute, other, actor, prompt) ||
                    !ExchangeReceipt.DirectDelivery(memories, revision, site.Id, turn.Minute, actor, other, words)) continue;
                var asked = new BehaviorLine(revision, other, actor, prompt, false, false);
                var replied = new BehaviorLine(revision, actor, other, words, true, false);
                if (ReceivedBehavior(asked, null) != "Question" || ReceivedBehavior(replied, null) != "Question" ||
                    ReadExpression(prompt, false, null)?.Kind != null || ReadExpression(words, true, reply.Response)?.Kind != null)
                    continue;
                var at = new Moment(site, turn, Position(site.Chapter,
                    ProfileTimeline.Elapsed(book, state, site, revision, turn.Minute))) { SameViewpoint = true };
                if (!SameScope(at) || Pair(at, actor, other) is not { } forward ||
                    Pair(at, other, actor) is not { } reverse) continue;
                left.Dequeue();
                right.Dequeue();
                forward.Contacts.Insert(0, new(revision, site.Chapter, at.Time,
                    SpokenContext(asked, null, at, "Question"), "Question", 40));
                reverse.Contacts.Insert(0, new(revision, site.Chapter, at.Time,
                    SpokenContext(replied, asked, at, "Question"), "Question", 40));
            }
        }
    }
}
