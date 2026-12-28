namespace Numa.Core;

// The inspector identifies a successful delivery, never its private wording.
// A question with no answer proves contact, not agreement or a relationship.
public sealed record ProfileTransmission(string SenderId, string RecipientId, int Revision, int Chapter,
    string Kind, string Status, string Reason, string Topic);

public static partial class ProfileTimeline
{
    // Both alternatives are already authored, affordable and reachable.
    // Use this actor's own relationship only. No preference on an unknown
    // comparison or a conflict with a refusal.
    internal static bool PrefersContact(BookEdition book, Reading state, string actor, string first, string second)
    {
        if (!UsesBaseline(state, actor, first) || !UsesBaseline(state, actor, second) ||
            Intentions(book, state, actor, second).Any(p => p.Status == "pending" &&
                p.Kind is "limit" or "respect" or "verify")) return false;
        var preferred = Direct(book, state, actor, second);
        var original = Direct(book, state, actor, first);
        if (preferred.Directed("suspicion") >= 65 || preferred.Directed("resentment") >= 65) return false;
        int? trust = preferred.Directed("trust"), other = original.Directed("trust");
        if (trust >= 65 && trust - other >= 15) return true;
        // A reliable distinction in this actor's own evidence can settle
        // a remaining tie. Unknown trust on only one side cannot help.
        if (trust != other || trust <= 35) return false;
        var candidate = SocialInfluence(book, state, actor, second);
        if (candidate.Doubt >= 65 || candidate.Reputation is not >= 65) return false;
        var prior = SocialInfluence(book, state, actor, first);
        return prior.Reputation <= 35;
    }

    private sealed record PeerExchange(string From, string To, int Revision, int Chapter, int Minute,
        string Topic, string Kind, CharacterMemory? Origin, CharacterMemory? Received);

    private sealed partial class Evolution
    {
        internal readonly List<PeerExchange> Exchanges = [];

