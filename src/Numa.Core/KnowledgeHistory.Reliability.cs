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
            int checkedAt=ObservedMinute(state,proof);
            string source=EvidenceLineage.SourceOf(m);
            if (m.InCompany!=inCompany || proof.Revision<=m.Revision || checkedAt<LearnedMinute(state,m) ||
                m.ValidUntil<=checkedAt || source==EvidenceLineage.SourceOf(proof) ||
                m.LocationBound && (proof.SceneId!=m.SceneId ||
                    state.Turns.Skip(m.Revision).Take(proof.Revision-m.Revision).Any(t=>t.SceneId!=m.SceneId)))
                continue;
            var relation=StatementMeaning.Compare(m.Item,proof.Item,
                StatementMeaning.SharedDays(m.PaidDaysPerWeek,proof.PaidDaysPerWeek));
            if (relation is not (ClaimRelation.Equivalent or ClaimRelation.Contradictory)) continue;
            // A later condition is not evidence that an earlier, dated
            // message was dishonest at the time it was sent.
            if (relation==ClaimRelation.Contradictory && m.ObservedAt<m.ReceivedAt &&
                m.ValidUntil==null && checkedAt>m.ObservedAt) continue;
            if (!seen.Add((source,StoryEngine.MatchText(m.Item)))) continue;
            if (relation==ClaimRelation.Equivalent) matched++;
            if (seen.Count==8) break;
        }
        return (matched,seen.Count);
    }
}
