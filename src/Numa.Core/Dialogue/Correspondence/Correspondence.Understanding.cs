namespace Numa.Core;

public static partial class Correspondence
{
    // One slot after the original is reserved for a repair of its interpretation.
    // A later change to the statement itself outranks even a delayed repair.
    private static int NextVersion(MessageRecord original) =>
        (original.EvidenceVersion ?? 0)+(original.MisunderstoodAs==null ? 1 : 2);

    // Sender knowledge comes from what the addressee actually says back.
    // A delivery, a read receipt and a private decision are all insufficient.
    public static string? Acknowledgement(Reading state,string messageId,string viewer)
    {
        if (Latest(state,messageId) is not { } sent || sent.Sender!=viewer ||
            sent.SenderStatus is "abandoned" or "drafted" || sent.Intent!="information") return null;
        return state.SocialHistory.FindLast(s=>s.Kind=="acknowledgement" && s.Key==messageId &&
            s.ActorId==viewer && s.SubjectId==sent.Recipient && s.Minute<=state.Minute &&
            s.Revision<=state.Revision)?.Response ?? "pending";
    }

    private static bool CanAcknowledge(Reading state,MessageRecord source,string kind)
    {
        if (source.Intent!="information" || source.Commitment!=null) return false;
        if (kind=="clarify")
            return source.Acknowledgement=="repeat" && source.SourceId is { } original &&
                Acknowledgement(state,original,source.Recipient)=="misunderstood" &&
                !Mailbox(state).Any(m=>m.Sender==source.Recipient && m.Corrects==original);
        if (kind=="repeat") return true;
        if (source.MisunderstoodAs!=null) return false;
        if (kind=="acted")
            return state.SocialHistory.Exists(s=>s.Kind=="relied" && s.ActorId==source.Recipient &&
                s.Key==source.Topic && s.EvidenceVersion==source.EvidenceVersion &&
                s.EvidenceSource==Source(state,source) && s.Minute<=state.Minute && s.Revision<=state.Revision);
        var belief=KnowledgeHistory.Preferred(state,source.Recipient,source.Topic);
        return kind=="accept" ? belief!=null && StatementMeaning.Equivalent(belief.Item,source.Text,belief.PaidDaysPerWeek)
            : kind=="dispute" && (belief==null || StatementMeaning.Contradicts(belief.Item,source.Text,belief.PaidDaysPerWeek));
    }

    private static void RecordAcknowledgement(Reading state,List<SocialChange> history,MessageRecord parent,MessageRecord answer)
    {
        var result=answer.Acknowledgement switch
        {
            "repeat" => StatementMeaning.Equivalent(parent.Text,answer.Text) ? "accurate" : "misunderstood",
            "accept" => "accepted",
            "dispute" => "disputed",
            "acted" => "acted",
            "clarify" => "clarified",
            _ => null
        };
        if (result==null) return;
        void Record(string id,string status) => history.Add(new(state.Revision,state.SceneId,id,
            parent.Sender,parent.Recipient,"acknowledgement") { Minute=state.Minute,Response=status });
        Record(parent.Id,result);
        if (parent is { Acknowledgement:"clarify", Corrects: { } original } && result is "accurate" or "accepted" or "acted")
            Record(original,"clarified");
    }
}
