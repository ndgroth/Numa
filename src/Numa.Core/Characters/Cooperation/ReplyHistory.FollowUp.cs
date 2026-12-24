using System.Text.Json.Serialization;

namespace Numa.Core;

internal sealed record ReplyFollowUp(SocialChange Cause, string OtherId, string Kind, Agreement? Agreement);

public sealed partial class StoryAction
{
    [JsonIgnore] internal ReplyFollowUp? ReplyFollowUp { get; init; }
    [JsonIgnore] public bool IsReplyFollowUp => ReplyFollowUp != null;
    [JsonIgnore] public string? ReplyRecipientId => ReplyFollowUp?.OtherId ?? Interaction?.Target;
    [JsonIgnore] public int? ReplyAgreementOrigin => ReplyFollowUp?.Agreement?.Origin;
}

internal static partial class ReplyHistory
{
    internal const string Prefix = "reply-followup.";
    internal const int SpokenFormat = 22;
    private sealed record Encounter(SocialChange Cause, ScenePerson Other, CharacterMemory Memory, bool Listener, Agreement? Offer);

    // Order pending decisions by their deadline. Keep manuscript order (most
    // recent first) for ties, and put simple recollections after consequences.
    private static IEnumerable<Encounter> Meetings(BookEdition book, Scene scene, Reading state) =>
        SharedLines(book, scene, state)
            .OrderBy(m => m.Offer != null ? 0 : m.Cause.Response == "remember" ? 2 : 1)
            .ThenBy(m => m.Offer?.Deadline ?? int.MaxValue);

    private static bool MatchesTurn(Reading state, SocialChange item, Scene earlier, DialogueReturn source)
    {
        if (item.Revision <= 0 || earlier.ViewpointId != item.SubjectId ||
            earlier.Speech is not [var opening] || opening.CharacterId != item.ActorId ||
            source.Consequences is not { } effects || earlier.Actions.Find(a => a.Id == item.Key) is not { } selected)
            return false;
        var effect = earlier.Actions[0].Id == item.Key ? effects.Original : effects.Alternative;
        // A second offer can fail negotiation and be recorded only as speech.
        if (effect == "unheard" || effect != item.Response && !(effect == "offer" && item.Response == "remember"))
            return false;
        var offset = state.Revision - state.Turns.Count;
        if (item.Revision <= offset) return state.Facts.Contains(item.Key);
        var turn = state.Turns[item.Revision - offset - 1];
        return turn.Revision == item.Revision && turn.Minute == item.Minute && turn.FromSceneId == earlier.Id &&
            turn.SceneId == source.SourceId && turn.ActionId == item.Key && turn.Passage == selected.Passage;
    }

