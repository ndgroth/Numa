namespace Numa.Core;

public sealed record CorrectionImpact(int Revision,string SceneId,string ActionId,string Topic,int CorrectedAt);

// Versions travel with the cited statement. They never come from the
// sender's latest memory or a global lookup of who knows the current truth.
public static class CorrectionHistory
{
    public static bool Superseded(Reading state,CharacterMemory receipt) =>
        receipt.EvidenceVersion is int version && receipt.EvidenceSource is { } source &&
        Superseded(state,receipt.CharacterId,source,version,receipt.Topic);

    public static bool Superseded(Reading state,string viewer,string source,int version,string? topic=null) =>
        state.CharacterMemories.Exists(m => m.CharacterId == viewer && m.EvidenceSource == source &&
            (topic == null || m.Topic == topic) &&
            m.EvidenceVersion > version && m.Revision <= state.Revision &&
            KnowledgeHistory.LearnedMinute(state,m) <= state.Minute && ReadingConcepts.Remembered(state,m));

    // Recall ranks many memories on each pass. Index this viewer's changes
    // once, respecting the original cut when rebuilding an earlier prompt.
    internal static Func<CharacterMemory,bool> Excluded(Reading state,string viewer,int? beforeRevision)
    {
        var versions = new Dictionary<(string Source,string? Topic),int>();
        foreach (var m in state.CharacterMemories)
        {
            if (m.CharacterId!=viewer || m.EvidenceVersion is not > 0 || m.EvidenceSource is not { } source ||
                m.Revision>state.Revision || m.Revision>=beforeRevision ||
                KnowledgeHistory.LearnedMinute(state,m)>state.Minute || !ReadingConcepts.Remembered(state,m)) continue;
            var key=(source,m.Topic);
            versions[key]=Math.Max(versions.GetValueOrDefault(key),m.EvidenceVersion.Value);
        }
        return m => m.EvidenceVersion is int version && m.EvidenceSource is { } source &&
            versions.GetValueOrDefault((source,m.Topic))>version;
    }

    internal static Reading RecordDecision(BookEdition book,Scene scene,Reading before,Reading after,StoryAction action)
    {
        if (book.FormatVersion < 21 || ActionTiming.WasInterrupted(after.Turns[^1])) return after;
        var topic=action.BeliefRequires?.Topic ?? action.KnowledgeRequires?.Topic;
        if (topic == null || action.KnowledgeRequires?.Status == "stale" ||
            KnowledgeHistory.Preferred(before,scene.ViewpointId,topic) is not
                { EvidenceVersion: { } version, EvidenceSource: { } source } reason) return after;
        var use=new SocialChange(after.Revision,scene.Id,topic,scene.ViewpointId,
            reason.ReportedBy ?? scene.ViewpointId,"relied")
            { EvidenceVersion=version,EvidenceSource=source,Minute=after.Minute,Detail=action.Id };
        return after with { SocialHistory=[..after.SocialHistory,use] };
    }

    // Only the acting character sees a reminder about the decision, and
    // the completed action stays in the journal even after a correction.
    public static IReadOnlyList<CorrectionImpact> Impacts(Reading state,string viewer)
    {
        var result=new List<CorrectionImpact>();
        foreach (var use in state.SocialHistory.AsEnumerable().Reverse().Where(s => s.ActorId == viewer &&
            s.Revision <= state.Revision && s.Kind == "relied" && s.EvidenceVersion != null).Take(64))
        {
            var update = state.CharacterMemories.Find(m => m.CharacterId == viewer &&
                m.EvidenceSource == use.EvidenceSource && m.Topic == use.Key && m.EvidenceVersion > use.EvidenceVersion &&
                m.Revision >= use.Revision && m.Revision <= state.Revision &&
                KnowledgeHistory.LearnedMinute(state,m) <= state.Minute && ReadingConcepts.Remembered(state,m));
            if (update != null) result.Add(new(use.Revision,use.SceneId,use.Detail!,use.Key,update.Revision));
        }
        return result;
    }

    // Receipts describe contacts the actor actually spoke or wrote to.
    // Forwarding to a new recipient never reveals the downstream audience
    // to the first sender. Retire only a notice that this actor has passed on.
    public static IReadOnlyList<string> RecipientsToUpdate(Reading state,string actor,CharacterMemory correction)
    {
        if (correction.CharacterId != actor || correction.EvidenceSource is not { } source ||
            correction.EvidenceVersion is not > 0 || !KnowledgeHistory.Current(state,correction)) return [];
        var recipients = new Dictionary<string,int>();
        foreach (var entry in state.SocialHistory.AsEnumerable().Reverse().Where(s =>
            s.ActorId == actor && s.Revision <= state.Revision && s.Minute <= state.Minute &&
            (s.Kind == "reported-to" || s.Message is { SenderStatus:"sent" })).Take(128))
        {
            if (entry.Kind == "reported-to" && entry.Key == correction.Topic && entry.EvidenceSource == source)
                recipients.TryAdd(entry.SubjectId,entry.EvidenceVersion ?? 0);
            if (entry.Message is { } sent && sent.Sender == actor && Correspondence.Source(state,sent) == source)
                recipients.TryAdd(sent.Recipient,sent.EvidenceVersion ?? 0);
        }
        return recipients.Where(pair => pair.Value < correction.EvidenceVersion && pair.Key != correction.ReportedBy)
            .Select(pair => pair.Key).ToArray();
    }

    internal static IEnumerable<string> Visible(BookEdition book, Scene scene,Reading state)
    {
        if (book.FormatVersion < 21) yield break;
        var actor=scene.ViewpointId;
        if (Impacts(state,actor).FirstOrDefault() is { } impact &&
            state.Turns.ElementAtOrDefault(impact.Revision-1) is { } earlier)
        {
            var line=$"Earlier decision based on a corrected account · {earlier.Label}";
            if (PassageSafety.Allows(book,scene,state,line)) yield return line;
        }
        foreach (var correction in state.CharacterMemories.AsEnumerable().Reverse()
            .Where(m=>m.CharacterId==actor && m.EvidenceVersion>0).DistinctBy(m=>m.EvidenceSource).Take(8))
        {
            if (RecipientsToUpdate(state,actor,correction).Count==0 || !CharacterAccounts.PublicTopic(book,correction)) continue;
            var line=$"A correction could be passed on · {correction.Topic}";
            if (PassageSafety.Allows(book,scene,state,line)) yield return line;
        }
    }
}
