using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.BookStudio;

internal static partial class LiterarySpecialists
{
    internal sealed record Opinion(int Earlier,int Later,string Interpretation,string Alternative,string Tendency)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ThemeEvidence? Assessment { get; init; }
    }
    private sealed record Answer(Opinion? Finding,string? Request=null);
    internal sealed record Judgement(string Decision,int Earlier,int Later,string Tendency,string Reason);
    private sealed record Verdict(int Choice,int Earlier,int Later,string Reason);
    private const int RecoveryLimit=2;
    private const int DisputeLimit=2;

    // Restrict a structured decoder to the actual numbered menu. It can
    // still decline or ask for evidence. Validation remains authoritative
    // for cached and unstructured replies.
    private static JsonElement ProposalSchema(Focus focus,bool initial)
    {
        static object Number(int count) => new {type="integer",@enum=Enumerable.Range(1,count)};
        var empty=new {type="null"};
        var text=new {type="string"};
        object allowed=initial && !focus.SourceOnly && focus.Other!=null
            ? text : new {type="string",@enum=new[]{"none"}};
        var opinion=new
        {
            type="object",additionalProperties=false,
            properties=new {earlier=Number(focus.First.Count),later=Number(focus.Last.Count),
                interpretation=text,alternative=text,tendency=allowed},
            required=new[]{"earlier","later","interpretation","alternative","tendency"}
        };
        object request=initial
            ? new {anyOf=new object[]{new {type="string",@enum=new[]{"before","between","after"}},empty}}
            : empty;
        return JsonSerializer.SerializeToElement(new
        {
            type="object",additionalProperties=false,
            properties=new {finding=new {anyOf=new object[]{opinion,empty}},request},
            required=new[]{"finding","request"}
        });
    }

    internal static async Task<StudioDraft> PrepareAsync(StudioDraft draft,ImportedBook source,IReadOnlyList<string> roles,
        IStoryProvider provider,string cache,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Ready(draft,source) || draft.Specialists!=null && Valid(draft,source)) return draft;
        var clean=draft with {Specialists=null};
        var selected=Select(clean,source,token);
        if (selected.Length==0) return clean;
        var (updated,study)=await ReadPairsAsync(clean,source,provider,cache,progress,token,selected);
        var result=updated with { Specialists=study };
        if (!Valid(result,source)) return clean;
        return SpecialistPlay.Rehearse(result,source,roles,token);
    }

    private static async Task<(StudioDraft Draft,SpecialistStudy Study)> ReadPairsAsync(StudioDraft clean,
        ImportedBook source,IStoryProvider provider,string cache,IProgress<StudioProgress>? progress,
        CancellationToken token,Focus[] selected,IReadOnlyList<string>? disciplines=null)
    {
        var folder=Directory.CreateDirectory(Path.Combine(cache,disciplines==null ? "readers-v2" : "themes-v1")).FullName;
        var writer=new StudioModelCalls(StudioWorkspace.PreparationWriter(provider),folder);
        var critic=new StudioModelCalls(LiteraryAnalysis.Critic(provider),folder);
        var routing=EditorialOrchestration.Create(provider,clean,source,cache,progress);
        var findings=new List<SpecialistFinding>();
        var assignments=new List<SpecialistAssignment>();
        var evidence=new EvidenceRequests(clean,source,token);
        int retries=0,disputes=0;
        foreach (var (position,focus) in selected.Index())
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new(focus.Pair==null ? "Specialist readings" : "Theme review",position,selected.Length,
                $"Checking {focus.Area} in sections {focus.Earlier.Chapter} and {focus.Later.Chapter}."));
            object Input(SpecialistContext? context)=>focus.Pair!=null ? new
            {
                focus.Area,question=ThemeQuestion(focus.Area),sharedNames=SharedNames(focus),
                earlier=Excerpt(focus.Earlier,Cues(focus.First[0])),later=Excerpt(focus.Later,Cues(focus.Last[0])),
                crossCheck=focus.Pair.CrossCheck is {} other ? new {other.Chapter,text=other.Evidence.Quote} : null,
                additional=context==null ? null : new {context.Chapter,text=context.Evidence.Quote}
            } : new
            {
                focus.Area,viewpoint=focus.Name,participant=focus.Other?.Name,
                earlier=Excerpt(focus.Earlier,focus.First),later=Excerpt(focus.Later,focus.Last),
                additional=context==null ? null : new {context.Chapter,text=context.Evidence.Quote}
            };
            string outcome="invalid";
            string? request=null;
            SpecialistContext? context=null;
            var input=Input(null);
            var lens="\n"+(focus.SourceOnly && focus.Area=="relationships" ? SocialBrief : Lens(focus.Area))+
                (focus.SourceOnly ? "\n"+SourceBrief : "");
            bool theme=focus.Pair!=null;
            if (theme)
            {
                lens="\n"+EvidenceBrief+"\n"+ThemeLens(focus.Area);
                // Context may suggest a referent without supplying a citable name.
                if (SharedNames(focus).Length==0)
                    lens+="\nNo repeated capitalized name found. If unnamed, use subject \"\" and answer unknown. "+
                        "Select a phrase number from each side. Do not copy words.";
            }
            bool recovered=false;
            try
            {
                Answer answer;
                try
                {
                    answer=theme ? await ProposeThemeAsync(writer,focus,input,lens,source,token,initial:true)
                        : await writer.ReadAsync<Answer>("specialist reading",StoryTask.Prose,ReadBrief+lens,input,
                        a=>StudioSource.Require(a.Finding==null ? a.Request is null or "before" or "between" or "after"
                            : a.Request==null && Formatted(focus,a.Finding),
                            "Choose two phrases in range and supply both readings."),token,
                        maxTokens:620,responseSchema:ProposalSchema(focus,true),singleAttempt:true);
                }
                catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) &&
                    retries<RecoveryLimit)
                {
                    retries++;
                    recovered=true;
                    answer=theme ? await ProposeThemeAsync(writer,focus,input,lens,source,token,retry:true)
                        : await writer.ReadAsync<Answer>("specialist format recovery",StoryTask.Prose,RecoveryBrief+lens,input,
                        a=>StudioSource.Require(a.Request==null && (a.Finding==null ||
                            a.Finding.Tendency=="none" && Formatted(focus,a.Finding)),
                            "Use a short pair of readings and the original phrase numbers."),token,
                        maxTokens:340,responseSchema:ProposalSchema(focus,false),singleAttempt:true);
                }
                if (answer.Request!=null)
                {
                    request=answer.Request;
                    if (evidence.Exhausted) { outcome="limit"; continue; }
                    context=evidence.Find(focus,request);
                    if (context==null) { outcome="missing"; continue; }
                    input=Input(context);
                    answer=theme ? await ProposeThemeAsync(writer,focus,input,lens,source,token)
                        : await writer.ReadAsync<Answer>("specialist reassessment",StoryTask.Prose,
                        ReadBrief+lens+"\n"+FurtherBrief,input,
                        a=>StudioSource.Require(a.Request==null && (a.Finding==null ||
                            a.Finding.Tendency=="none" && Formatted(focus,a.Finding)),
                            "Use only the original phrases. No further requests."),token,
                        maxTokens:620,responseSchema:ProposalSchema(focus,false),singleAttempt:true);
                }
                if (answer.Finding is not {} idea) { outcome="declined"; continue; }
                if (!Fits(focus,idea)) { outcome="unsupported"; continue; }
                if (theme)
                {
                    var review=await ChallengeAsync(critic,focus,input,lens,token);
                    var test=new ThemeAssessment(idea.Assessment!,review.Assessment.Evidence(focus));
                    if (test.Decision=="supported" && !DetailsCited(true,focus.First[0],focus.Last[0],
                        idea.Interpretation,idea.Alternative,review.Reason)) { outcome="unsupported"; continue; }
                    var dispute=!test.Agrees && test.Decision=="ambiguous";
                    findings.Add(new(focus.Area,focus.Viewpoint,null,focus.Earlier.Order,focus.Later.Order,
                        focus.Earlier.Chapter,focus.Later.Chapter,focus.Pair!.Earlier,focus.Pair.Later,
                        idea.Interpretation,idea.Alternative,test.Decision,review.Reason,null)
                        { Recovered=recovered,Disputed=dispute,Resolution=dispute ? "unresolved" : null,
                            SourceOnly=true,Supplemented=context!=null,Assessment=test });
                    outcome="reviewed";
                    continue;
                }
                var check=await critic.ReadAsync<Judgement>("specialist source review",StoryTask.Reasoning,
                    CheckBrief+lens,new {input,proposal=idea},
                    j=>StudioSource.Require(j.Decision is "primary" or "alternative" or "ambiguous" or "withheld" &&
                        Text(j.Reason),"Give a source judgement with a short reason."),token,
                    maxTokens:460,structured:true,singleAttempt:true);

                bool same=idea.Earlier==check.Earlier && idea.Later==check.Later;
                bool disputed=check.Decision is "ambiguous" or "alternative" || !same && check.Decision=="primary";
                string decision=check.Decision=="withheld" ? "withheld" : disputed ? "ambiguous" : "supported";
                string? resolution=disputed ? "unresolved" : null;
                string reason=check.Reason;
                if (disputed && same && routing!=null && disputes++<DisputeLimit)
                {
                    var independent=await ResolveAsync(routing,focus,input,idea,token);
                    if (independent!=null)
                    {
                        resolution=independent.Value.Resolution;
                        reason=independent.Value.Reason;
                        decision="supported";
                    }
                }
                if (decision=="supported" && !DetailsCited(false,focus.First[idea.Earlier-1],focus.Last[idea.Later-1],
                        idea.Interpretation,idea.Alternative,reason))
                {
                    decision=disputed ? "ambiguous" : "withheld";
                    resolution=disputed ? "unresolved" : null;
                    reason="A name in the reading or judgement is missing from the two selected phrases.";
                }
                var tendency=decision=="supported" && !disputed && !recovered && !focus.SourceOnly && context==null &&
                    idea.Tendency==check.Tendency && ResponsePolicy.ValidAim(check.Tendency)
                    ? check.Tendency : null;
                findings.Add(new(focus.Area,focus.Viewpoint,focus.Other?.Id,focus.Earlier.Order,focus.Later.Order,
                    focus.Earlier.Chapter,focus.Later.Chapter,
                    new(focus.Earlier.Evidence.ParagraphId,focus.First[idea.Earlier-1]),
                    new(focus.Later.Evidence.ParagraphId,focus.Last[idea.Later-1]),
                    idea.Interpretation,idea.Alternative,decision,reason,tendency)
                    { Recovered=recovered,Disputed=disputed,Resolution=resolution,
                        SourceOnly=focus.SourceOnly,Supplemented=context!=null });
                outcome="reviewed";
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) ||
                writer.CacheOnlyMode || critic.CacheOnlyMode)
            {
                outcome=StudioModelCalls.IsInvalidReply(ex,true) ? "invalid" : "uncached";
            }
            finally
            {
                assignments.Add(new(focus.Area,focus.Earlier.Chapter,focus.Later.Chapter,outcome,request,context)
                    { Pair=focus.Pair });
            }
        }
        token.ThrowIfCancellationRequested();
        if (routing!=null && disputes>0) clean=await routing.AttachAsync(clean,token);
        var study=Bind(source,findings,selected.Length,findings.Count(f=>f.Recovered),findings.Count(f=>f.Disputed),
            assignments,disciplines);
        return (clean,study);
    }

    private static object Excerpt(LiteraryDirection.RouteMoment moment,IReadOnlyList<string> phrases) =>
        new { moment.Chapter,context=moment.Evidence.Quote,phrases=phrases.Select((text,i)=>new {number=i+1,text}).ToArray() };

    private static bool Formatted(Focus focus,Opinion idea) =>
        idea.Earlier>=1 && idea.Earlier<=focus.First.Count && idea.Later>=1 && idea.Later<=focus.Last.Count &&
        (focus.Pair==null ? idea.Assessment==null : TestValid(idea.Assessment,focus.First[0],focus.Last[0])) &&
        Text(idea.Interpretation) && Text(idea.Alternative) &&
        (idea.Tendency=="none" || ResponsePolicy.ValidAim(idea.Tendency));

    private static bool Fits(Focus focus,Opinion idea)
    {
        if (idea.Tendency!="none" && (focus.Other==null || focus.SourceOnly)) return false;
        string first=focus.First[idea.Earlier-1],last=focus.Last[idea.Later-1];
        return Grounded(focus.Area,focus.Name,first,last,idea.Interpretation,idea.Alternative) &&
            (focus.Other==null || Exchange(focus.Earlier,first,focus.Name,focus.Other.Name) &&
                Exchange(focus.Later,last,focus.Name,focus.Other.Name));
    }

    // A separate budgeted adjudicator receives only the two source passages
    // and two anonymous alternatives, without either previous judgement.
    private static async Task<(string Resolution,string Reason)?> ResolveAsync(EditorialOrchestration router,
        Focus focus,object input,Opinion idea,CancellationToken token)
    {
        bool reversed=(ManuscriptCast.Hash(new {focus.Area,focus.Earlier.Evidence,other=focus.Later.Evidence})[0]&1)!=0;
        var first=reversed ? idea.Alternative : idea.Interpretation;
        var second=reversed ? idea.Interpretation : idea.Alternative;
        var remit=focus.Area=="relationships" ? SocialBrief : Lens(focus.Area);
        var request=await router.RequestAsync<Verdict>(focus.Viewpoint,focus.Later.Chapter,
            "independent specialist comparison","Two plausible readings differ on the same passages.",
            StoryTask.Reasoning,ResolveBrief+"\n"+remit+(focus.SourceOnly ? "\n"+SourceBrief : ""),new {input,first,second},430,
            j=>StudioSource.Require(j.Choice is >=0 and <=2 && Text(j.Reason),
                "Choose one interpretation or leave the question open."),token);
        if (request.Value is not {Choice:1 or 2} verdict ||
            verdict.Earlier!=idea.Earlier || verdict.Later!=idea.Later)
        {
            if (request.Value!=null) router.Complete(request.Index,"The question remains open.",0);
            return null;
        }
        router.Complete(request.Index,"Independent comparison supported one interpretation.",1);
        return ((verdict.Choice==1)!=reversed ? "primary" : "alternative",verdict.Reason);
    }
}
