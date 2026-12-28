namespace Numa.Core;

// A bounded, developer-only comparison. Holders is a cross-character
// audit of matching receipts. Only KnownRecipients belongs to the actor.
public sealed record ProfileBelief(string ActorId, string? SourceId, int Revision, int Chapter, string Status,
    string Basis, bool Confidential, int Sources, string Reason, string Topic)
{
    public string Truth { get; init; } = "unknown";
    public string Confidence { get; init; } = "unknown";
    public string Disclosure { get; init; } = "withheld";
    public IReadOnlyList<string> Holders { get; init; } = [];
    public IReadOnlyList<string> KnownRecipients { get; init; } = [];
}

public static partial class ProfileTimeline
{
    private static string TopicLabel(BookEdition book, Reading state, Scene site, CharacterMemory? account, string topic)
    {
        if (account?.Confidential == true) return "Confidential matter";
        if (account == null || !CharacterAccounts.PublicTopic(book, account) || topic.Length is < 1 or > 80 ||
            topic.Any(char.IsControl) || !PassageSafety.Allows(book, site.At(state), state, topic)) return "Undisclosed subject";
        return AccountReview.Visible(book, site.At(state), state, account) ||
            SceneContinuity.Passage(site, state).Contains(topic, StringComparison.OrdinalIgnoreCase)
            ? topic : "Undisclosed subject";
    }

    private static int FirstVerifiedTurn(Reading state)
    {
        int first = Math.Max(1, state.Revision - HistoryLimit + 1);
        string destination = state.SceneId;
        int through = state.Minute;
        for (int i = state.Revision; i >= first; i--)
        {
            var turn = state.Turns[i - 1];
            if (turn.Revision != i || turn.SceneId != destination || turn.Minute > through)
            {
                first = i + 1;
                break;
            }
            destination = turn.FromSceneId;
            through = turn.Minute;
        }
        return first;
    }

