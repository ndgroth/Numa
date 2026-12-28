using Numa.Web.Services;
using System.Text.Json;

namespace Numa.BookStudio;

// Private diagnostics. Only the server configuration and the durable
// allowance authorize additional work. A saved report never grants credit.
public sealed record EditorialRouting(int Version,string SourceHash,string Complexity,int CallLimit,
    decimal MaximumUsd,int Calls,decimal ReservedUsd,IReadOnlyList<EditorialIntervention> Interventions)
{
    public string Fingerprint { get; init; }="";
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsageUnavailable { get; init; }
}

public sealed record EditorialIntervention(string Viewpoint,int Chapter,string Stage,string Reason,string Outcome,int Confirmed);

// Offline evaluations use an isolated provider and a declared test ceiling.
// Live imports always price the actual request through OpenRouter.
internal sealed record EditorialSpecialist(IStoryProvider Provider,string Identity,decimal MaximumUsd,
    decimal RequestUsd,StoryTask? Task=null);

internal sealed class EditorialOrchestration
{
    private readonly string cache;
    private readonly OpenRouterClient? router;
    private readonly EditorialSpecialist? trial;
    private readonly decimal maximum;
    private readonly string complexity;
    private readonly int limit;
    private readonly EditorialAllowance allowance;
    private readonly List<EditorialIntervention> interventions;
    private readonly string sourceHash;
    private readonly IProgress<StudioProgress>? progress;

    internal static EditorialOrchestration? Create(IStoryProvider provider,StudioDraft draft,ImportedBook source,
        string cache,IProgress<StudioProgress>? progress)
    {
        if (!provider.Enabled) return null;
        var router=provider as OpenRouterClient;
        var trial=(provider as EditorialModels)?.Specialist;
        var usd=router?.EditorialBudgetUsd ?? trial?.MaximumUsd ?? 0;
        if (usd<=0 || trial==null && router?.EditorialModel(StoryTask.Reasoning)==null &&
            router?.EditorialModel(StoryTask.Prose)==null) return null;
        return new(router,trial,draft,source,cache,progress,usd);
    }

    private EditorialOrchestration(OpenRouterClient? router,EditorialSpecialist? trial,StudioDraft draft,
        ImportedBook source,string cache,IProgress<StudioProgress>? progress,decimal maximum)
    {
        this.router=router;
        this.trial=trial;
        this.cache=cache;
        this.progress=progress;
        this.maximum=maximum;
        sourceHash=source.Sha256;
        (complexity,limit)=Scale(draft,source);
        allowance=new(cache,sourceHash,maximum,limit);
        interventions=Valid(draft,source) && draft.Routing is {} prior ? [..prior.Interventions] : [];
    }

    private static (string,int) Scale(StudioDraft draft,ImportedBook source)
    {
        var characters=draft.Literary?.Characters ?? 0;
        var roles=draft.Cast.Count(c=>c.Id!=FullBookCompiler.BaselineId);
        if (source.Chapters.Count>=40 || characters>=180_000 || roles>=20) return ("Extensive",6);
        if (source.Chapters.Count>=10 || characters>=30_000 || roles>=5) return ("Moderate",4);
        return ("Compact",2);
    }

    internal sealed record Result<T>(T? Value,bool UseStandard,int Index=-1) where T:class;

    private static string Stamp(EditorialRouting report) => ManuscriptCast.Hash(report with { Fingerprint="" });

    internal static bool Valid(StudioDraft draft,ImportedBook source)
    {
        if (draft.Routing is not {} report) return true;
        if (report.Version!=1 || source.Sha256!=report.SourceHash || draft.Literary?.SourceHash!=report.SourceHash ||
            report.Interventions is not {Count:<=8} || report.MaximumUsd<=0 || report.ReservedUsd<0 ||
            report.Calls<0 || draft.Cast==null || draft.Cast.Contains(null!) ||
            (report.Complexity,report.CallLimit)!=Scale(draft,source) || report.Fingerprint!=Stamp(report)) return false;
        return report.Interventions.All(i=>i!=null && i.Confirmed is >=0 and <=12 &&
            StudioSource.Short(i.Stage,80) && StudioSource.Short(i.Reason,300) && StudioSource.Short(i.Outcome,240) &&
            draft.Cast.Any(p=>p.Id==i.Viewpoint &&
                (p.Id!=FullBookCompiler.BaselineId || i.Stage=="independent specialist comparison")) &&
            source.Chapters.Any(c=>c.Number==i.Chapter));
    }