        // A scheduled exchange may have happened somewhere other than the
        // reader's location, or part way through a single long action.
        private void PeerExchanges(BookEdition book, Reading state, Dictionary<int, Moment> actual)
        {
            if (state.Events.Count == 0 || state.SocialHistory.Count == 0 ||
                !state.SocialHistory.TakeLast(HistoryLimit).Any(c => c.Kind is "relay" or "consultation")) return;
            var social = state.SocialHistory.TakeLast(HistoryLimit)
                .Where(c => c.Kind is "relay" or "consultation").ToLookup(c => (c.Revision, c.SceneId, c.Minute));
            var evidence = state.CharacterMemories.TakeLast(HistoryLimit)
                .Where(m => !m.Confidential && !m.ReportedSpeech && !Attention.Partial(m) &&
                    m.Revision <= state.Revision && KnowledgeHistory.LearnedMinute(state, m) <= state.Minute &&
                    ReadingConcepts.Remembered(state, m)).ToArray();
            var words = evidence.Where(m => m.Kind is "said-to" or "heard-from" && m.ReportedBy == null)
                .ToLookup(m => (m.Revision, m.SceneId, m.ObservedAt));
            var records = evidence.Where(CharacterRecall.IsAccount)
                .ToLookup(m => (m.CharacterId, m.Topic));
            var seen = new HashSet<(int Revision, int Minute, string Site, string Actor, string Other, string Topic)>();
            foreach (var e in state.Events.TakeLast(HistoryLimit))
            {
                if (e is not { Outcome: EventOutcome.Applied, ResolvedRevision: int revision, ResolvedMinute: int minute } ||
                    e.DueMinute != minute || e.CauseRevision > revision || e.CauseMinute > minute ||
                    !actual.TryGetValue(revision, out var at) || minute > at.Turn.Minute ||
                    revision > 1 && state.Turns[revision - 2].Minute > minute ||
                    !book.EventsById.TryGetValue(e.RuleId, out var rule) || rule.Initiative is not { } initiative ||
                    initiative.Relay == null && initiative.Inquiry?.SourceId == null ||
                    book.FindScene(rule.SiteSceneId) is not { } site || site.HistoryScope != at.Scene.HistoryScope)
                    continue;
                string actor = rule.ActorId;
                string other = initiative.Relay?.ToId ?? initiative.Inquiry!.SourceId!;
                string topic = initiative.Inquiry?.Topic ?? rule.Topic!;
                bool Participant(string id, string partner) =>
                    id != site.ViewpointId && site.People.Exists(p => p.Id == id && p.CanConverse && !p.Masked) &&
                    CharacterReality.Identity(state, id, partner) is not { State: not "recognized" } &&
                    owners.At(id, partner, site.Chapter) == owners.At(id, partner, chapter) &&
                    owners.At(id, partner, at.Scene.Chapter) == owners.At(id, partner, chapter);
                if (!Participant(actor, other) || !Participant(other, actor) ||
                    !seen.Add((revision, minute, site.Id, actor, other, topic))) continue;

                var receipts = social[(revision, site.Id, minute)].Where(c => c.ActorId == actor &&
                    c.SubjectId == other && c.Key == topic).Take(2).ToArray();
                if (receipts is not [var receipt]) continue;
                var lines = words[(revision, site.Id, minute)];
                bool Delivered(string speaker, string listener, string text) =>
                    lines.Any(s => s.Kind == "said-to" && s.CharacterId == speaker && s.SubjectId == listener &&
                        s.Item == text && lines.Any(h => h.Kind == "heard-from" && h.CharacterId == listener &&
                            h.SubjectId == speaker && h.Item == text && h.Language == s.Language));

                if (initiative.Inquiry is { } asking)
                {
                    if (!Initiative.Consultation(receipt, rule, revision, minute) ||
                        !Delivered(actor, other, asking.Question)) continue;
                    if (receipt.Response == "unanswered")
                    {
                        Exchanges.Add(new(actor, other, revision, at.Scene.Chapter, minute, topic, "question", null, null));
                        continue;
                    }
                    if (receipt.Response != "answered") continue;
                }
                else if (receipt.Kind != "relay") continue;
                string from = initiative.Relay != null ? actor : other;
                string to = from == actor ? other : actor;
                var account = records[(to, topic)].LastOrDefault(m => m.SceneId == site.Id && m.Revision == revision &&
                    m.ReceivedAt == minute && m.SubjectId == from && m.ReportedBy == from &&
                    m.Kind is "account-heard" or "account-correction");
                if (account == null || account.ObservedAt > minute ||
                    initiative.Relay != null && (receipt.EvidenceSource != account.EvidenceSource ||
                        receipt.EvidenceVersion != account.EvidenceVersion)) continue;
                var origin = records[(from, topic)].LastOrDefault(m => m.Revision <= revision &&
                    KnowledgeHistory.LearnedMinute(state, m) <= minute && !(m.ValidUntil <= minute) &&
                    KnowledgeHistory.ObservedMinute(state, m) == account.ObservedAt &&
                    EvidenceLineage.SourceOf(m) == account.EvidenceSource && m.EvidenceVersion == account.EvidenceVersion &&
                    m.Kind is not ("account-inferred" or "account-mistaken") &&
                    (initiative.Relay?.MisunderstoodAs ?? m.Item) == account.Item &&
                    (initiative.Relay?.Expected == null || initiative.Relay.Expected == m.Item));
                if (origin == null || !Delivered(from, to, CharacterAccounts.Report(book, origin)) ||
                    book.FormatVersion >= BookEdition.SocietyFormat &&
                        (!SocialRelay.CanForward(origin, to) || account.RelayPath == null ||
                            !account.RelayPath.SequenceEqual(SocialRelay.ForwardPath(origin)))) continue;
                Exchanges.Add(new(from, to, revision, at.Scene.Chapter, minute, topic,
                    initiative.Relay == null ? "answer" : "report", origin, account));

                // Only an explicitly supportive delivery can raise trust.
                // Ordinary news can add familiarity without implying warmth.
                bool support = initiative.Relay?.Support == true;
                var pair = Pair(at, to, from);
                pair?.Remember(at, support ? "support" : "report",
                    support ? "A colleague offered support." : "A colleague passed on an account.",
                    "The recipient personally heard this exchange.", support ? 55 : 30, [to]);
                if (support && pair != null)
                    Add(at, to, from, "trust", 5, 55, "Received an explicit offer of support.");
            }
        }
    }

    public static IReadOnlyList<ProfileTransmission> Transmissions(BookEdition book, Reading state, string actorId,
        string? targetId = null)
    {
        if (!CanRecall(book, state, actorId, targetId, out var site)) return [];
        var history = Experiences(book, state, site);
        var result = new List<ProfileTransmission>();
        foreach (var t in history.Exchanges.OrderByDescending(t => t.Revision).ThenByDescending(t => t.Minute))
        {
            var other = actorId == t.From ? t.To : actorId == t.To ? t.From : null;
            if (other == null || targetId != null && targetId != other || !RecallAllowed(site, state, actorId, other))
                continue;
            bool retained = t.Received != null && KnowledgeHistory.Current(state, t.Received);
            bool accepted = retained && ReferenceEquals(t.Received, KnowledgeHistory.Preferred(state, t.To, t.Topic));
            var (status, reason) = t.Received == null ? ("unanswered", "The question arrived. No answer was received.") :
                !retained ? ("outdated", "The earlier account expired or was superseded.") :
                accepted ? ("in use", "The recipient currently relies on this account.") :
                ("received", "Delivery is confirmed. The recipient has other evidence to weigh.");
            result.Add(new(t.From, t.To, t.Revision, t.Chapter, t.Kind, status, reason,
                TopicLabel(book, state, site, t.Received, t.Topic)));
            if (result.Count == 12) break;
        }
        return result;
    }
}