    public static IReadOnlyList<ProfileBelief> Knowledge(BookEdition book, Reading state, string actorId,
        string? targetId = null)
    {
        if (!CanRecall(book, state, actorId, targetId, out var site) || state.Turns.Count != state.Revision ||
            state.Revision == 0 || state.Turns[^1].SceneId != site.Id) return [];
        var history = Experiences(book, state, site);
        var known = new List<ProfileBelief>();
        var exchanges = history.Exchanges;
        var owners = book.ProfileIdentities;
        bool Identified(string id, int chapter) => !CharacterReality.Masked(site, state, id) &&
            !DiscreetAddress.Restricted(site, state, id) &&
            CharacterReality.Identity(state, actorId, id) is not { State: not "recognized" } &&
            owners.At(actorId, id, chapter) == owners.At(actorId, id, site.Chapter);
        int first = FirstVerifiedTurn(state);
        bool OnPath(int revision, int minute) => revision >= first && revision <= state.Revision &&
            minute <= state.Turns[revision - 1].Minute && minute <= state.Minute;
        var memories = state.CharacterMemories.TakeLast(HistoryLimit).Where(m =>
            OnPath(m.Revision, KnowledgeHistory.LearnedMinute(state, m)) &&
            !m.ReportedSpeech && !Attention.Partial(m) && !(m.ObservedAt > state.Minute) &&
            !m.Item.TrimEnd().EndsWith('?') && m.Topic is { Length: > 0 and <= 80 } &&
            (CharacterRecall.IsAccount(m) || m.Kind == "event-observation" || m.Confidential && m.Kind == "heard-from") &&
            book.FindScene(m.SceneId) is { } source && source.HistoryScope == site.HistoryScope &&
            source.Chapter <= site.Chapter && owners.At(m.CharacterId, null, source.Chapter) ==
                owners.At(m.CharacterId, null, site.Chapter) && ReadingConcepts.Remembered(state, m))
            .Reverse().Take(256).ToArray();
        var social = state.SocialHistory.TakeLast(HistoryLimit)
            .Where(s => OnPath(s.Revision, s.Minute)).Reverse().Take(512).ToArray();
        var current = state with { CharacterMemories = memories.Reverse().ToList(), SocialHistory = social.Reverse().ToList() };
        var byTopic = memories.ToLookup(m => m.Topic!);
        foreach (var m in memories.Where(m => m.CharacterId == actorId)
            .DistinctBy(m => (m.Topic, m.Confidential, m.ReportedBy, Source: EvidenceLineage.SourceOf(m))))
        {
            var source = book.FindScene(m.SceneId)!;
            string topic = m.Topic!;
            string? speaker = m.ReportedBy;
            if (speaker != null && !Identified(speaker, source.Chapter)) continue;
            bool secret = m.Confidential;
            var incoming = exchanges.FirstOrDefault(e => ReferenceEquals(e.Received, m));
            if (m.RelayPath != null && incoming == null && source.ViewpointId != actorId &&
                source.ViewpointId != speaker && !state.CharacterMemories.TakeLast(HistoryLimit).Any(w =>
                    w.CharacterId == actorId && w.SubjectId == speaker && w.SceneId == m.SceneId &&
                    w.Kind == "overheard-speech" && w.Revision == m.Revision && w.ObservedAt == m.ReceivedAt &&
                    !w.Confidential && !w.ReportedSpeech && !Attention.Partial(w) &&
                    (w.Item == m.Item || w.Item == CharacterAccounts.Report(book, m)))) continue;

            bool Same(CharacterMemory other) => StatementMeaning.Equivalent(other.Item, m.Item,
                StatementMeaning.SharedDays(other.PaidDaysPerWeek, m.PaidDaysPerWeek));
            var evidence = KnowledgeHistory.Evidence(current, actorId, topic, byTopic[topic]);
            bool present = KnowledgeHistory.Current(current, m);
            bool direct = KnowledgeHistory.Direct(m);
            var held = KnowledgeHistory.Weigh(current, evidence);
            bool conflict = held.Rival != null;
            bool preferred = present && !conflict && held.Best != null && Same(held.Best);
            var senders = KnowledgeHistory.Supporting(current, evidence).Where(Same)
                .Select(EvidenceLineage.SourceOf).Distinct(StringComparer.Ordinal).Count();
            string[] delivered = secret ? [] : exchanges.Where(e => e.From == actorId && e.Topic == topic &&
                e.Origin != null && Same(e.Origin) && Identified(e.To, e.Chapter))
                .Select(e => e.To).Concat((m.AddressedTo ?? []).Where(id => Identified(id, source.Chapter) &&
                    SocialDynamics.Expects(current, actorId, new(id, topic, m.Item) { Aspect = "heard" })))
                .Distinct().Take(8).ToArray();
            if (targetId != null && (secret || speaker != targetId && !delivered.Contains(targetId))) continue;
            string[] holders = secret ? [] : byTopic[topic].Where(a => !a.Confidential &&
                    Identified(a.CharacterId, book.FindScene(a.SceneId)!.Chapter) && Same(a) &&
                    KnowledgeHistory.Current(current, a) &&
                    (a.RelayPath == null || exchanges.Any(e => ReferenceEquals(e.Received, a))))
                .Select(a => a.CharacterId).Distinct().Take(8).ToArray();
            bool reportable = !secret && preferred && CharacterAccounts.Reportable(book, current, m) &&
                m.Kind is not ("account-mistaken" or "account-inferred");
            var (status, reason) = !present ? ("outdated", "A later correction or time limit retired this account.") :
                secret ? ("protected", "Only the holder can use this confidential receipt.") :
                conflict ? ("disputed", "Independent accounts conflict. The observer has no preferred version.") :
                !preferred ? ("set aside", "This person currently favours another account.") :
                direct ? ("observed", "This person has first-hand evidence.") :
                ("believed", "This person's current interpretation may still be mistaken.");
            string basis = secret ? "Confidential receipt" : direct ? "Direct observation" :
                m.Kind is "account-inferred" or "account-mistaken" ? "Personal interpretation" :
                incoming?.Kind == "answer" ? "Answer to an inquiry" : incoming != null ? "Relayed account" : "Report";
            known.Add(new(actorId, secret ? null : speaker, m.Revision, source.Chapter, status, basis, secret,
                secret ? 0 : senders, reason, TopicLabel(book, state, site, m, topic))
            {
                Truth = secret ? "unknown" : ReviewedTruth(book, current, m, evidence),
                Confidence = !present ? "unknown" : conflict ? "disputed" : direct ? "observed" :
                    CharacterRecall.AccountConfidence(m, evidence, current).ToString().ToLowerInvariant(),
                Disclosure = secret ? "protected" : delivered.Length > 0 ? "reported" :
                    reportable ? "eligible to discuss" : "withheld",
                Holders = holders, KnownRecipients = delivered
            });
            if (known.Count == 12) break;
        }
        // Free conversation may provide a confirmed hearing without
        // supplying a structured claim. Keep that distinction visible,
        // especially in editions with no authored account rules.
        foreach (var line in history.BehaviorLines.AsEnumerable().Reverse().Where(l => l.Target == actorId &&
                     (targetId == null || l.Actor == targetId)).Take(24))
        {
            if (known.Count == 12) break;
            var turn = state.Turns[line.Revision - 1];
            if (book.FindScene(turn.FromSceneId) is not { } origin || !Identified(line.Actor, origin.Chapter) ||
                known.Any(b => b.Revision == line.Revision && (b.Confidential || b.SourceId == line.Actor))) continue;
            var episode = history.Encounters[(actorId, line.Actor)].Contacts
                .LastOrDefault(c => c.Revision == line.Revision);
            string label = episode?.Outcome switch
            {
                "Refusal" => "Refusal", "Pressure" => "Pressure", "Withdrawal" => "Withdrawal",
                "Apology" => "Apology", "Thanks" => "Acknowledgement", "Question" => "Question",
                "Request" => "Request", "Support" => "Invitation to continue",
                _ => "Spoken exchange"
            };
            known.Add(new(actorId, line.Actor, line.Revision, origin.Chapter, "heard", "Direct speech", false,
                1, "This character heard the words directly. Hearing them does not establish agreement or truth.", label)
                { Confidence = "observed delivery", Holders = [actorId] });
        }
        return known.OrderByDescending(b => b.Revision).Take(12).ToArray();
    }

