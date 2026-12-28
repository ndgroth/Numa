namespace Numa.Core;

public static partial class KnowledgeHistory
{
    // Judge circumstances by perceptible company. A hidden eavesdropper or
    // an absent viewpoint cannot change the listener's estimate of a speaker.
    internal static bool InCompany(Scene scene,Reading state,string observer,string speaker,string? form=null,
        string? absent=null)
    {
        if (form=="whisper" || !WorldRules.CanSense(scene,observer,"sight") ||
            !WorldRules.CanSense(scene,speaker,"sight")) return false;
        bool Visible(string id) => id!=observer && id!=speaker && id!=absent &&
            Attention.Sightline(scene,id,observer) && Attention.Sightline(scene,id,speaker);
        return (scene.Id==state.SceneId && Visible(scene.ViewpointId)) ||
            scene.People.Any(p=>Visible(p.Id) && CharacterReality.ActorPresent(scene,state,p.Id));
    }

    // A personal, topic-specific track record is reconstructed from the
    // observer's own journal. No world truth, hidden motive or other listener's
    // verification can establish that a statement was accurate.
    public static int Reliability(Reading state,string observer,string speaker,string topic,bool inCompany=false)
    {
        var (matched,total) = VerificationCounts(state,observer,speaker,topic,inCompany);
        return Math.Clamp(matched - (total - matched),-2,2);
    }

    internal static (int Matched,int Total) VerificationCounts(Reading state,string observer,string speaker,string topic,bool inCompany)
    {
        if (observer==speaker || state.CharacterMemories.Count<2) return default;
        var seen=new HashSet<(string Source,string Claim)>();
        int matched=0;
        CharacterMemory? inspection=null;
        foreach (var m in state.CharacterMemories.AsEnumerable().Reverse().Where(m=>
            m.CharacterId==observer && (m.Topic ?? m.EventId)==topic && m.Revision<=state.Revision &&
            LearnedMinute(state,m)<=state.Minute && ReadingConcepts.Remembered(state,m)).Take(128))
        {
            if (m.Item.EndsWith('?')) continue;
            if (m.ReportedBy==null && m.Kind is "account-observed" or "event-observation")
            {
                inspection=m;
                continue;
            }
            if (inspection==null || m.ReportedBy!=speaker || m.Kind is not ("account-heard" or "account-correction")) continue;
            // Each check grades the last account from this speaker once. A
            // correction before verification supersedes their original account.
            var proof=inspection;
            inspection=null;
            if (m.InCompany != inCompany) continue;
            var relation = IndependentCheck(state, m, proof);
            if (relation is not (ClaimRelation.Equivalent or ClaimRelation.Contradictory)) continue;
            if (!seen.Add((EvidenceLineage.SourceOf(m),StoryEngine.MatchText(m.Item)))) continue;
            if (relation==ClaimRelation.Equivalent) matched++;
            if (seen.Count==8) break;
        }
        return (matched,seen.Count);
    }

    internal static ClaimRelation IndependentCheck(Reading state, CharacterMemory claim, CharacterMemory proof)
    {
        int checkedAt = ObservedMinute(state, proof);
        if (proof.Revision <= claim.Revision || checkedAt < LearnedMinute(state, claim) ||
            claim.ValidUntil <= checkedAt || EvidenceLineage.SourceOf(claim) == EvidenceLineage.SourceOf(proof) ||
            claim.LocationBound && (proof.SceneId != claim.SceneId ||
                state.Turns.Skip(claim.Revision).Take(proof.Revision - claim.Revision).Any(t => t.SceneId != claim.SceneId)))
            return ClaimRelation.Unresolved;
        var relation = StatementMeaning.Compare(claim.Item, proof.Item,
            StatementMeaning.SharedDays(claim.PaidDaysPerWeek, proof.PaidDaysPerWeek));
        // A later condition cannot disprove a report of an earlier one.
        return relation == ClaimRelation.Contradictory && claim.ObservedAt < claim.ReceivedAt &&
            claim.ValidUntil == null && checkedAt > claim.ObservedAt ? ClaimRelation.Unresolved : relation;
    }
}
