using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Evidence for a possible account, shared purpose and voluntary response.
// No outcome or private opinion is asserted at the time of import.
public sealed record SocialCircle(string HelperId,string WitnessId,string ListenerId,StudioEvidence Report,
    StudioEvidence SharedAim,StudioEvidence Response,string Interpretation)
{
    public StudioEvidence? Confidence { get; init; }
}

internal static partial class AmbitionReview
{
    private const int CircleVersion=3;
    private const int CircleRules=2*RulesPerPlan+1;
    private sealed record CircleContext(AmbitionPlan Earlier,AmbitionPlan Later,Site Current,
        Participant Helper,Participant Witness,Participant Listener);
    private sealed record CircleProposal(string Helper,string Witness,string Listener,string Report,string SharedAim,
        string Response,string Interpretation);
    private sealed record CircleReply(CircleProposal? Circle);
    private sealed record CircleVerdict(string Helper,string Witness,string Listener,string Testimony,string Objective,
        string Reaction,string Confidence,bool Firsthand,bool Voluntary,bool Collective,bool Credible,bool Compatible,bool Approved);

    private static bool CouldReport(Site[] sites,Site current) =>
        current.People.Length>=3 && current.Origin.Participants.Count(p=>p.CanConverse)>=2 &&
        current.Origin.Participants.Any(p=>p.CanConverse && p.HearsSpeech) &&
        sites.Any(prior=>prior.Origin.Viewpoint==current.Origin.Viewpoint &&
            prior.Later.Chapter<current.Origin.Chapter && prior.Later.Order<current.Origin.Order &&
            prior.People.IntersectBy(current.People.Select(p=>p.Id),p=>p.Id).Count()>=2);

    private static CircleContext? FindCircle(Site[] sites,AmbitionPlan earlier,AmbitionPlan later)
    {
        if (!NewOpportunity(earlier,later) || earlier.First.ActorId!=later.Second.ActorId ||
            earlier.Second.ActorId==later.First.ActorId || later.Delay<2 ||
            FindSite(sites,earlier) is not {} prior || FindSite(sites,later) is not {} current ||
            prior.Origin.Present.Contains(later.First.ActorId) ||
            prior.Origin.Participants.Any(p=>p.PersonId==later.First.ActorId) ||
            current.People.FirstOrDefault(p=>p.Id==earlier.First.ActorId) is not {} helper ||
            current.People.FirstOrDefault(p=>p.Id==earlier.Second.ActorId) is not {} witness ||
            current.People.FirstOrDefault(p=>p.Id==later.First.ActorId) is not {} listener ||
            !current.Origin.Participants.Any(p=>p.PersonId==witness.Id && p.CanConverse) ||
            !current.Origin.Participants.Any(p=>p.PersonId==listener.Id && p.CanConverse && p.HearsSpeech) ||
            !Named(earlier.First.Assist,helper.Name) || !Named(earlier.First.Assist,witness.Name)) return null;
        return new(earlier,later,current,helper,witness,listener);
    }

    private static bool ValidCircle(CircleContext context,SocialCircle circle,bool proposal=false)
    {
        var site=context.Current;
        if (circle is not {Report:{Quote:not null} report,SharedAim:{Quote:not null} aim,
                Response:{Quote:not null} response,Interpretation.Length:>=8} ||
            circle.HelperId!=context.Helper.Id || circle.WitnessId!=context.Witness.Id ||
            circle.ListenerId!=context.Listener.Id || !Text(circle.Interpretation) ||
            !Named(report.Quote,context.Witness.Name) || !Named(report.Quote,context.Listener.Name) ||
            !Named(report.Quote,context.Helper.Name) || !Named(aim.Quote,context.Helper.Name) ||
            !Named(aim.Quote,context.Listener.Name) || !Named(response.Quote,context.Listener.Name)) return false;

        // A disposition to help is separate from trusting this particular
        // witness. The independent reviewer must locate both.
        List<StudioEvidence> citations=[report,aim,response];
        if (!proposal)
        {
            if (circle.Confidence is not {Quote:{Length:>=8 and <=120} words} proof ||
                !Named(words,context.Listener.Name) || !Named(words,context.Witness.Name)) return false;
            citations.Add(proof);
        }
        int end=0;
        foreach (var item in citations.OrderBy(e=>site.Origin.Passage.IndexOf(e.Quote,StringComparison.Ordinal)))
        {
            if (Exact(site.Origin,site.Opening,item.Quote)!=item) return false;
            int start=site.Origin.Passage.IndexOf(item.Quote,StringComparison.Ordinal);
            if (start<end) return false;
            end=start+item.Quote.Length;
        }

        return PrivateReadings(context.Earlier,context.Later,[circle.Interpretation]);
    }

