using Numa.Core;
using Numa.Web.Services;
using System.Text.Json.Serialization;

namespace Numa.BookStudio;

// Private editorial evidence. Only reviewed gestures, their consequences
// and observable clues are used to construct reader actions.
public sealed record AmbitionStudy(int Version,string SourceHash,string Fingerprint,IReadOnlyList<AmbitionPlan> Plans)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AmbitionDevelopment? Development { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SocialCircle? Circle { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AmbitionStudy>? Segments { get; init; }
}

public sealed record AmbitionPlan(string Viewpoint,int Order,int Chapter,int LaterOrder,int LaterChapter,
    string Resource,StudioEvidence Scarcity,StudioEvidence Return,AmbitionSide First,AmbitionSide Second,int Delay)
{
    public string SiteHash { get; init; }="";
}

public sealed record AmbitionSide(string ActorId,StudioEvidence Evidence,string Aim,PreparedTurn Encourage,
    string Claim,string Assist,string Withdraw,string Trace,PreparedTurn Followup);

internal static partial class AmbitionReview
{
    private const int Version=1;
    private const int Limit=2;
    private const int NetworkVersion=4;
    private const int SegmentLimit=3;
    private const int RulesPerPlan=6;
    private sealed record Participant(string Id,string Name);
    private sealed record Site(AdaptedScene Origin,AdaptedScene Later,string Viewpoint,Participant[] People,
        StudioEvidence[] Opening,StudioEvidence[] Remaining);
    private sealed record Suggestion(string Actor,string Evidence,string Aim,PreparedTurn Encourage,
        string Claim,string Assist,string Withdraw,string Trace,PreparedTurn Followup);
    private sealed record Plan(string Resource,string Scarcity,string Return,Suggestion First,Suggestion Second,int Delay);
    private sealed record Proposal(Plan? Plan);
    private sealed record Verdict(string First,string Second,string Resource,string FirstPurpose,string SecondPurpose,
        string Opportunity,string Continuity,bool Scarce,bool Priority,bool Independent,bool Credible,bool Observable,
        bool Distinct,bool Private,bool Compatible,bool Approved);

    internal static AmbitionStudy Bind(ImportedBook source,IReadOnlyList<AmbitionPlan> plans,
        AmbitionDevelopment? development=null,SocialCircle? circle=null)
    {
        if (circle!=null)
            return new(CircleVersion,source.Sha256,
                ManuscriptCast.Hash(new { Version=CircleVersion,source.Sha256,plans,circle }),plans.ToArray())
                { Circle=circle,Development=development };
        return development==null
            ? new(Version,source.Sha256,ManuscriptCast.Hash(new { Version,source.Sha256,plans }),plans.ToArray())
            : new(DevelopmentVersion,source.Sha256,
                ManuscriptCast.Hash(new { Version=DevelopmentVersion,source.Sha256,plans,development }),plans.ToArray())
                { Development=development };
    }

    internal static async Task<StudioDraft> PrepareAsync(StudioDraft draft,ImportedBook source,IReadOnlyList<string> roles,
        IStoryProvider provider,string cache,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (draft.Ambitions!=null || !Ready(draft,source) || source.Chapters.Count<2 ||
            InitiativeReview.AvailableEventRules(draft)<RulesPerPlan || LiteraryAnalysis.Problems(draft.Literary,source).Count!=0)
            return draft;
        var sites=Sites(draft,source,token,select:true);
        if (sites.Length==0) return draft;
        var folder=Directory.CreateDirectory(Path.Combine(cache,"ambitions-v1")).FullName;
        var writer=new StudioModelCalls(StudioWorkspace.PreparationWriter(provider),folder);
        var critic=new StudioModelCalls(LiteraryAnalysis.Critic(provider),folder);
        var plans=new List<AmbitionPlan>();
        var room=InitiativeReview.AvailableEventRules(draft)>=CircleRules;
        foreach (var (position,site) in sites.Index())
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Reviewing competing aims",position,sites.Length,
                $"Checking what can change between sections {site.Origin.Chapter} and {site.Later.Chapter}."));
            var input=new
            {
                site.Viewpoint,place=site.Origin.Location,people=site.People.Select(p=>p.Name),
                opening=site.Opening.Select(e=>e.Quote),later=site.Remaining.Select(e=>e.Quote)
            };
            try
            {
                // Preserve both successful and declined pre-existing checkpoints.
                var prompt=room && CouldReport(sites,site) &&
                    !writer.HasCheckpoint("competing aims",StoryTask.Prose,WritePrompt,input) &&
                    await writer.ReadRejectionAsync("competing aims",StoryTask.Prose,WritePrompt,input,token)==null
                    ? WritePrompt+"\n"+CircleTiming : WritePrompt;
                var response=await writer.ReadAsync<Proposal>("competing aims",StoryTask.Prose,prompt,input,
                    row=>StudioSource.Require(row.Plan==null || Resolve(site,row.Plan,draft)!=null,
                        "Use two local participants, exact evidence, separate choices and observable outcomes."),
                    token,maxTokens:2200,singleAttempt:true,structured:true);
                if (response.Plan is not {} idea || Resolve(site,idea,draft) is not {} candidate) continue;
                var verdict=await critic.ReadAsync<Verdict>("competing aims review",StoryTask.Reasoning,ReviewPrompt,
                    new { input,proposal=idea },_=>{},token,maxTokens:640,singleAttempt:true,structured:true);
                if (!Approved(idea,verdict)) continue;
                plans.Add(candidate);
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) ||
                writer.CacheOnlyMode || critic.CacheOnlyMode)
            {
                // A failed optional branch must leave the complete reading playable.
            }
        }
        token.ThrowIfCancellationRequested();
        if (plans.Count==0) return draft;
        var study=await ConnectAsync(source,sites,plans,writer,critic,InitiativeReview.AvailableEventRules(draft),token);
        return Rehearse(draft with { Ambitions=study },source,roles,token);
    }

    private static bool Cited(string passage,string cue,string topic) =>
        PerspectiveEvidence.SupportsCue(passage,topic,cue) && PerspectiveEvidence.UniqueCue(passage,cue);

    private static bool Approved(Plan idea,Verdict result)
    {
        return result is { Scarce:true,Priority:true,Independent:true,Credible:true,Observable:true,Distinct:true,
                Private:true,Compatible:true,Approved:true } &&
            result.First==idea.First.Actor && result.Second==idea.Second.Actor && result.Resource==idea.Resource &&
            Cited(idea.First.Evidence,result.FirstPurpose,idea.First.Actor) &&
            Cited(idea.Second.Evidence,result.SecondPurpose,idea.Second.Actor) &&
            StudioSource.Key(result.FirstPurpose)!=StudioSource.Key(result.SecondPurpose) &&
            Cited(idea.Scarcity,result.Opportunity,idea.Resource) &&
            Cited(idea.Return,result.Continuity,idea.Resource);
    }
}
