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
        (Kind!="inspect" || WorldRules.CanSense(scene,scene.ViewpointId,"sight") && !WorldRules.Active(state,"dark"));

    private string? Decision(Reading state)
    {
        if (Kind=="inspect")
            return state.SocialHistory.FindLast(e=>e.Kind=="discretion" && e.Key==MessageId && e.EvidenceSource=="local" &&
                e.Revision<=state.Revision && e.Minute<=state.Minute)?.Response;
        var source=state.SocialHistory.FindLast(e=>e.Message?.Id==MessageId && e.Revision<=state.Revision)!.Message!;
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
        var request=before.SocialHistory.FindLast(e=>e.Message?.Id==MessageId && e.Revision<=before.Revision)!.Message!;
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
            m.EvidenceSource==origin && m.Revision<=state.Revision &&
            ReadingConcepts.Remembered(state,m))?.SubjectName;
    }

    private static bool Authorised(BookEdition book,Scene scene,Reading state,MessageRecord source,MessageOperation op)
    {
        if (!Confidential(source)) return source.RecipientStatus is "understood" or "forwarded";
        var known=Confidence(state,source.Id,source.Recipient);
        if (op.Kind=="answer") return known=="pending" && op.Confidence is "accept" or "decline";
        if (known!="accepted" || op.Kind!="forward" || op.RecipientId==source.Sender) return false;
        var name=KnownWriter(state,source);
        if (op.Confidence=="betray") return name!=null && PassageSafety.Allows(book,scene,state,name);
        return op.Confidence=="anonymous" && source.Confidence=="anonymous" &&
            (name==null || !(" "+StoryEngine.NormalizeWords(source.Text)+" ")
                .Contains(" "+StoryEngine.NormalizeWords(name)+" ",StringComparison.Ordinal));
    }

    // Only the return of a disclosed, identifiable copy counts as proof.
    // A copy without a name is never grounds to infer a breach.
    private static SocialChange? ReturnedCopy(Reading state,MessageRecord copy)
    {
        if (copy.IsReply || copy.SourceId==null || Latest(state,copy.SourceId) is not
            { Confidence:"betray",SourceId:{ } id } leaked || Latest(state,id) is not { } original ||
            original.Sender!=copy.Recipient || original.Recipient!=leaked.Sender) return null;
        return Confidence(state,id,copy.Recipient) switch
        {
            "accepted"=>Discovered(state,original,"betrayed",copy.Text),
            "pending"=>new(state.Revision,state.SceneId,id,original.Sender,original.Recipient,"confidence-copy")
                { Minute=state.Minute,Detail=copy.Text },
            _=>null
        };
    }

    private static SocialChange? ProofAfterAcceptance(Reading state,MessageRecord parent) =>
        state.SocialHistory.FindLast(e=>e.Revision<=state.Revision && e.Key==parent.Id &&
            e.ActorId==parent.Sender && e.Kind=="confidence-copy") is { Detail: { } proof }
            ? Discovered(state,parent,"betrayed",proof) : null;
}
