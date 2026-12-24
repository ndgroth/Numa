using System.Text.Json;
using Numa.Web.Services;

namespace Numa.BookStudio;

internal static partial class AlternativeHistories
{
    internal const int ReconstructionVersion = 3;
    internal const int ChapterLimit = 384;
    private const int PlanVersion = 1;
    private const int BatchLimit = 6;
    private const int PendingLimit = 8;

    private sealed record Payoff(int FromChapter,string Consequence,PreparedTurn Followup);
    private sealed record DraftStep(int Chapter,PreparedTurn Forward,int Minutes=0,string? Title=null,
        string? Passage=null,PreparedTurn? Investigate=null,PreparedTurn? Decision=null,Payoff? Payoff=null);
    private sealed record Batch(List<DraftStep> Steps);
    private sealed record FinalDecision(PreparedTurn CarryOn,string Closing,CitedEnding Settle,CitedEnding? Recall=null);
    private sealed record Conclusion(FinalDecision? Ending);
    private sealed record Review(bool Chronology,bool Independent,bool Consistent,bool Cited,bool Safe,bool Earned)
    {
        internal bool Approved => Chronology && Independent && Consistent && Cited && Safe && Earned;
    }

    private static ChapterPlan[] SelectedChapters(IReadOnlyList<ChapterPlan> plan,int hinge,int limit)
    {
        // Reserve space after the turning point even on books with thousands
        // of sections. Never skip a leg to jump into a different location.
        var candidates=plan.Where(p=>p.Treatment!="unknown").ToArray();
        var earlier=candidates.Where(p=>p.Chapter<hinge).Take(limit-1).ToArray();
        return [..earlier,..candidates.Where(p=>p.Chapter>hinge).Take(limit-earlier.Length)];
    }