    // Both people must still remember the very same utterance. Do not recover
    // words by looking up unchosen actions in the edition.
    private static IEnumerable<Encounter> SharedLines(BookEdition book, Scene scene, Reading state)
    {
        if (book.FormatVersion < SpokenFormat || state.SocialHistory.Count == 0 || !ReaderIntentions.Available(scene, state) ||
            scene.ReplyReturn != null || state.SceneId != scene.Id || scene.People.Count == 0 ||
            CharacterReality.Interrupted(state)) yield break;
        var viewer = scene.ViewpointId;
        var handled = new HashSet<string>();
        var seen = new HashSet<(string Other, string? Effect, bool Listener)>();
        var agreements = new Dictionary<int, SocialChange>();
        var countered = new HashSet<int>();
        int? entry = null;
        var index = state.CharacterMemories.Count - 1;
        // Use the ordered receipts directly. Unrelated conversations must not
        // expire an unanswered offer or an old injury in a long book.
        for (int position = state.SocialHistory.Count - 1; position >= 0 && index >= 0; position--)
        {
            var item = state.SocialHistory[position];
            if (item.Revision > state.Revision || item.Minute > state.Minute) continue;
            if (item.Promise is { } updated) agreements.TryAdd(updated.Origin, item);
            if (item.Kind == "reply-followup")
            {
                // A challenge leaves the other person free to apologize. An accepted
                // offer becomes a commitment only when the two people meet again.
                if (item.Response != "accept" && !(item.Response == "challenge" && item.ActorId == viewer))
                    handled.Add(item.Key);
                continue;
            }
            if (item.ActorId != viewer && item.SubjectId != viewer) continue;
            if (item.Kind == "agreement" && item.Promise is { Status: "countered" } counter)
            {
                if (!countered.Add(counter.Origin)) continue;
                entry ??= state.Turns.FindLast(t => t.SceneId == scene.Id && t.FromSceneId != scene.Id)?.Revision ?? 0;
                while (index >= 0 && state.CharacterMemories[index].Revision > item.Revision) index--;
                if (CounterMeeting(book, scene, state, item, counter, agreements, index, entry.Value, position) is { } meeting)
                    yield return meeting;
                continue;
            }
            Turn? conversation = null;
            Agreement? offer = null;
            string? chosen = null;
            if (item.Kind == "agreement" &&
                item.Promise is { Status: "offered" or "claimed", MessageId: null, DelegatedBy: null } spokenOffer)
            {
                // Ordinary speech records the debtor first. The shared-line
                // checks below take the listener first, as in an authored reply.
                var turn = state.Turns.Count - (state.Revision - item.Revision) - 1;
                if (turn < 0 || state.Turns[turn] is not { ActionId: "speak-to-character" } said ||
                    said.Revision != item.Revision || said.Minute != item.Minute || said.FromSceneId != item.SceneId ||
                    said.SceneId != item.SceneId || book.FindScene(item.SceneId)?.ViewpointId != spokenOffer.Debtor) continue;
                conversation = said;
                if (spokenOffer.Status == "claimed")
                {
                    // A claim is evidence of what was said, never proof of completion.
                    // Only the creditor may challenge it or release the debtor.
                    if (viewer != spokenOffer.Creditor || agreements[spokenOffer.Origin].Promise is not
                        { Status: "claimed" or "disputed" } current || current.Creditor != viewer ||
                        current.Debtor != spokenOffer.Debtor || current.Terms != spokenOffer.Terms ||
                        current.Deadline != spokenOffer.Deadline || !Negotiations.Actionable(state,current) ||
                        !ReadingReview.VisibleTerms(book, scene, state, current) ||
                        agreements.Values.Any(s => s.Promise is { Status: "offered" or "countered" } next &&
                            next.Replaces == current.Origin)) continue;
                    offer = current;
                    item = item with { ActorId = viewer, SubjectId = current.Debtor, Response = "claim",
                        Key = AgreementKey(current.Status, current, position, current.Debtor, null) };
                }
                else
                {
                    if (spokenOffer.Created != item.Revision || spokenOffer.Proposer != spokenOffer.Debtor) continue;
                    item = item with { ActorId = spokenOffer.Creditor, SubjectId = spokenOffer.Debtor, Response = "offer" };
                }
            }
            else
            {
                if (item.Kind != "source-reply" || book.FormatVersion < ReplyConsequences.Format ||
                    book.FindScene(item.SceneId) is not { ReplyReturn: { } source } earlier ||
                    earlier.Chapter > scene.Chapter || earlier.Chapter == scene.Chapter &&
                    (scene.SourceEntryOffset == null || scene.SourceEntryOffset < source.End) ||
                    !MatchesTurn(state, item, earlier, source)) continue;
                chosen = earlier.Actions.Find(a => a.Id == item.Key)!.Passage[1..^1].Trim();
            }
            var listener = item.ActorId == viewer;
            var id = listener ? item.SubjectId : item.ActorId;
            if (handled.Contains(item.Key) || seen.Contains((id, item.Response, listener)) ||
                scene.People.Find(p => p.Id == id) is not { } other || !Recognized(scene, state, id)) continue;

            if (item.Response == "offer")
            {
                // Record writes the offer immediately before its source receipt.
                // Later receipts for that origin supersede these original terms.
                int issued = conversation == null ? position - 1 : position;
                if (issued < 0 || state.SocialHistory[issued].Promise is not { Status: "offered" } original) continue;
                var latest = agreements.GetValueOrDefault(original.Origin, state.SocialHistory[issued]);
                entry ??= state.Turns.FindLast(t => t.SceneId == scene.Id && t.FromSceneId != scene.Id)?.Revision ?? 0;
                if (countered.Contains(original.Origin) || latest.Promise is not { Status: "offered" or "accepted" } current ||
                    current.Status == "accepted" && (latest.Revision >= entry || agreements.Values.Any(s =>
                        s.Promise is { Status: "offered" or "countered" } next && next.Replaces == original.Origin)) ||
                    (offer = Negotiations.ReplyAgreement(state, item, current.Status)) == null ||
                    offer.Origin != original.Origin || offer.Terms != original.Terms || offer.Deadline != original.Deadline) continue;
            }

            var memories = state.CharacterMemories;
            while (index >= 0 && memories[index].Revision > item.Revision) index--;
            CharacterMemory? spoken = null, received = null;
            for (var i = index; i >= 0 && memories[i].Revision == item.Revision; i--)
            {
                var m = memories[i];
                if (m.SceneId != item.SceneId || m.Confidential || m.ReportedBy != null || !ReadingConcepts.Remembered(state, m)) continue;
                if (conversation == null
                    ? m.TriggerActionId != item.Key || m.ReceivedAt != item.Minute || m.ObservedAt != item.Minute
                    : m.TriggerActionId != null || m.ReceivedAt > item.Minute || m.ObservedAt > item.Minute) continue;
                if (m.CharacterId == item.ActorId && m.SubjectId == item.SubjectId && m.Kind == "heard-from") received = m;
                if (m.CharacterId == item.SubjectId && m.SubjectId == item.ActorId && m.Kind == "said-to") spoken = m;
            }
            if (received == null || spoken == null || received.Item != spoken.Item || received.Language != spoken.Language) continue;
            if (conversation == null ? chosen != spoken.Item :
                !conversation.Passage.StartsWith($"“{spoken.Item}”", StringComparison.Ordinal) ||
                !(item.Response == "claim" ? Negotiations.CompletionClaim(StoryEngine.NormalizeWords(spoken.Item)) :
                    Negotiations.IsReplyOffer(spoken.Item, book.Calendar))) continue;
            var memory = listener ? received : spoken;
            if (!PassageSafety.Allows(book, scene, state, KnowledgeHistory.Describe(state, memory))) continue;
            seen.Add((id, item.Response, listener));
            yield return new(item, other, memory, listener, offer);
        }
    }

