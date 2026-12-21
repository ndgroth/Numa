using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial class StoryAction
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Discretion? Discretion { get; init; }
}

// The same public action can be performed differently. Neither action labels
// nor forecasts inspect the confidant's private choice on the sender's behalf.
public sealed record Discretion(string MessageId,string Kind,string Honour,string Exploit,string Betray)
{
    public int Temptation { get; init; }

    internal bool Eligible(Scene scene,Reading state) =>
        Correspondence.Confidence(state,MessageId,scene.ViewpointId)=="accepted" &&
        (Kind=="inspect" ? WorldRules.CanSense(scene,scene.ViewpointId,"sight") && !WorldRules.Active(state,"dark") :
            Correspondence.Latest(state,MessageId) is { } tip && Correspondence.CurrentTip(state,tip));

    private string? Decision(Reading state)
    {
        if (Kind=="inspect")
            return state.SocialHistory.FindLast(e=>e.Kind=="discretion" && e.Key==MessageId && e.EvidenceSource=="local" &&
                e.Revision<=state.Revision && e.Minute<=state.Minute)?.Response;
        var source=Correspondence.Latest(state,MessageId)!;
        var standing=SocialDynamics.Attitude(state,source.Recipient,source.Sender);
        int score=Temptation+standing.Resentment+standing.Suspicion-standing.Trust-standing.Loyalty-
            KnowledgeHistory.Reliability(state,source.Recipient,source.Sender,source.Topic);
        return score>=4 ? "betrayed" : score>=2 ? "exploited" : "honoured";
    }

    private string Wording(string? choice) => choice switch
    {
        "betrayed"=>Betray, "exploited"=>Exploit, _=>Honour
    };

    internal (string Passage,string? To) Resolve(Scene scene,Reading state,StoryAction action) =>
        (action.Passage+"\n\n"+Wording(Decision(state)),action.To);

    internal Reading Record(Scene scene,Reading before,Reading after)
    {
        var request=Correspondence.Latest(before,MessageId)!;
        var response=Decision(before);
        if (Kind=="decide")
            return after with { SocialHistory=[..after.SocialHistory,Correspondence.Disposition(after,request,response!,"local")] };
        var evidence=new CharacterMemory(scene.ViewpointId,scene.ViewpointId,"observed-detail",Wording(response),
            scene.Id,after.Revision) { ObservedAt=after.Minute };
        var observed=after with { CharacterMemories=[..after.CharacterMemories,evidence] };
        if (response is not ("betrayed" or "exploited")) return observed;
        return observed with { SocialHistory=[..observed.SocialHistory,
            Correspondence.Discovered(observed,request,response,evidence.Item)] };
    }
}

public static partial class Correspondence
{
    private static bool Confidential(MessageRecord? source) =>
        source is { SourceId:null,Confidence:"anonymous" or "private" };

    // The two participants learn about the agreement at different times.
    // Even an accepted agreement gives the sender no proof of compliance.
    public static string? Confidence(Reading state,string messageId,string viewer)
    {
        var source=Latest(state,messageId);
        if (source==null || !Confidential(source) ||
            source.Sender!=viewer && (source.Recipient!=viewer ||
                source.RecipientStatus is not ("understood" or "answered" or "forwarded"))) return null;
        return state.SocialHistory.FindLast(s=>s.Key==messageId && s.ActorId==viewer &&
            s.Kind is "confidence" or "discretion" or "confidence-discovered" &&
            s.Revision<=state.Revision && s.Minute<=state.Minute)?.Response ?? "pending";
    }

    private static SocialChange AgreementReceipt(Reading state,MessageRecord source,string actor,string answer) =>
        new(state.Revision,state.SceneId,source.Id,actor,actor==source.Sender ? source.Recipient : source.Sender,"confidence")
            { Minute=state.Minute,Response=answer=="accept" ? "accepted" : "declined" };

    internal static SocialChange Disposition(Reading state,MessageRecord source,string response,string medium) =>
        new(state.Revision,state.SceneId,source.Id,source.Recipient,source.Sender,"discretion")
            { Minute=state.Minute,Response=response,EvidenceSource=medium };

