namespace Numa.Core;

public static partial class EvidenceHistory
{
    internal static bool Meets(Reading state, string actor, DisclosureRequirement requirement)
    {
        var kind = requirement.Status == "maintaining" ? "asserted" : requirement.Status;
        var receipt = state.SocialHistory.FindLast(s => s.Revision <= state.Revision && s.ActorId == actor && s.Kind == kind &&
            s.Key == requirement.Topic && s.Claim != null &&
            (requirement.SubjectId == null || s.SubjectId == requirement.SubjectId));
        if (receipt?.Claim is not { } claim || requirement.Status == "maintaining" && !claim.Cover ||
            requirement.Text != null && !StatementMeaning.Equivalent(claim.Text, requirement.Text, claim.PaidDaysPerWeek)) return false;
        if (requirement.MinimumCost == 0) return true;
        // The saved receipt keeps the cost at the time of speaking. A later
        // choice concerning the first listener must also consider newer stories.
        return claim.Cover && Cost(state.SocialHistory.AsEnumerable().Reverse().Where(s => s.Revision <= state.Revision),
            actor, receipt.SubjectId, receipt.Key, claim.Text, claim.PaidDaysPerWeek) >= requirement.MinimumCost;
    }

    private static int Cost(IEnumerable<SocialChange> newest, string speaker, string listener, string topic, string text,
        int? paidDays)
    {
        var alternatives = new List<ClaimVersion>();
        foreach (var other in newest.Where(s => s.ActorId == speaker && s.Key == topic && s.Kind == "asserted" &&
            s.SubjectId != listener && s.Claim != null).DistinctBy(s => s.SubjectId).Select(s => s.Claim!))
        {
            if (!StatementMeaning.Contradicts(text, other.Text,
                StatementMeaning.SharedDays(paidDays, other.PaidDaysPerWeek))) continue;
            if (!alternatives.Any(prior => StatementMeaning.Equivalent(prior.Text, other.Text,
                StatementMeaning.SharedDays(prior.PaidDaysPerWeek, other.PaidDaysPerWeek))))
                alternatives.Add(other);
            if (alternatives.Count == 99) break;
        }
        return 1 + alternatives.Count;
    }

    private static Reading RecordAccount(Scene scene, Reading state, CharacterAccount account)
    {
        var cover = account.Basis == "cover";
        var changes = new List<SocialChange>();
        var deliveries = state.CharacterMemories.AsEnumerable().Reverse().TakeWhile(m => m.Revision == state.Revision)
            .Where(m => m.ReportedBy == account.SpeakerId && m.Topic == account.Topic && m.Item == account.Text)
            .DistinctBy(m => m.CharacterId);
        foreach (var receipt in deliveries)
        {
            if (CorrectionHistory.Superseded(state,receipt)) continue;
            var witness = cover && !account.HeardBy.Contains(receipt.CharacterId) ||
                account.Basis == "reported" && receipt.CharacterId != account.HeardBy.FirstOrDefault();
            RecordClaim(scene, state, changes, account.SpeakerId, receipt.CharacterId, account.Topic, account.Text,
                witness, cover, account.Basis == "correction" || receipt.EvidenceVersion > 0, account.TruthFact);
        }
        if (cover)
        {
            var memories = new List<CharacterMemory>(state.CharacterMemories);
            foreach (var recipient in account.HeardBy)
                memories.Add(new(account.SpeakerId, recipient, "said-to", account.Text, scene.Id, state.Revision,
                    scene.People.Find(p => p.Id == recipient)?.Name)
                    { Language = account.Language, AddressedTo = [recipient] });
            state = state with { CharacterMemories = memories };
        }
        return changes.Count == 0 ? state : state with { SocialHistory = [..state.SocialHistory, ..changes] };
    }

    internal static void RecordClaim(Scene scene, Reading state, List<SocialChange> changes,
        string speaker, string listener, string topic, string text, bool witness, bool cover,
        bool correction = false, string? truthFact = null, string? interpretation = null)
    {
        var history = changes.AsEnumerable().Reverse().Concat(state.SocialHistory.AsEnumerable().Reverse()
            .Where(s => s.Revision <= state.Revision));
        var days = scene.World?.Social?.PayPeriod?.PaidDaysPerWeek;
        if (!witness)
        {
            // Different audiences can receive different versions. Keeping
            // several incompatible stories in circulation has an explicit cost.
            int cost = cover ? Cost(history, speaker, listener, topic, text, days) : 0;
            changes.Add(new(state.Revision, scene.Id, topic, speaker, listener, "asserted")
            {
                Minute = state.Minute, Claim = new(text, cover, truthFact, cost) { PaidDaysPerWeek = days },
                Estimate = new(listener, topic, text) { Aspect = "heard" }
            });
        }

        // A recipient can notice a change in the speaker's own account or a
        // clash with a document they have actually checked. Neither the
        // narrator's truth flag nor a stranger's private account is evidence.
        text = interpretation ?? text;
        var prior = history.FirstOrDefault(s => s.ActorId == listener && s.SubjectId == speaker &&
            s.Key == topic && s.Kind == "heard" && s.Claim != null);
        var verified = history.FirstOrDefault(s => s.ActorId == listener && s.Key == topic &&
            s.Kind == "verified" && s.Claim != null);
        bool Conflict(ClaimVersion? claim) => claim != null && StatementMeaning.Contradicts(claim.Text, text,
            StatementMeaning.SharedDays(claim.PaidDaysPerWeek, days));
        var changed = prior != null && CurrentClaim(state, prior) && Conflict(prior.Claim);
        var contradicted = Conflict(verified?.Claim);
        changes.Add(new(state.Revision, scene.Id, topic, listener, speaker, "heard")
            { Minute = state.Minute, Claim = new(text) { PaidDaysPerWeek = days } });
        if (contradicted || changed && !correction)
            Dispute(scene, state, changes, topic, listener, speaker, text);
    }