    internal static IEnumerable<string> Visible(BookEdition book, Scene scene, Reading state)
    {
        foreach (var meeting in Meetings(book, scene, state).Take(2))
            yield return KnowledgeHistory.Describe(state, meeting.Memory);
    }

    internal static void Append(BookEdition book, Scene scene, Reading state, List<StoryAction> available)
    {
        foreach (var meeting in Meetings(book, scene, state))
        {
            var (cause, other, _, listener, pending) = meeting;
            if (!other.CanConverse || !CharacterDialogue.TryLanguage(scene, scene.ViewpointId, other.Id, out var language) ||
                scene.People.Any(p => p.Id != other.Id && StoryEngine.NormalizeWords(p.Name) == StoryEngine.NormalizeWords(other.Name))) continue;
            var attitude = SocialDynamics.Attitude(state, cause.ActorId, cause.SubjectId);
            if (cause.Response == "support" && listener && attitude.Trust > 0 &&
                Negotiations.Willing(state, scene.ViewpointId, other.Id))
            {
                Add("reciprocate", $"Offer to help {other.Name} in return", "You stood by me. What can I do for you?");
                Add("thank", $"Thank {other.Name} for standing by you", "Thank you for standing by me.");
            }
            if (cause.Response == "rebuff" && listener && attitude.Resentment > 0)
                Add("challenge", $"Challenge {other.Name} for brushing you aside", "You brushed me aside. I want you to hear me out.");
            if (cause.Response == "rebuff" && !listener && attitude.Resentment > 0)
                Add("apologize", $"Apologize to {other.Name} for brushing them aside", "I was too quick to dismiss you. I’m sorry.");
            if (pending is { Status: "accepted" or "claimed" or "disputed" } duty)
            {
                if (listener && duty.Status == "claimed")
                    Add("dispute", $"Dispute {other.Name}'s claim about the promise to {duty.Terms}", "I dispute that.");
                if (listener)
                    Add("release", $"Release {other.Name} from the promise to {duty.Terms}", "I release you from the promise.");
                else
                    Add("admit", $"Tell {other.Name} you cannot keep your promise to {duty.Terms}", "I cannot keep my promise.");
            }
            else if (pending is { Status: "countered" } counter)
            {
                var who = counter.Debtor == scene.ViewpointId ? "you" : other.Name;
                var when = counter.Deadline is int due ? $" by minute {due}" : "";
                var terms = $"{who} would {counter.Terms}{when}";
                if (!listener)
                    Add("withdraw", $"Withdraw your counteroffer to {other.Name} ({terms})", "I withdraw my offer.");
                else
                {
                    if (Negotiations.Willing(state, scene.ViewpointId, other.Id))
                        Add("accept", $"Accept {other.Name}’s counteroffer ({terms})", "I accept.");
                    Add("decline", $"Decline {other.Name}’s counteroffer ({terms})", "I decline.");
                }
            }
            else if (!listener && pending is { } proposed)
                Add("withdraw", $"Withdraw your offer to {proposed.Terms} for {other.Name}", "I withdraw my offer.");
            else if (pending is { } offer)
            {
                if (Negotiations.Willing(state, scene.ViewpointId, other.Id))
                    Add("accept", $"Accept {other.Name}’s offer to {offer.Terms}", "I accept.");
                Add("decline", $"Decline {other.Name}’s offer", "I decline.");
            }

            void Add(string kind, string label, string words)
            {
                var id = Prefix + cause.Key + "." + kind;
                var quote = $"“{words}”";
                if (available.Any(a => a.Id == id || string.Equals(a.Label, label, StringComparison.OrdinalIgnoreCase)) ||
                    !Attention.Full(scene, state, scene.ViewpointId, other.Id, language, words, "say", null,
                        state.Revision + 1, [], namedListener: true) ||
                    !PassageSafety.Allows(book, scene, state, label) || !PassageSafety.Allows(book, scene, state, quote)) return;
                available.Add(new StoryAction { Id = id, Label = label, Passage = quote, To = scene.Id,
                    Speech = [new(0, quote.Length, scene.ViewpointId)], ReplyFollowUp = new(cause, other.Id, kind, pending) });
            }
        }
    }

