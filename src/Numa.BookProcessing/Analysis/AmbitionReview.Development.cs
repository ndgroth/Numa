using Numa.Web.Services;

namespace Numa.BookStudio;

// Both interpretations are private possibilities. Their order follows the
// later opportunity, even when the people had opposite priority at first.
public sealed record AmbitionDevelopment(AmbitionChange First,AmbitionChange Second);
public sealed record AmbitionChange(string ActorId,StudioEvidence Evidence,string AfterSuccess,string AfterSetback,
    StudioEvidence? SuccessEvidence=null,StudioEvidence? SetbackEvidence=null);

internal static partial class AmbitionReview
{
    private const int DevelopmentVersion=2;
    private sealed record InterestEvidence(string Actor,string EarlierName,string EarlierEvidence,string LaterEvidence,
        string ProposedEarlierClaim,string ProposedLaterClaim,string ProposedLaterSupport);
    private sealed record Change(string Actor,string Evidence,string AfterSuccess,string AfterSetback);
    private sealed record DevelopmentProposal(Change First,Change Second);
    private sealed record DevelopmentReply(DevelopmentProposal? Development);
    private sealed record DevelopmentVerdict(string First,string Second,string FirstEarlier,string SecondEarlier,
        string FirstLater,string SecondLater,string FirstSuccess,string FirstSetback,string SecondSuccess,
        string SecondSetback,bool Distinct,bool Success,bool Setback,bool Independent,bool Compatible,bool Approved);

    private static Site? FindSite(Site[] sites,AmbitionPlan plan) =>
        sites.FirstOrDefault(s=>s.Origin.Viewpoint==plan.Viewpoint && s.Origin.Order==plan.Order);

    private static bool NewOpportunity(AmbitionPlan earlier,AmbitionPlan later) =>
        earlier.Viewpoint==later.Viewpoint && earlier.LaterOrder<later.Order && earlier.LaterChapter<later.Chapter &&
        StudioSource.Key(earlier.Resource)!=StudioSource.Key(later.Resource);

    private static bool CanDevelop(AmbitionPlan earlier,AmbitionPlan later) =>
        NewOpportunity(earlier,later) &&
        (earlier.First.ActorId==later.First.ActorId && earlier.Second.ActorId==later.Second.ActorId ||
         earlier.First.ActorId==later.Second.ActorId && earlier.Second.ActorId==later.First.ActorId) &&
        new[]{earlier.First,earlier.Second,later.First,later.Second}.DistinctBy(s=>StudioSource.Key(s.Aim)).Count()==4;

    private static bool ValidDevelopment(AmbitionPlan earlier,AmbitionPlan later,Site site,AmbitionDevelopment link,
        bool proposal=false)
    {
        bool Response(StudioEvidence evidence) =>
            Text(evidence.Quote,120) && Exact(site.Origin,site.Opening,evidence.Quote)==evidence &&
            !new[]{later.First.Evidence,later.Second.Evidence,later.Scarcity}.Any(p=>
                StudioSource.Key(p.Quote).Contains(StudioSource.Key(evidence.Quote),StringComparison.Ordinal));
        bool Valid(AmbitionChange change,AmbitionSide side) =>
            change is { Evidence:not null,AfterSuccess.Length:>=8,AfterSetback.Length:>=8 } &&
            change.ActorId==side.ActorId && Text(change.AfterSuccess) && Text(change.AfterSetback) &&
            site.People.FirstOrDefault(p=>p.Id==side.ActorId) is {} person &&
            Exact(site.Origin,site.Opening,change.Evidence.Quote)==change.Evidence &&
            Named(change.Evidence.Quote,person.Name) &&
            (proposal || change is { SuccessEvidence:{} success,SetbackEvidence:{} setback } &&
                Response(success) && Response(setback) &&
                StudioSource.Key(success.Quote)!=StudioSource.Key(setback.Quote));
        if (!Valid(link.First,later.First) || !Valid(link.Second,later.Second) ||
            StudioSource.Key(link.First.Evidence.Quote)==StudioSource.Key(link.Second.Evidence.Quote)) return false;

        return PrivateReadings(earlier,later,
            [link.First.AfterSuccess,link.First.AfterSetback,link.Second.AfterSuccess,link.Second.AfterSetback]);
    }