    internal async Task<StudioDraft> AttachAsync(StudioDraft draft,CancellationToken token)
    {
        var usage=await allowance.UsageAsync(token);
        var report=new EditorialRouting(1,sourceHash,complexity,limit,maximum,usage.Calls,usage.ReservedUsd,
            interventions.ToArray()) { UsageUnavailable=!usage.Available && usage.Calls==0 };
        return draft with { Routing=report with { Fingerprint=Stamp(report) } };
    }

    internal void Complete(int index,string outcome,int confirmed)
    {
        if (index>=0) interventions[index]=interventions[index] with { Outcome=outcome,Confirmed=confirmed };
    }

    // Preserve the usual cache-before-dispatch order. A denial of permission
    // to send is different from a model rejecting the work. Never cache the
    // former as if it were the latter.
    private sealed class NotSent : Exception;

    private sealed class Dispatch(IStoryProvider client,EditorialSpecialist? evaluation,
        Func<decimal,CancellationToken,Task<bool>> reserve,Func<bool> sent) : IStoryProvider
    {
        public bool Enabled=>client.Enabled;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default) => throw new InvalidOperationException("A review requires a contract.");

        public async Task<JsonElement?> AskStructuredAsync(StoryTask task,string instruction,object input,
            JsonElement schema,int maxTokens,CancellationToken cancellationToken=default)
        {
            if (evaluation!=null && !await reserve(evaluation.RequestUsd,cancellationToken)) throw new NotSent();
            var value=await client.AskStructuredAsync(task,instruction,input,schema,maxTokens,cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!sent()) throw new NotSent();
            return value;
        }
    }

    internal async Task<Result<T>> RequestAsync<T>(string viewpoint,int chapter,string stage,string reason,
        StoryTask task,string instruction,object input,int tokens,Action<T> validate,CancellationToken token) where T:class
    {
        token.ThrowIfCancellationRequested();
        var model=router?.EditorialModel(task) ?? trial?.Identity;
        if (string.IsNullOrWhiteSpace(model) || trial?.Task is {} requested && requested!=task ||
            interventions.Count>=8) return new(null,true);
        bool sent=false,denied=false;
        async Task<bool> Reserve(decimal price,CancellationToken cancellation)
        {
            if (sent || denied) return false;
            sent=await allowance.ReserveAsync(price,cancellation);
            denied=!sent;
            return sent;
        }
        var client=router?.ForEditorialSpecialist(task,Reserve) ?? trial?.Provider;
        if (client==null || !client.Enabled) return new(null,true);
        int index=interventions.Count;
        interventions.Add(new(viewpoint,chapter,stage,reason,"No additional evidence was accepted.",0));
        progress?.Report(new("Specialist review",index,limit,reason));
        try
        {
            // Different models and manuscripts never inherit a paid decision
            // from one another. Only the server chooses the cache identity.
            var folder=Directory.CreateDirectory(Path.Combine(cache,"specialist-v1",
                ManuscriptCast.Hash(new { sourceHash,task,model }))).FullName;
            var calls=new StudioModelCalls(new Dispatch(client,trial,Reserve,()=>sent),folder);
            var result=await calls.ReadAsync<T>(stage,task,instruction,input,validate,token,
                maxTokens:tokens,structured:true,singleAttempt:true);
            return new(result,false,index);
        }
        catch (NotSent)
        {
            Complete(index,denied ? "The additional allowance was unavailable or insufficient." :
                "No eligible specialist was available for this request.",0);
            return new(null,true);
        }
        catch (AiCreditsException) when (!sent)
        {
            Complete(index,"The upload allowance could not authorize this optional request.",0);
            return new(null,true);
        }
        catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true))
        {
            Complete(index,"The specialist returned no usable assessment.",0);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException ||
            ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            token.ThrowIfCancellationRequested();
            Complete(index,"The specialist was unavailable. The earlier assessment stands.",0);
        }
        return new(null,false);
    }
}