    private static Reading Respond(BookEdition book, Scene scene, Reading state, StoryAction action, ReplyFollowUp follow)
    {
        var (cause, other, kind, offer) = follow;
        var speaker = scene.ViewpointId;
        state = Deliver(scene, state, speaker, other, action.Passage, action.Id, out var heard);
        if (!heard) throw new InvalidOperationException("The listener can no longer hear this response.");
        var prior = SocialDynamics.Attitude(state, other, speaker);
        SocialAttitude? after = null;
        if (kind == "reciprocate") after = SocialDynamics.Adjust(prior, trust: 1, loyalty: 1);
        if (kind == "apologize") after = SocialDynamics.Adjust(prior, resentment: -1, suspicion: -1);
        var expected = kind switch
        {
            "accept" => "accepted", "decline" => "declined", "withdraw" => "withdrawn",
            "release" => "released", "admit" => "broken", "dispute" => "disputed", _ => null
        };
        if (expected != null)
        {
            if (offer == null || !Negotiations.CurrentReply(state, offer))
                throw new InvalidOperationException("The terms of that agreement have changed.");
            int previous = state.SocialHistory.Count;
            state = Negotiations.Hear(book, scene, state, speaker, other, action.Passage[1..^1]);
            // A breach also appends a reaction after the settlement itself.
            if (!state.SocialHistory.Skip(previous).Any(s => s.Promise is { } settled &&
                settled.Origin == offer.Origin && settled.Status == expected))
                throw new InvalidOperationException("This agreement could not be resolved.");
        }
        var receipt = new SocialChange(state.Revision, scene.Id, cause.Key, other, speaker, "reply-followup")
            { Response = kind, Minute = state.Minute, Attitude = after };
        return state with { SocialHistory = [.. state.SocialHistory, receipt] };
    }
}