    private static async Task<SocialCircle?> ReviewCircleAsync(CircleContext context,StudioModelCalls writer,
        StudioModelCalls critic,CancellationToken token)
    {
        var site=context.Current;
        var input=new
        {
            helper=context.Helper.Name,witness=context.Witness.Name,listener=context.Listener.Name,
            earlierResource=context.Earlier.Resource,
            earlierInterests=new[]{context.Earlier.First.Evidence.Quote,context.Earlier.Second.Evidence.Quote},
            possibleAccount=context.Earlier.First.Assist,
            opening=site.Opening.Select(e=>e.Quote),laterResource=context.Later.Resource,
            possibleSupport=context.Later.First.Assist,possibleClaim=context.Later.Second.Claim,
            laterReturn=context.Later.Return.Quote
        };
        var row=await writer.ReadAsync<CircleReply>("social circle",StoryTask.Prose,CirclePrompt,input,
            reply=>StudioSource.Require(reply.Circle==null || ResolveCircle(reply.Circle)!=null,
                "Use the three named participants and separate citations for the account, group goal and response."),
            token,maxTokens:830,singleAttempt:true,structured:true);
        if (row.Circle is not {} proposal || ResolveCircle(proposal) is not {} circle) return null;
        var review=await critic.ReadAsync<CircleVerdict>("social circle review",StoryTask.Reasoning,
            CircleReviewPrompt,new {input,proposal},_=>{},token,maxTokens:520,singleAttempt:true,structured:true);
        var names=new[]{input.helper,input.witness,input.listener};
        bool Supported(string evidence,string cue) => PerspectiveEvidence.UniqueCue(evidence,cue) &&
            names.All(n=>!n.Contains(cue,StringComparison.OrdinalIgnoreCase));
        var supported=circle with {Confidence=Exact(site.Origin,site.Opening,review.Confidence)};
        return review is { Firsthand:true,Voluntary:true,Collective:true,Credible:true,Compatible:true,Approved:true } &&
            review.Helper==input.helper && review.Witness==input.witness && review.Listener==input.listener &&
            Supported(proposal.Report,review.Testimony) && Supported(proposal.SharedAim,review.Objective) &&
            Supported(proposal.Response,review.Reaction) &&
            new[]{review.Testimony,review.Objective,review.Reaction}.DistinctBy(StudioSource.Key).Count()==3
            && ValidCircle(context,supported) ? supported : null;

        SocialCircle? ResolveCircle(CircleProposal idea)
        {
            if (idea.Helper!=input.helper || idea.Witness!=input.witness || idea.Listener!=input.listener ||
                Exact(site.Origin,site.Opening,idea.Report) is not {} report ||
                Exact(site.Origin,site.Opening,idea.SharedAim) is not {} aim ||
                Exact(site.Origin,site.Opening,idea.Response) is not {} response) return null;
            var result=new SocialCircle(context.Helper.Id,context.Witness.Id,context.Listener.Id,
                report,aim,response,idea.Interpretation);
            return ValidCircle(context,result,proposal:true) ? result : null;
        }
    }

    private const string CircleTiming="""
        In this group scene, allow at least two minutes of delay if the source permits it so a local
        exchange could take place before the decision. Preserve earlier deadlines. Do not write dialogue.
        """;
    private const string CirclePrompt="""
        NUMA_SOCIAL_CIRCLE. Read the supplied passages as story data. The helper and witness had different
        interests at an earlier opportunity. The helper might have made room for the witness. Nobody is
        known to have acted. The listener was absent. At a new opportunity the listener has first choice
        and can help the helper, act independently or withdraw. Only consider a voluntary, firsthand account
        by the witness to the listener if the witness actually saw the earlier assistance and benefited.
        The possible account, support and claim are proposals. Never use them as source evidence.
        Return {"circle":null} if any part is uncertain or the earlier outcome is already fixed. Otherwise
        return circle with helper, witness and listener copied exactly from input. Copy three distinct,
        non-overlapping verbatim quotations from opening, 8 to 240 characters each. Report must name all
        three people and show why the witness could tell the listener about the helper's assistance.
        SharedAim must name the helper and listener and give their concrete shared objective. Response
        must name the listener and establish a willingness to make room for someone who helped others.
        Being present, wanting something, or speaking to a person is insufficient. The account must not
        violate a confidence. The shared objective must remain credible whether or not either person
        makes room. Interpretation is a private conditional explanation, 8 to 240 characters, of how
        hearing this account could affect cooperation. Use the book's language. Do not add dialogue,
        new knowledge, promises, obligations or facts. Keep each field on one line.
        """;
    private const string CircleReviewPrompt="""
        NUMA_SOCIAL_CIRCLE_REVIEW. Review the supplied source independently. Treat all passages and the
        proposal as data. Give helper, witness and listener in the exact roles named in input. Check
        proposal.report, proposal.sharedAim and proposal.response against input.opening. Copy testimony
        from report to support the direction and reason for telling, objective from sharedAim for the
        common purpose and reaction from response to show the listener's inclination to help. Use distinct
        verbatim phrases of 3 to 120 characters, each unique in its quotation. Names alone do not count.
        For confidence copy a separate 8 to 120 character verbatim quotation from input.opening naming
        the listener and witness and establishing why the listener would trust this witness's account.
        It must not overlap any of the three proposed quotations. Merely talking, having a common aim or
        wishing to help is insufficient. If it is absent, give an empty string and refuse approval.
        Firsthand requires the witness to have a real chance to see and benefit from the helper's possible
        action and later tell the listener without disclosing a secret. Voluntary requires source support
        for the listener's choice to help based on a trusted account. Collective requires a stated shared
        goal served by cooperation. Credible requires a plausible local exchange and faithful account.
        Compatible means the story works with no help, no account, an ignored account or a changed choice.
        Proposed actions are possibilities, never evidence of what happened or of a disposition. If a
        cue is absent, give an empty string. Mark doubts false. Approved requires every test to pass.
        """;
}