    private static async Task<(HistoryContinuation? Trail,int Unverified)> ReconstructAsync(StudioDraft draft,AlternativeHistory path,
        IReadOnlyList<ChapterPlan> chapters, StudioModelCalls writer, StudioModelCalls critic,
        IProgress<StudioProgress>? progress,CancellationToken token,int limit)
    {
        var route=draft.Scenes.Where(s=>s.Viewpoint==path.Viewpoint).ToDictionary(s=>s.Order);
        var selected=SelectedChapters(chapters,path.LaterChapter,limit);
        var participants=selected.ToDictionary(p=>p.Chapter);
        var steps=new List<DraftStep>();
        var story=path.Story;
        int verified=0, failed=0, closedMinutes=0;
        var pending=new List<DraftStep>();
        var premise=new
        {
            story.Goal, path.Chapter, path.LaterChapter,
            commitment=story.Commit.Passage, pursuit=story.Pursue.Passage, concession=story.Relent.Passage,
            prevented=path.Later.Quote, story.Reckoning
        };

        // Batches are sequential. The next one sees only approved events plus
        // optional intentions, never discarded proposals or the editor's notes.
        foreach (var group in selected.Chunk(BatchLimit))
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Following a changed history",verified+failed,(selected.Length+BatchLimit-1)/BatchLimit,
                $"Sections {group[0].Chapter}–{group[^1].Chapter} · {steps.Count} encounters retained."));
            var prior = steps.TakeLast(2).Select(s => new
            {
                s.Chapter,passage=s.Passage ?? participants[s.Chapter].Passage,
                ordinary=s.Forward.Passage,alternative=s.Decision?.Passage
            }).ToArray();
            var budget=Math.Min(story.PursueMinutes,story.RelentMinutes)-closedMinutes;
            var input = new
            {
                premise,prior,minutesBeforeReckoning=budget,
                canInvestigate=!steps.Any(s=>s.Investigate!=null),
                pending=pending.Select(s=>new {s.Chapter,s.Decision}).ToArray(),
                sections=group.Select(p=>new
                {
                    p.Chapter,p.Treatment,p.Title,p.Passage,p.Evidence!.Quote,
                    location=route[p.Order!.Value].Location, travelMinutes=p.Travel?.Minutes
                }).ToArray()
            };
            if (Size(input)>51*1024) { failed++; continue; }
            try
            {
                var response=await writer.ReadAsync<Batch>("reconstruct chapters",StoryTask.Prose,
                    ReconstructionPrompt,input, result =>
                    {
                        if (Size(result)>34*1024) throw new InvalidDataException("Shorten the proposed encounters.");
                        CheckBatch(result,group,pending,input.canInvestigate,budget,path);
                    },token,structured:true);
                if (response.Steps.Count==0) { verified++; continue; }
                var review=await critic.ReadAsync<Review>("review reconstructed chapters",StoryTask.Reasoning,
                    ReconstructionReview,new { input,response.Steps },_=>{},token,maxTokens:520,structured:true);
                if (!review.Approved) { failed++; continue; }
                verified++;
                foreach (var row in response.Steps)
                {
                    var current=participants[row.Chapter];
                    // Once a journey has been withheld, later rows cannot
                    // assume its arrival. Resume only from a proved site.
                    var preceding=steps.LastOrDefault();
                    if (!Accessible(path,current,preceding==null ? null : participants[preceding.Chapter],route))
                        continue;
                    var safe=row;
                    if (row.Payoff is {} payoff)
                    {
                        int slot=pending.FindIndex(p=>p.Chapter==payoff.FromChapter);
                        if (slot<0) safe=row with {Payoff=null};
                        else pending.RemoveAt(slot);
                    }
                    if (row.Decision!=null)
                    {
                        pending.Add(safe);
                        if (pending.Count>PendingLimit) pending.RemoveAt(1);
                    }
                    if (row.Chapter<path.LaterChapter) closedMinutes+=row.Minutes;
                    steps.Add(safe);
                }
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex)) { failed++; }
        }
        if (steps.Count==0 || steps[^1].Chapter<=path.LaterChapter) return (null,failed);
        var last=steps[^1];
        var closingInput=new
        {
            premise,finalChapter=last.Chapter,passage=last.Passage ?? participants[last.Chapter].Passage,
            finalAction=last.Forward.Passage, alternative=last.Decision?.Passage,
            investigation=steps.SingleOrDefault(s=>s.Investigate!=null)?.Investigate,
            exits=new[]{story.Close.Label,story.Fulfil.Label,story.Combine.Label}
        };
        var conclusion=await writer.ReadAsync<Conclusion>("reconstructed conclusion",StoryTask.Prose,
            ConclusionPrompt,closingInput, response =>
            {
                if (response.Ending!=null)
                    _=Assemble(path,chapters,route,steps,response.Ending,verified,failed,limit);
            },token,maxTokens:1800,structured:true);
        if (conclusion.Ending is not {} ending) return (null,failed);
        var verdict=await critic.ReadAsync<Review>("review reconstructed conclusion",StoryTask.Reasoning,
            ReconstructionReview,new {input=closingInput,ending},_=>{},token,maxTokens:520,structured:true);
        return (verdict.Approved ? Assemble(path,chapters,route,steps,ending,verified,failed,limit) : null,failed);

        static int Size(object value) => JsonSerializer.SerializeToUtf8Bytes(value,StudioModelCalls.Options).Length;
    }

    private static bool Accessible(AlternativeHistory path,ChapterPlan current,ChapterPlan? prior,
        IReadOnlyDictionary<int,AdaptedScene> route)
    {
        if (current.Order==null || !route.TryGetValue(current.Order.Value,out var next)) return false;
        int previous = prior?.Order ?? path.OriginOrder;
        if (prior!=null && prior.Chapter<path.LaterChapter && current.Chapter>path.LaterChapter)
            previous=path.OriginOrder;
        if (!route.TryGetValue(previous,out var from)) return false;
        return current.Travel is {} move ? previous==move.FromOrder && prior?.Treatment=="preserve"
            : SameSite(from,next);
    }
}
