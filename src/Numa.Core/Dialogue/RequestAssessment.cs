namespace Numa.Core;

// An assessment can narrow a voluntary response. It can never grant a
// capability, accept a request, publish a private reason or perform an act.
internal sealed record RequestAssessment(SocialDecision Decision,string Constraint);

public static partial class ProfileTimeline
{
    internal static RequestAssessment? AssessRequest(BookEdition book,Scene scene,Reading state,
        ScenePerson partner,string words)
    {
        var actor=partner.Id;
        var other=scene.ViewpointId;
        if (book.FormatVersion<BookEdition.DeliberationFormat || state.SceneId!=scene.Id ||
            state.Revision==0 || state.Turns.Count!=state.Revision || state.Branch!=null ||
            scene.Interventions.Count!=0 || !ReaderIntentions.Available(scene,state) ||
            ReaderIntentions.Freedom(state)!=NarrativeFreedom.Free ||
            !AuthorialIntegrity.CanConverse(book,scene,actor) || !SocialInteractions.Identified(scene,state,partner) ||
            !ExchangeReceipt.DirectDelivery(state.CharacterMemories,state.Revision,scene.Id,state.Minute,other,actor,words) ||
            SpeechAppraisal.Interpret(words) is not { Act:"request" or "proposition" or "demand" or "bargain" } request)
            return null;
        if (request.Framing=="leverage" || request.Topic=="intimacy" ||
            ResponseIndex.Stopped(book,scene,state,actor,request.Topic))
            return new(SocialDecision.Decline,"boundary");
        foreach (var rule in scene.Exchanges ?? [])
        {
            if (rule.TargetId!=actor || rule.Act!=request.Act ||
                !SceneContinuity.Passage(scene,state).Contains(rule.Cue,StringComparison.Ordinal)) continue;
            if (rule.Appraisal is {Capability:{} means} appraisal && appraisal.Claimed(words) &&
                means.Evaluate(book,scene,state,actor).KnownBlocked)
                return new(SocialDecision.Decline,"known limitation");
        }
        var aim=scene.VoiceFor(actor)?.Aim ?? CharacterDeliberation.Policy(scene,actor,other)?.Aim;
        if (aim=="distance") return new(SocialDecision.Decline,"distance");
        if (aim=="protect" && KnowledgeHistory.InCompany(scene,state,actor,other))
            return new(SocialDecision.Defer,"privacy");
        if (!CanConsider(book,state,actor,other,out _)) return null;
        if (Projects(book,state,actor,other).Any(p=>p.UnderPressure(state.Minute)))
            return new(SocialDecision.Defer,"existing obligation");
        if (Expectation(book,state,actor,other) is {Confidence:>=60,Expected:"a need for caution" or "pressure"} ||
            Interpretations(book,state,actor,other).Any(i=>i.Revision<state.Revision &&
                i is {Impulse:"verify",Status:"reinforced",Confidence:>=60}))
            return new(SocialDecision.WeighRisk,"previous conduct");
        // A recent difficult negotiation with another participant can
        // temper a fresh appeal. Neither the person nor the subject transfers.
        if (Timeline(book,state,actor).LastOrDefault(a=>a.Kind=="peer conversation") is
            { Result:"refused" or "doubted" or "conflicted" } peer && peer.Revision<state.Revision &&
            state.Minute-peer.Minute is >=0 and <=15)
            return new(SocialDecision.Clarify,"recent exchange");
        return null;
    }
}
