namespace Numa.Core;

public static partial class ProfileTimeline
{
    private sealed partial class PairHistory
    {
        internal readonly HashSet<int> BrokenAgreements = [];
    }

    private sealed partial class Evolution
    {
        // A character can reassess a source only after personally receiving
        // and independently checking a specific account. Keep the claim
        // itself out of both the inspector summary and the provider.
        private void ReconsiderAccounts(Reading state, Dictionary<int, Moment> actual,
            Func<Moment, string, string, bool> known)
        {
            var pending = new Dictionary<(string Viewer, string Topic), CharacterMemory>();
            var used = new HashSet<(string Viewer, string Source, string Claim)>();
            foreach (var m in state.CharacterMemories.TakeLast(HistoryLimit))
            {
                if (m.Kind is not ("account-heard" or "account-correction" or "account-observed") ||
                    m.Topic is not { } topic || m.ReportedSpeech || m.Confidential ||
                    !actual.TryGetValue(m.Revision, out var at) || m.SceneId != at.Scene.Id ||
                    m.CharacterId != at.Scene.ViewpointId || !SameScope(at) ||
                    m.ReceivedAt > at.Turn.Minute || m.ObservedAt > at.Turn.Minute || m.Item.EndsWith('?') ||
                    at.Scene.Actions.Find(a => a.Id == at.Turn.ActionId)?.Account is not { } account ||
                    account.SpeakerId != m.SubjectId || account.Topic != topic || account.Text != m.Item) continue;
                var address = (m.CharacterId, topic);
                if (m.ReportedBy == m.SubjectId && m.CharacterId != m.SubjectId &&
                    m.Kind is "account-heard" or "account-correction" && known(at, m.CharacterId, m.SubjectId) &&
                    account.HeardBy.Contains(m.CharacterId))
                {
                    pending[address] = m;
                    continue;
                }
                if (m.Kind != "account-observed" || m.ReportedBy != null || m.SubjectId != m.CharacterId ||
                    account.Basis != "observed" || !pending.Remove(address, out var claim) ||
                    owners.At(m.CharacterId, claim.SubjectId, actual[claim.Revision].Scene.Chapter) !=
                        owners.At(m.CharacterId, claim.SubjectId, at.Scene.Chapter) ||
                    KnowledgeHistory.IndependentCheck(state, claim, m) != ClaimRelation.Contradictory ||
                    !used.Add((m.CharacterId, EvidenceLineage.SourceOf(claim), StoryEngine.MatchText(claim.Item))) ||
                    Pair(at, m.CharacterId, claim.SubjectId) is not { } pair) continue;
                pair.EvidenceSubjects[claim.Revision] = (PublishedSubject(topic), "reported", actual[claim.Revision].Scene.Chapter);
                pair.EvidenceSubjects[m.Revision] = (PublishedSubject(topic), "contradicted", at.Scene.Chapter);
                pair.Remember(at, "concern", "An earlier account conflicted with a personal observation.",
                    "A reason to check another claim before relying on it.", 60, [m.CharacterId]);
                pair.Note(at, IncidentKind.Contradiction);
            }
        }

        // The creditor must have received both the agreement and its
        // resolution. A late deadline or a privately completed task is not
        // proof of a broken or kept promise.
        private void Agreements(Reading state, Dictionary<int, Moment> actual,
            HashSet<(int Revision, string Speaker, string Listener)> deliveries,
            Func<Moment, string, string, bool> known)
        {
            var accepted = new Dictionary<int, Agreement>();
            foreach (var change in state.SocialHistory.TakeLast(HistoryLimit))
            {
                if (change.Kind != "agreement" || change.Promise is not { MessageId: null } duty ||
                    change.Response != duty.Status || change.ActorId != duty.Debtor || change.SubjectId != duty.Creditor ||
                    !actual.TryGetValue(change.Revision, out var at) || !SameScope(at) ||
                    at.Scene.Id != change.SceneId || at.Turn.Minute != change.Minute ||
                    !duty.Audience.Contains(duty.Creditor) || !duty.Audience.Contains(duty.Debtor) ||
                    !known(at, duty.Creditor, duty.Debtor)) continue;
                bool spoken = deliveries.Contains((change.Revision, duty.Debtor, duty.Creditor));
                if (duty.Status == "accepted")
                {
                    if ((spoken || deliveries.Contains((change.Revision, duty.Creditor, duty.Debtor))) &&
                        Pair(at, duty.Creditor, duty.Debtor) is { } creditor)
                    {
                        accepted[duty.Origin] = duty;
                        creditor.EvidenceSubjects[change.Revision] = ($"promise:{duty.Origin}", "promised", at.Scene.Chapter);
                    }
                    continue;
                }
                if (duty.Status is "claimed" or "disputed") continue;
                if (!accepted.Remove(duty.Origin, out var prior) || prior.Debtor != duty.Debtor ||
                    prior.Creditor != duty.Creditor || prior.Terms != duty.Terms || prior.Created != duty.Created ||
                    prior.Created >= change.Revision || at.Scene.ViewpointId != duty.Debtor ||
                    Pair(at, duty.Creditor, duty.Debtor) is not { } pair) continue;
                if (spoken && duty.Status is "broken" or "refused")
                {
                    pair.EvidenceSubjects[change.Revision] = ($"promise:{duty.Origin}", "broken", at.Scene.Chapter);
                    pair.BrokenAgreements.Add(at.Turn.Revision);
                    pair.Remember(at, "breach", "A commitment was explicitly broken.",
                        "A reason to verify a similar promise.", 70, [duty.Creditor]);
                    pair.Note(at, IncidentKind.Breach);
                }
                if (duty.Status == "fulfilled" &&
                    at.Scene.Actions.Find(a => a.Id == at.Turn.ActionId) is { } action &&
                    PersonalSignal.Performed(at.Scene, action, at.Turn) && !ReadingControls.Utility(action) &&
                    Attention.Sees(at.Scene, duty.Debtor, duty.Creditor) &&
                    (duty.ResultFact is { } fact ? action.Add.Contains(fact) :
                        StoryEngine.MatchText(duty.Terms) == StoryEngine.MatchText(action.Label)))
                {
                    pair.EvidenceSubjects[change.Revision] = ($"promise:{duty.Origin}", "kept", at.Scene.Chapter);
                    pair.Remember(at, "support", "A commitment was visibly fulfilled.",
                        "The promised action was carried out.", 55, [duty.Creditor]);
                    pair.Note(at, IncidentKind.Support);
                }
            }
        }

