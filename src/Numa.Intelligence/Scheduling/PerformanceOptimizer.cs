using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;

namespace Numa.Intelligence;

// One immutable request scope. A successful judgement can be reused only for
// identical evidence, model, contract and issuing specialist in this operation.
internal sealed class PerformanceOptimizer
{
    private readonly Dictionary<string,JsonElement> replies=[];
    private readonly Lock gate=new();
    private const int Capacity=12;

    internal async Task<JsonElement?> ResolveAsync(string model,string issuer,string instruction,
        object evidence,int tokens,Func<Task<JsonElement?>> send,CancellationToken token,Action<bool>? observe=null)
    {
        token.ThrowIfCancellationRequested();
        var key=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new {model,issuer,instruction,evidence,tokens},JsonSerializerOptions.Web)));
        JsonElement hit;
        bool found;
        lock (gate) found=replies.TryGetValue(key,out hit);
        observe?.Invoke(found);
        if (found) return hit;
        var answer=await send().ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (answer is {ValueKind:JsonValueKind.Object} json && json.GetRawText().Length<=4096 &&
            json.EnumerateObject().Any() && json.EnumerateObject().All(p=>p.Value.ValueKind==JsonValueKind.True))
            lock (gate) if (replies.Count<Capacity) replies.TryAdd(key,json.Clone());
        return answer;
    }

    // Only the order of invisible local work changes. The menu and all
    // eligibility checks remain the same. Never infer a preference from a
    // skipped, hidden or forced choice.
    internal static PrefetchPlan Prioritize(BookEdition book,Reading state,string[] visible,
        PredictionEngine predictions,DraftUse recent,int? availableMs,int limit,PreparationEstimate? forecast=null,
        float[]? context=null)
    {
        if (visible.Length is <2 or >StoryEngine.MaximumSuggestions || state.BookId!=book.Id ||
            state.Edition!=book.Edition || state.Branch!=null || state.Revision!=state.Turns.Count ||
            book.FindScene(state.SceneId) is not {} here || here.Interventions.Count!=0 ||
            PovChoices.IsPicker(book,here)) return new(visible);

        // Current action properties are useful on the first page. Personal
        // history, including past reuse, requires a qualified Adaptive reading.
        var pattern=state.Preference==ReaderPreference.Adaptive &&
            ReaderPattern.Learn(book,state) is {Decisions:>=ReaderPattern.MinimumDecisions} learned ? learned : null;
        var frequency=pattern==null ? null : RecentTopics(book,state,here);
        int Count(string id)=>frequency!=null && here.Actions.Find(a=>a.Id==id)?.Topic is { } topic
            ? frequency.GetValueOrDefault(topic) : 0;
        var fallback=frequency==null ? visible : visible.OrderByDescending(Count).ToArray();
        if (!predictions.Enabled(PredictionTask.Choice) && !predictions.Enabled(PredictionTask.DraftReuse) &&
            !predictions.Enabled(PredictionTask.ContextChoice) && !predictions.Enabled(PredictionTask.ChoiceDuration) &&
            !predictions.Enabled(PredictionTask.ChoiceApproval) ||
            visible.Distinct(StringComparer.Ordinal).Count()!=visible.Length) return new(fallback);

        var candidates=new PrefetchCandidate[visible.Length];
        int total=visible.Length+visible.Sum(Count);
        int samples=pattern==null ? 0 : recent.Reused+recent.Discarded;
        for(int i=0;i<visible.Length;i++)
        {
            var id=visible[i];
            var action=here.Actions.Find(a=>a.Id==id) ?? book.RulesByAction.GetValueOrDefault(id)?.Action;
            if (action==null || action.IsReaderControl || ReadingControls.Utility(action)) return new(fallback);
            float position=i/(float)(visible.Length-1);
            int count=Count(id);
            float baseline=(count+1f)/total;
            bool explore=action.Quiet || action.IsWorldRecall || action.Attempt!=null;
            bool dialogue=action.IsConversation || action.Speech.Count>0;
            bool travel=action.To!=null && action.To!=here.Id;
            float[] choice=[position,1f/visible.Length,count/64f,baseline,
                explore && pattern!=null ? pattern.Exploration/(float)pattern.Decisions : 0,
                dialogue && pattern!=null ? pattern.Dialogue/(float)pattern.Decisions : 0,
                travel && pattern!=null ? pattern.Travel/(float)pattern.Decisions : 0,
                explore ? 1 : 0, dialogue ? 1 : 0, travel ? 1 : 0];
            float[] reuse=[baseline,position,samples==0 ? baseline : recent.Reused/(float)samples,
                samples/16f,Math.Clamp(availableMs ?? 0,0,120000)/120000f,
                Math.Clamp(limit,0,StoryEngine.MaximumSuggestions)/(float)StoryEngine.MaximumSuggestions,
                explore ? 1 : 0, dialogue ? 1 : 0, travel ? 1 : 0];
            float[] work=[PredictionTime.Normalize(forecast?.ExpectedMs??17000),forecast?.RecentlyUsed==true?1:0,
                Math.Min(action.Label.Length,256)/256f,Math.Min(action.Passage?.Length??0,2000)/2000f,
                explore?1:0,dialogue?1:0,travel?1:0,(float)(forecast?.Execution?.RevisionRisk??.25),
                Math.Clamp(forecast?.QueueDepth??0,0,8)/8f,Math.Min(forecast?.ForecastTokens??0,32768)/32768f];
            candidates[i]=new(id,choice,reuse,baseline) {Work=work,Context=context is {Length:12} ? [..choice,..context] : null};
        }
        // No preparation budget means observation only, never a draft request.
        if (limit<=0) return new(fallback,candidates);
        return new(PrefetchPolicy.Plan(candidates,predictions,forecast,limit),candidates);
    }

    private static Dictionary<string,int> RecentTopics(BookEdition book,Reading state,Scene here)
    {
        var owner=book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter);
        var frequency=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach (var t in state.Turns.TakeLast(64))
        {
            if (t.Offered is not {Count:>1} menu || !menu.Contains(t.ActionId) || t.Typed ||
                ActionTiming.WasInterrupted(t) || book.FindScene(t.FromSceneId) is not {} origin ||
                book.FindScene(t.SceneId) is not {} destination || origin.ViewpointId!=here.ViewpointId ||
                destination.ViewpointId!=here.ViewpointId || origin.HistoryScope!=here.HistoryScope ||
                destination.HistoryScope!=here.HistoryScope || origin.Interventions.Count!=0 ||
                destination.Interventions.Count!=0 || t.Audit is {} audit && audit.Actor!=origin.ViewpointId ||
                PovChoices.IsPicker(book,origin) || PovChoices.IsPicker(book,destination) ||
                book.ProfileIdentities.At(origin.ViewpointId,null,origin.Chapter)!=owner ||
                book.ProfileIdentities.At(destination.ViewpointId,null,destination.Chapter)!=owner) continue;
            if (origin.Actions.Find(a=>a.Id==t.ActionId) is {IsReaderControl:false} action && !ReadingControls.Utility(action) &&
                action.Topic is { Length:>0 } topic) frequency[topic]=frequency.GetValueOrDefault(topic)+1;
        }
        return frequency;
    }
}

// Keep the original display order and the pre-decision inputs until the foreground
// save succeeds. Only numeric features and labels cross the training boundary.
internal sealed record PrefetchCandidate(string Id,float[] Choice,float[] Reuse,float Baseline)
{
    internal float[] Work { get; init; }=[];
    internal float[]? Context { get; init; }
}
internal sealed record PrefetchPlan(string[] Actions,PrefetchCandidate[]? Candidates=null);