    private static async Task<AmbitionDevelopment?> DevelopAsync(AmbitionPlan earlier,AmbitionPlan later,
        Site[] sites,StudioModelCalls writer,StudioModelCalls critic,CancellationToken token)
    {
        var previous=FindSite(sites,earlier)!;
        var current=FindSite(sites,later)!;
        var first=Interest(later.First);
        var second=Interest(later.Second);
        var input=new
        {
            earlierResource=earlier.Resource,laterResource=later.Resource,
            earlierReturn=earlier.Return.Quote,laterReturn=later.Return.Quote,
            opening=current.Opening.Select(q=>q.Quote),first,second
        };
        var response=await writer.ReadAsync<DevelopmentReply>("character development",StoryTask.Prose,
            DevelopmentPrompt,input,row=>StudioSource.Require(row.Development==null || ResolveLink(row.Development)!=null,
                "Use the two local actors in order, exact evidence and separate private responses to each outcome."),
            token,maxTokens:910,singleAttempt:true,structured:true);
        if (response.Development is not {} proposal || ResolveLink(proposal) is not {} link) return null;
        var review=await critic.ReadAsync<DevelopmentVerdict>("character development review",StoryTask.Reasoning,
            DevelopmentReviewPrompt,new {input,proposal},_=>{},token,maxTokens:760,singleAttempt:true,structured:true);
        if (!(review is { Distinct:true,Success:true,Setback:true,Independent:true,Compatible:true,Approved:true } &&
            review.First==first.Actor && review.Second==second.Actor &&
            Cited(first.EarlierEvidence,review.FirstEarlier,first.EarlierName) &&
            Cited(second.EarlierEvidence,review.SecondEarlier,second.EarlierName) &&
            Cited(proposal.First.Evidence,review.FirstLater,first.Actor) &&
            Cited(proposal.Second.Evidence,review.SecondLater,second.Actor) &&
            new[]{review.FirstEarlier,review.SecondEarlier,review.FirstLater,review.SecondLater}
                .DistinctBy(StudioSource.Key).Count()==4)) return null;
        AmbitionChange Cite(AmbitionChange person,string success,string setback) => person with
        {
            SuccessEvidence=Exact(current.Origin,current.Opening,success),
            SetbackEvidence=Exact(current.Origin,current.Opening,setback)
        };
        var supported=new AmbitionDevelopment(Cite(link.First,review.FirstSuccess,review.FirstSetback),
            Cite(link.Second,review.SecondSuccess,review.SecondSetback));
        return ValidDevelopment(earlier,later,current,supported) ? supported : null;

        // Use the published names visible at each site. A name change or a
        // different priority order must never swap the actors' pasts.
        InterestEvidence Interest(AmbitionSide side)
        {
            var before=earlier.First.ActorId==side.ActorId ? earlier.First : earlier.Second;
            return new(current.People.Single(p=>p.Id==side.ActorId).Name,
                previous.People.Single(p=>p.Id==side.ActorId).Name,before.Evidence.Quote,side.Evidence.Quote,
                before.Claim,side.Claim,side.Assist);
        }

        AmbitionDevelopment? ResolveLink(DevelopmentProposal idea)
        {
            if (idea.First.Actor!=first.Actor || idea.Second.Actor!=second.Actor ||
                Exact(current.Origin,current.Opening,idea.First.Evidence) is not {} a ||
                Exact(current.Origin,current.Opening,idea.Second.Evidence) is not {} b) return null;
            var result=new AmbitionDevelopment(
                new(later.First.ActorId,a,idea.First.AfterSuccess,idea.First.AfterSetback),
                new(later.Second.ActorId,b,idea.Second.AfterSuccess,idea.Second.AfterSetback));
            return ValidDevelopment(earlier,later,current,result,proposal:true) ? result : null;
        }
    }
}