        // A cited step already belongs to the underlying curve. Its
        // coordinates survive removal of private editorial notes. Never
        // apply a second change or infer a diagnosis from a procedure.
        private void ObservedLimits(BookEdition book, Dictionary<int, Moment> actual)
        {
            if (book.ProfileSteps.Count == 0) return;
            var measured = new HashSet<(string, string, long)>();
            foreach (var at in actual.Values)
            {
                if (!at.Turn.ObservedPassage || !SameScope(at)) continue;
                string actor = at.Scene.ViewpointId;
                foreach (var point in book.ProfileSteps[at.Scene.Id])
                {
                    if (point.ActorId != actor || point.Chapter != at.Scene.Chapter || Position(point) > at.Time ||
                        !measured.Add((at.Scene.Id, point.Trait, Position(point)))) continue;
                    var key = Current(actor, null, point.Trait);
                    if (key.Owners != owners.At(actor, null, at.Scene.Chapter)) continue;
                    var track = Edited(this, key, OnRoute(book, at.Scene, this, key));
                    long prior = Position(point) - 1;
                    if (prior < 0 || !track.Contains(point) ||
                        Evaluate(track, (int)(prior / MinutesPerChapter), (int)(prior % MinutesPerChapter)) is not int earlier ||
                        Math.Abs(point.Value - earlier) < 30) continue;
                    var trait = ProfileCharacteristic.Find(point.Trait)!;
                    int delta = point.Value - earlier;
                    bool adverse = point.Trait is "pain" or "anger" or "anxiety" or "grief" or "fear" or "remorse";
                    string kind = trait.Layer == ProfileLayer.Emotion ? "emotion" :
                        (delta > 0) == adverse ? "shock" : "recovery";
                    Report(at with { Time = Position(point) }, actor, null, kind, key.Trait, delta,
                        $"{trait.Label} changed from {earlier}% to {point.Value}% in the observed passage.");
                }
            }
        }

        // Use the physical record's own units and endpoints. Fatigue is not
        // evidence of an injury, an emotion, or a permanent loss of capacity.
        private void PhysicalLimits(Reading state, Dictionary<int, Moment> actual)
        {
            var bodies = new Dictionary<(string, string, ProfileOwners), int>();
            var exhausted = new HashSet<(string, string, ProfileOwners)>();
            foreach (var body in state.BodyHistory.TakeLast(HistoryLimit))
            {
                if (!actual.TryGetValue(body.Revision, out var at) || !SameScope(at) ||
                    at.Scene.ViewpointId != body.ActorId || at.Scene.World?.Body is not { Endurance: > 0 } profile ||
                    profile.Key != body.Key || body.Fatigue < 0 || body.Fatigue > profile.Endurance) continue;
                var key = (body.ActorId, body.Key, owners.At(body.ActorId, null, at.Scene.Chapter));
                int previous = bodies.GetValueOrDefault(key, profile.InitialFatigue);
                bodies[key] = body.Fatigue;
                if (at.Scene.Actions.Find(a => a.Id == at.Turn.ActionId) is not { } action ||
                    !PersonalSignal.Performed(at.Scene, action, at.Turn) || ReadingControls.Utility(action) ||
                    profile.Demands.FirstOrDefault(d => d.ActionId == action.Id) is not { Practice: null, Wear: null } demand ||
                    Math.Clamp(previous + demand.Effort, 0, profile.Endurance) != body.Fatigue) continue;
                int delta = (int)Math.Round(100d * (previous - body.Fatigue) / profile.Endurance);
                if (previous != body.Fatigue && key.Item3 == owners.At(body.ActorId, null, chapter))
                    exertion[body.ActorId] = (body, profile.Endurance);
                if (delta < 0 && body.Fatigue == profile.Endurance && exhausted.Add(key))
                    Report(at, body.ActorId, null, "shock", "energy", delta, "This effort exhausted the available energy.");
                if (delta > 0 && body.Fatigue == 0 && exhausted.Remove(key))
                    Report(at, body.ActorId, null, "recovery", "energy", delta, "Rest restored the remaining energy.");
            }
        }
    }
}