    internal static SocialChange Discovered(Reading state,MessageRecord source,string response,string proof) =>
        new(state.Revision,state.SceneId,source.Id,source.Sender,source.Recipient,"confidence-discovered")
        {
            Response=response,Minute=state.Minute,Detail=proof,
            Attitude=SocialDynamics.Adjust(SocialDynamics.Attitude(state,source.Sender,source.Recipient),
                trust:response=="betrayed" ? -2 : -1,suspicion:1)
        };

    private static string? KnownWriter(Reading state,MessageRecord source)
    {
        var origin=Source(state,source);
        return state.CharacterMemories.FindLast(m=>m.CharacterId==source.Recipient && m.ReportedBy==source.Sender &&
            m.EvidenceSource==origin && m.Revision<=state.Revision && KnowledgeHistory.LearnedMinute(state,m)<=state.Minute &&
            ReadingConcepts.Remembered(state,m))?.SubjectName;
    }

    // A dated tip can cease to be usable while the promise and any evidence
    // of what was done with it remain available to their respective observers.
    internal static bool CurrentTip(Reading state,MessageRecord tip) =>
        !(tip.ValidUntil <= state.Minute) && !Superseded(state,tip);

    private static bool Superseded(Reading state,MessageRecord source) =>
        source.EvidenceVersion is int version &&
        CorrectionHistory.Superseded(state,source.Recipient,Source(state,source),version,source.Topic);

    private static bool Authorised(BookEdition book,Scene scene,Reading state,MessageRecord source,MessageOperation op)
    {
        if (!Confidential(source)) return source.RecipientStatus is "understood" or "forwarded";
        var known=Confidence(state,source.Id,source.Recipient);
        if (op.Kind=="answer") return known=="pending" && op.Confidence is "accept" or "decline";
        if (known!="accepted" || op.Kind!="forward" || op.RecipientId==source.Sender) return false;
        var name=KnownWriter(state,source);
        if (op.Confidence=="betray") return name!=null && PassageSafety.Allows(book,scene,state,name);
        // A missing attribution cannot establish that the copy omits the
        // writer's name. Do not recover a forgotten name from the private cast.
        return op.Confidence=="anonymous" && source.Confidence=="anonymous" &&
            StoryEngine.NormalizeWords(name) is { Length: >0 } writer &&
            !(" "+StoryEngine.NormalizeWords(source.Text)+" ").Contains(" "+writer+" ",StringComparison.Ordinal);
    }

    // Only the return of a disclosed, identifiable copy counts as proof.
    // A copy without a name is never grounds to infer a breach.
    private static SocialChange? ReturnedCopy(Reading state,MessageRecord copy)
    {
        // Follow only unaltered copies, within the same depth limit as the
        // authored chain. A new answer starts a separate line of evidence.
        var link = copy;
        for (var depth = 0; depth < 16; depth++)
        {
            if (link.IsReply || link.SourceId is not { } id || Latest(state,id) is not { } parent ||
                parent.Recipient!=link.Sender) return null;
            if (link.Confidence=="betray")
            {
                if (!Confidential(parent) || parent.Sender!=copy.Recipient) return null;
                return Confidence(state,id,copy.Recipient) switch
                {
                    "accepted"=>Discovered(state,parent,"betrayed",copy.Text),
                    "pending"=>new(state.Revision,state.SceneId,id,parent.Sender,parent.Recipient,"confidence-copy")
                        { Minute=state.Minute,Detail=copy.Text },
                    _=>null
                };
            }
            if (link.Confidence!=null || parent.Text!=copy.Text) return null;
            link=parent;
        }
        return null;
    }

    private static SocialChange? ProofAfterAcceptance(Reading state,MessageRecord parent) =>
        state.SocialHistory.FindLast(e=>e.Revision<=state.Revision && e.Minute<=state.Minute && e.Key==parent.Id &&
            e.ActorId==parent.Sender && e.Kind=="confidence-copy") is { Detail: { } proof }
            ? Discovered(state,parent,"betrayed",proof) : null;
}
