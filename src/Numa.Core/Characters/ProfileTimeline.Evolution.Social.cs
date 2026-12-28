namespace Numa.Core;

public static partial class ProfileTimeline
{
    private sealed partial class Evolution
    {
        private void Relationships(BookEdition book, Reading state, Dictionary<int, Moment> actual)
        {
            var history = new Dictionary<(string, string, ProfileOwners), int>();
            foreach (var identity in state.ExperienceHistory.TakeLast(HistoryLimit))
            {
                if (identity.Kind != "identity" || identity.SubjectId == null ||
                    identity.Revision > state.Revision || identity.Minute > state.Minute) continue;
                var pair = (identity.ActorId, identity.SubjectId, owners.At(identity.ActorId, identity.SubjectId,
                    scenes.GetValueOrDefault(identity.SceneId)?.Chapter ?? chapter));
                if (identity.State != "recognized") history[pair] = int.MaxValue;
                else if (history.GetValueOrDefault(pair) == int.MaxValue) history[pair] = identity.Revision;
            }
            bool Identified(Moment at, string first, string second)
            {
                bool Present(string id) => at.Scene.ViewpointId == id || at.Scene.People.Exists(p => p.Id == id && !p.Masked);
                return first != second && Present(first) && Present(second) &&
                    history.GetValueOrDefault((first, second, owners.At(first, second, at.Scene.Chapter))) < at.Turn.Revision &&
                    history.GetValueOrDefault((second, first, owners.At(second, first, at.Scene.Chapter))) < at.Turn.Revision;
            }
            bool Recognized(Moment at, string other) => Identified(at, at.Scene.ViewpointId, other);
            ParticipationLimits(actual, Identified);

            var memories = state.CharacterMemories.TakeLast(HistoryLimit)
                .Where(m => m.ReportedBy == null && !m.ReportedSpeech && !m.Confidential && !Attention.Partial(m) &&
                    (m.ConceptOrigin == null || ReadingConcepts.Remembered(state, m)) &&
                    actual.TryGetValue(m.Revision, out var at) && at.Scene.Id == m.SceneId &&
                    !(m.ReceivedAt > at.Turn.Minute || m.ObservedAt > at.Turn.Minute))
                .ToArray();
            var heard = memories.Where(m => m.Kind == "heard-from")
                .Select(m => (m.Revision, m.SubjectId, m.CharacterId, m.Item, m.Language)).ToHashSet();
            var deliveries = new HashSet<(int Revision, string Speaker, string Listener)>();
            var questions = Changes.Where(p => p.Key.Trait == "curiosity")
                .SelectMany(p => p.Value.Select(change => change.Revision)).ToHashSet();
            foreach (var m in memories)
            {
                var at = actual[m.Revision];
                var speaker = at.Scene.ViewpointId;
                var listener = m.SubjectId;
                if (m.Kind == "emotional-encounter" && m.SubjectId == speaker && m.TriggerActionId == at.Turn.ActionId &&
                    Recognized(at, m.CharacterId) && at.Turn.Participation == null &&
                    at.Scene.Actions.Find(a => a.Id == m.TriggerActionId) is { EmotionalEffect: { } feeling } action &&
                    feeling.CharacterId == m.CharacterId && feeling.Memory == m.Item && feeling.Emotion == m.Emotion &&
                    PersonalSignal.Performed(at.Scene, action, at.Turn))
                    Feeling(at, m.CharacterId, feeling.Emotion);
                if (m.Kind != "said-to" || m.CharacterId != speaker || at.Turn.ReportedSpeech ||
                    at.Turn.Participation != null || !Recognized(at, listener) ||
                    !heard.Contains((m.Revision, speaker, listener, m.Item, m.Language)) ||
                    !Spoken(at.Turn, speaker, m.Item) || !deliveries.Add((m.Revision, speaker, listener))) continue;
                Conversation(at, speaker, listener, m.Item, questions);
            }
            RememberEncounters(book, state, actual, memories, deliveries, Identified);
            RecordPredictiveChannels(actual, memories);
            WitnessedEvents(book, state, actual, memories, Identified);
            SensoryReminders(book, state, actual, memories, Identified);
            Agreements(state, actual, deliveries, Identified);
            ReconsiderAccounts(state, actual, Identified);
            Conduct(book, state, actual, memories, Identified);

            // A repair needs both the recorded incident and its actual
            // acknowledgement. Merely saying sorry cannot settle it.
            var incidents = new HashSet<(int, string, string, ProfileOwners)>();
            var incidentWitnesses = memories.Where(m => m.Kind is "noticed-attempt" or "witnessed-attempt")
                .ToLookup(m => m.Revision, m => m.CharacterId);
            foreach (var m in memories)
            {
                var at = actual[m.Revision];
                if (at.Scene.ViewpointId != m.SubjectId || !Recognized(at, m.CharacterId) ||
                    at.Turn.Participation != null || at.Turn.Interior != null || at.Turn.ReportedSpeech) continue;
                var owner = owners.At(m.CharacterId, m.SubjectId, at.Scene.Chapter);
                if (m.Kind is "noticed-attempt" or "witnessed-attempt" &&
                    incidents.Add((m.Revision, m.CharacterId, m.SubjectId, owner)))
                {
                    Add(at, m.CharacterId, m.SubjectId, "respect", -4, 35, "Noticed an attempt to take a guarded item.");
                    Incident(at, m.CharacterId, m.SubjectId, incidentWitnesses[m.Revision], Identified);
                    // A bystander can remember what happened without having
                    // their own possessions or trust put at stake.
                    if (m.Kind == "noticed-attempt" && at.Scene.People.Find(p => p.Id == m.CharacterId) is
                        { NoticesPickup: true } itemOwner && at.Turn.Passage == itemOwner.PickupReaction &&
                        itemOwner.GuardedItems.Contains(m.Item, StringComparer.OrdinalIgnoreCase))
                    {
                        var ownerHistory = Pair(at, m.CharacterId, m.SubjectId);
                        ownerHistory?.Note(at, IncidentKind.Breach);
                        if (ownerHistory != null && at.Scene.Possessions.Where(p => p.HolderId == m.CharacterId &&
                            p.Name.Equals(m.Item, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray() is [var item])
                            ownerHistory.Objects[m.Revision] = item.Id;
                    }
                }
                if (m.Kind != "accepted-apology" || m.RepairedAttemptRevision is not int earlier ||
                    earlier >= m.Revision || !incidents.Remove((earlier, m.CharacterId, m.SubjectId, owner))) continue;
                Add(at, m.CharacterId, m.SubjectId, "respect", 2, 50, "Acknowledged a repair after the incident.");
                Add(at, m.CharacterId, m.SubjectId, "forgiveness", 5, 65, "Acknowledged an apology for an earlier incident.");
                Add(at, m.SubjectId, m.CharacterId, "respect", 3, 60, "Made a repair after an incident.");
                Repair(at, m.CharacterId, m.SubjectId, earlier);
                Pair(at, m.CharacterId, m.SubjectId)?.Note(at, IncidentKind.Repair, earlier);
            }

            // The ledger already records trust, suspicion, loyalty and
            // resentment. Never apply an additional speech penalty to them.
            var previous = new Dictionary<(string, string), SocialAttitude?>();
            var balances = new Dictionary<Track, int>();
            var witnesses = memories.Select(m => (m.Revision, m.CharacterId, m.SubjectId)).ToHashSet();
            foreach (var change in state.SocialHistory.TakeLast(HistoryLimit))
            {
                if (change.Attitude is not { } after) continue;
                var pair = (change.ActorId, change.SubjectId);
                bool dated = owners.At(change.ActorId, change.SubjectId, chapter) != default;
                bool seen = previous.TryGetValue(pair, out var before);
                // Never seed a new holder with an unknown cumulative total.
                // A missing receipt breaks the chain until a verified reading.
                if (dated) previous[pair] = null;
                if (!actual.TryGetValue(change.Revision, out var at) ||
                    change.SceneId != at.Scene.Id || change.Minute != at.Turn.Minute ||
                    at.Scene.ViewpointId != change.SubjectId || !Recognized(at, change.ActorId)) continue;
                if (change.Kind == "exchange" && !deliveries.Contains((change.Revision, change.SubjectId, change.ActorId)))
                    continue;
                if (change.Kind == "reaction" && change.EvidenceSource != null &&
                    (at.Turn.ActionId != change.Key ||
                     !witnesses.Contains((change.Revision, change.ActorId, change.SubjectId)))) continue;
                previous[pair] = after;
                if (dated && before == null && (seen || state.SocialHistory.Count > HistoryLimit)) continue;
                before ??= new();
                var scope = owners.At(change.ActorId, change.SubjectId, at.Scene.Chapter);
                Update("trust", before.Trust, after.Trust, 5, 50);
                Update("loyalty", before.Loyalty, after.Loyalty);
                Update("suspicion", before.Suspicion, after.Suspicion);
                Update("resentment", before.Resentment, after.Resentment);

                void Update(string trait, int old, int value, int scale = 10, int origin = 0)
                {
                    if (value == old) return;
                    int delta = value - old;
                    // The script ledger is cumulative under the published role ID.
                    // Only this encounter's delta belongs to its current holder.
                    if (scope != default)
                    {
                        var key = new Track(change.ActorId, change.SubjectId, trait, scope);
                        value = balances.GetValueOrDefault(key) + delta;
                        balances[key] = value;
                    }
                    Add(at, change.ActorId, change.SubjectId, trait,
                        delta * scale, origin + value * scale, "Relationship changed after the encounter.");
                }
            }
        }

        private void Feeling(Moment at, string actor, string label)
        {
            // Only a private reaction actually authored for this participant
            // changes their feelings. Threats alone cannot establish fear.
            string emotion = StoryEngine.NormalizeWords(label);
            string? trait = emotion switch
            {
                "anger" or "angry" or "furious" or "enraged" => "anger",
                "afraid" or "fear" or "frightened" or "scared" or "terrified" => "fear",
                "anxiety" or "anxious" or "worried" or "uneasy" or "nervous" => "anxiety",
                "remorse" or "remorseful" => "remorse",
                _ => null
            };
            if (trait != null) React(at, actor, trait);
            if (emotion is "relieved" or "relief") Ease(at, actor);
            if (emotion is "betrayed" or "betrayal" or "relieved" or "relief")
            {
                var other = at.Scene.ViewpointId;
                var pair = Pair(at, actor, other);
                if (emotion is "betrayed" or "betrayal")
                {
                    pair?.Remember(at, "breach", "A personal expectation was broken.",
                        "A reason to be more cautious about relying on this person.", 75, [actor]);
                    pair?.Note(at, IncidentKind.Betrayal);
                }
                else pair?.Note(at, IncidentKind.Relief);
            }
        }

        private static bool Spoken(Turn turn, string speaker, string words)
        {
            if (words.Length is < 1 or > 600 || turn.Speech == null) return false;
            foreach (var span in turn.Speech)
            {
                if (span.CharacterId != speaker || span.Length != words.Length + 2 ||
                    span.Start < 0 || span.Start > turn.Passage.Length - span.Length) continue;
                var text = turn.Passage.Substring(span.Start, span.Length);
                if (SpeechAttribution.IsQuotedLine(text) && text.AsSpan(1, words.Length).SequenceEqual(words)) return true;
            }
            return false;
        }

        private void Conversation(Moment at, string speaker, string listener, string words, HashSet<int> questions)
        {
            var act = SpeechAppraisal.Interpret(words);
            if (act?.Framing == "leverage")
            {
                Add(at, speaker, listener, "manipulation", 5, 65, "Used personal leverage in a request.");
                Add(at, speaker, listener, "respect", -3, 35, "Applied pressure to the listener.");
            }
            else if (act?.Act is "threat" or "pressure")
            {
                Add(at, speaker, listener, "coerciveness", 6, 75, "Applied pressure in a direct exchange.");
                Add(at, listener, speaker, "respect", -4, 35, "Faced pressure from this speaker.");
            }
            else if (act?.Act == "insult")
            {
                Add(at, speaker, listener, "respect", -5, 25, "Insulted the listener.");
                Add(at, speaker, null, "selfControl", -2, 35, "Used a direct insult.");
            }
            else if (act?.Act is "withdrawal" or "apology")
            {
                Add(at, speaker, listener, "respect", 3, 60, "Withdrew a request or offered an apology.");
                Add(at, speaker, null, "selfControl", 2, 55, "Stepped back in an exchange.");
            }
            else if (StoryEngine.NormalizeWords(words) is "thank you" or "thanks" or "merci")
                Add(at, speaker, listener, "gratitude", 3, 60, "Thanked this listener.");
            else if (act == null && words.EndsWith('?') && questions.Add(at.Turn.Revision))
                Add(at, speaker, null, "curiosity", 2, 55, "Asked a direct question.");
        }
    }
}