    // Review is deliberately separate from the character's own assessment.
    // Confidence, repetitions and other characters' beliefs cannot prove a fact.
    private static string ReviewedTruth(BookEdition book, Reading state, CharacterMemory account,
        CharacterMemory[] evidence)
    {
        foreach (var proof in evidence)
        {
            if (!KnowledgeHistory.Direct(proof) || proof.Confidential || !KnowledgeHistory.Current(state, proof) ||
                proof.Revision <= 0 || proof.Revision > state.Turns.Count ||
                book.FindScene(proof.SceneId) is not { } site) continue;
            var turn = state.Turns[proof.Revision - 1];
            bool action = site.Actions.Find(a => a.Id == turn.ActionId) is { Account: { Basis: "observed" } observed } act &&
                observed.SpeakerId == proof.CharacterId && observed.Text == proof.Item && observed.Topic == proof.Topic &&
                PersonalSignal.Performed(site, act, turn);
            bool inspection = !action && state.Events.TakeLast(HistoryLimit).Any(e => e.Outcome == EventOutcome.Applied &&
                e.ResolvedRevision == proof.Revision && e.ResolvedMinute == proof.ObservedAt &&
                book.EventsById.TryGetValue(e.RuleId, out var rule) && rule.ActorId == proof.CharacterId &&
                rule.SiteSceneId == proof.SceneId && rule.Initiative?.Inquiry is { SourceId: null } inquiry &&
                inquiry.Observation == proof.Item && inquiry.Topic == proof.Topic);
            if (!action && !inspection) continue;
            if (ReferenceEquals(proof, account)) return "verified";
            var comparison = KnowledgeHistory.IndependentCheck(state, account, proof);
            if (comparison == ClaimRelation.Equivalent) return "verified";
            if (comparison == ClaimRelation.Contradictory) return "contradicted";
        }
        return "unknown";
    }
}
