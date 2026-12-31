using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class StoryWriter
{
    private sealed record ReadConduct : IAgentQuestion<string?>;
    private sealed record CheckPattern : IAgentQuestion<ReaderExpectation?>;
    private sealed record CheckAppeal : IAgentQuestion<string?>;
    private sealed record OtherActivity : IAgentQuestion<bool>;
    private sealed record PriorContact : IAgentQuestion<bool>;
    private sealed record ResumeConversation : IAgentQuestion<string?>;

    // Questions carry no participant IDs or text. The one authorized
    // listener and the delivered line are bound when the routes are opened.
    private static void RegisterListener(AgentBus bus,BookEdition book,Scene scene,Reading state,
        ScenePerson partner,string words)
    {
        var actor=partner.Id;
        var reader=scene.ViewpointId;
        var timeline=new Lazy<IReadOnlyList<IndependentActivity>>(()=>ProfileTimeline.Timeline(book,state,actor));
        bus.Handle<ReadConduct,string?>(AgentDirectory.ReadConduct,
            async (listener,_,ct)=>
            {
                var views=ProfileTimeline.Interpretations(book,state,actor,reader);
                var pattern=await listener.AskAsync(new CheckPattern(),ct);
                if (pattern?.Status=="challenged" || views.Any(v=>v.Status=="reconsidered"))
                    return "Allow a change of tone. Do not assume the speaker will repeat an earlier choice.";
                return views.FirstOrDefault() is {Status:"reinforced",Impulse:"verify" or "pause"} ?
                    "Keep the answer measured and avoid guessing at intentions." : null;
            });
        bus.Handle<CheckPattern,ReaderExpectation?>(AgentDirectory.CheckPattern,
            (_,_,_)=>ValueTask.FromResult(ProfileTimeline.Expectation(book,state,actor,reader)));
        bus.Handle<CheckAppeal,string?>(AgentDirectory.CheckAppeal,
            async (assessment,_,ct)=>
            {
                var recent=await assessment.AskAsync(new OtherActivity(),ct);
                return ProfileTimeline.AssessRequest(book,scene,state,partner,words)?.Decision switch
                {
                    SocialDecision.Decline or SocialDecision.Withdraw=>"Maintain the boundary. Do not imply agreement.",
                    SocialDecision.Defer=>"Leave the request open without a promise or explanation.",
                    SocialDecision.WeighRisk=>"Ask about the consequences before going further.",
                    SocialDecision.Clarify=>"Ask for the detail needed to understand the request.",
                    _ when recent=>"Use a short reply without referring to anything outside this exchange.",
                    _=>null
                };
            });
        bus.Handle<OtherActivity,bool>(AgentDirectory.OtherActivity,
            async (clock,_,ct)=>timeline.Value.TakeLast(4)
                .Any(a=>a.Minute<=state.Minute && state.Minute-a.Minute<=15 && a.Kind!="peer conversation") ||
                await clock.AskAsync(new PriorContact(),ct));
        bus.Handle<PriorContact,bool>(AgentDirectory.PriorContact,
            (_,_,_)=>ValueTask.FromResult(timeline.Value.TakeLast(4)
                .Any(a=>a.Kind=="peer conversation" && a.Result is "refused" or "conflicted" or "doubted" &&
                    state.Minute-a.Minute is >=0 and <=15)));
        bus.Handle<ResumeConversation,string?>(AgentDirectory.ResumeConversation,
            (_,_,_)=>ValueTask.FromResult(SocialInteractions.Conversation(book,scene,state,actor)?.Stage switch
            {
                "refused" or "renewed pressure"=>"Do not reopen a refusal or imply a change of mind.",
                "clarifying"=>"Address the clarification without repeating a question already answered.",
                "signal" or "silence"=>"Do not attribute words or assent to an earlier pause or signal.",
                _=>null
            }));
    }
}