    // Historical claims stay in the journal. A dated report no longer gives a
    // listener grounds for treating a change of circumstances as dishonesty.
    private static bool CurrentClaim(Reading state, SocialChange heard) =>
        state.CharacterMemories.FindLast(m => m.Revision == heard.Revision && m.CharacterId == heard.ActorId &&
            m.ReportedBy == heard.SubjectId && m.Topic == heard.Key && m.Item == heard.Claim?.Text)
            is not { } receipt || KnowledgeHistory.Current(state, receipt);

    private static void Dispute(Scene scene, Reading state, List<SocialChange> changes,
        string topic, string observer, string speaker, string text)
    {
        var days = scene.World?.Social?.PayPeriod?.PaidDaysPerWeek;
        bool AlreadyCounted(SocialChange s) => s.Revision <= state.Revision && s.ActorId == observer && s.SubjectId == speaker &&
            s.Kind == "disputed" && s.Key == topic && s.Claim != null &&
            StatementMeaning.Equivalent(s.Claim.Text, text, StatementMeaning.SharedDays(s.Claim.PaidDaysPerWeek, days));
        if (changes.Any(AlreadyCounted) || state.SocialHistory.Exists(AlreadyCounted)) return;
        var previous = changes.FindLast(s => s.ActorId == observer && s.SubjectId == speaker && s.Attitude != null)
            ?.Attitude ?? SocialDynamics.Attitude(state, observer, speaker);
        changes.Add(new(state.Revision, scene.Id, topic, observer, speaker, "disputed")
        {
            Minute = state.Minute, Claim = new(text) { PaidDaysPerWeek = days },
            Attitude = SocialDynamics.Adjust(previous, trust: -1, suspicion: 1)
        });
    }

    private static Reading Verify(Scene scene, Reading state, DocumentState document)
    {
        var actor = scene.ViewpointId;
        var days = scene.World?.Social?.PayPeriod?.PaidDaysPerWeek;
        var changes = new List<SocialChange>
        {
            new(state.Revision, scene.Id, document.Topic, actor, actor, "verified")
                { Minute = state.Minute, Claim = new(document.Text) { PaidDaysPerWeek = days } }
        };
        foreach (var account in state.SocialHistory.AsEnumerable().Reverse()
            .Where(s => s.Revision <= state.Revision && s.ActorId == actor && s.Kind == "heard" && s.Key == document.Topic && s.Claim != null)
            .DistinctBy(s => s.SubjectId))
            if (CurrentClaim(state, account) && StatementMeaning.Contradicts(account.Claim!.Text, document.Text,
                StatementMeaning.SharedDays(account.Claim.PaidDaysPerWeek, days)))
                Dispute(scene, state, changes, document.Topic, actor, account.SubjectId, account.Claim.Text);

        var root = document;
        var seen = new HashSet<string>();
        while (root.SourceId is { } source && seen.Add(source) && Latest(state, source) is { } origin)
            root = origin;
        var detail = new CharacterMemory(actor, actor, "account-observed", document.Text, scene.Id, state.Revision)
        {
            Topic = document.Topic, PaidDaysPerWeek = days,
            EvidenceSource = "document/" + root.Id, ObservedAt = state.Minute
        };
        return state with
        {
            CharacterMemories = [..state.CharacterMemories, detail],
            SocialHistory = [..state.SocialHistory, ..changes]
        };
    }

    // Before consulting the speaker's actual knowledge, use only the version
    // this audience has received. A new audience needs an authored decision.
    internal static CharacterMemory? Answer(Reading state, string speaker, string listener, string topic,
        CharacterMemory? ordinary)
    {
        var latest = state.SocialHistory.AsEnumerable().Reverse()
            .Where(s => s.Revision <= state.Revision && s.ActorId == speaker && s.Kind == "asserted" && s.Key == topic && s.Claim != null)
            .DistinctBy(s => s.SubjectId).ToArray();
        if (!latest.Any(s => s.Claim!.Cover)) return ordinary;
        var told = latest.FirstOrDefault(s => s.SubjectId == listener);
        return told?.Claim is { } claim
            ? new(speaker, speaker, "account-observed", claim.Text, told.SceneId, told.Revision)
                { Topic = topic, PaidDaysPerWeek = claim.PaidDaysPerWeek }
            : null;
    }
}
