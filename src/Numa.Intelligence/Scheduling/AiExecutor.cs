using Numa.Web.Services;

namespace Numa.Intelligence;

public enum AiJobStatus { Queued, Running, Completed, Cancelled, Failed }

public sealed record AiJobSnapshot(Guid Id,string Agent,string Task,string Model,string Priority,AiJobStatus Status,
    DateTimeOffset QueuedAt,DateTimeOffset? StartedAt,DateTimeOffset? FinishedAt,bool CanCancel,
    int? InputTokens,int? OutputTokens,int? CostCents,string? DependsOn)
{
    public Guid? ExchangeId { get; init; }
    public bool Distributed { get; init; }
    public bool WasPrepared { get; init; }
    internal DateTimeOffset? SelectedAt { get; init; }
    public int? PredictedMs { get; init; }
    public int? PredictedQueueMs { get; init; }
    public int? PredictedTokens { get; init; }
    public double? FailureRisk { get; init; }
    public double? RevisionRisk { get; init; }
    public double? QualityScore { get; init; }
    public double? ExpectedJobs { get; init; }
    public bool ProviderFailed { get; init; }
    internal bool? ChangedRoute { get; init; }
    internal int? ReservationReduction { get; init; }
    internal decimal? AvoidedUsd { get; init; }
    internal int? KeepWarmSeconds { get; init; }
    internal int? LocalConcurrency { get; init; }
    internal double? VramPressure { get; init; }
}

public sealed record ReadingAiActivity(IReadOnlyList<AiJobSnapshot> Jobs,long? ReadingSpendCents)
{
    public IReadOnlyList<AgentExchange> Exchanges { get; init; }=[];
    public IReadOnlyList<AgentHealth> Health { get; init; }=[];
    public PreparationEstimate? Forecast { get; init; }
    public IReadOnlyList<ModelPerformance> Models { get; init; }=[];
    public PreparationPerformance Efficiency { get; init; }=PreparationPerformance.Empty;
    public PageMediaEstimate? Media { get; init; }
}

public sealed record ModelPerformance(string Model,int Requests,int Completed,int Cancelled,int Failed,
    int? QueueP95Ms,int? RunP95Ms,double? OutputTokensPerSecond,long? Tokens,int? CostCents,
    int ApprovedDrafts,int RejectedDrafts,int DiscardedDrafts)
{
    public IReadOnlyList<TaskPerformance> Tasks { get; init; }=[];
}

public sealed record TaskPerformance(string Agent,string Task,int Requests,int Completed,int Failed,
    int? QueueP95Ms,int? RunP95Ms,int? CostCents,long? Tokens,int Approved,int Rejected,bool Recommended)
{
    public int ComparedRoutes { get; init; }
    public int ChangedRoutes { get; init; }
    // Estimated reduction of the credit reservation, not the settled charge.
    public int? EstimatedSavingsCents { get; init; }
    public decimal? EstimatedAvoidedUsd { get; init; }
    public double? QualityAccuracy { get; init; }
    public int? Revisions { get; init; }
    public int? LocalConcurrency { get; init; }
    public int? KeepWarmSeconds { get; init; }
    public double? VramPressure { get; init; }
}

// Only the issuing agent receives this value. The dashboard can see the
// status and usage but never the result or the provider's error.
internal sealed record AiCompletion<T>(AiJobSnapshot Job,T? Result,Exception? Error);
internal sealed record AiRequest(string Agent,string Task,string Model,ReadingPriority Priority,
    bool Local,string? DependsOn=null,bool LocalWriter=false)
{
    internal DraftPriority? Selection { get; init; }
    internal int MaxTokens { get; init; }
    internal bool Classification { get; init; }
}

internal sealed partial class AiExecutor(TimeProvider? time=null,int hostedConcurrency=32,int capacity=512,int localSlots=1,
    PredictionEngine? predictions=null,Func<PredictionEngine>? resolvePredictions=null,
    Func<PreparationResources?>? sampleResources=null)
{
    internal PredictionEngine Predictions =>
        resolvePredictions?.Invoke() ?? predictions ?? PredictionEngine.Disabled;
    private readonly record struct Audience(string Owner,Guid Reading,string Digest);
    private sealed class Job(Audience audience,AiJobSnapshot snapshot,CancellationTokenSource? stop,DraftPriority? selection)
    {
        internal readonly Audience Audience=audience;
        internal AiJobSnapshot Snapshot=snapshot;
        internal readonly CancellationTokenSource? Stop=stop;
        internal readonly DraftPriority? Selection=selection;
        internal bool UsesWriterLane;
        internal ReadingPriority Priority;
        internal bool Cancelled;
        internal bool Discard;
    }

    private readonly TimeProvider clock=time ?? TimeProvider.System;
    internal AgentActivity Activity { get; }=new(time,resolvePredictions??(()=>predictions??PredictionEngine.Disabled));
    internal PredictiveScheduler Scheduler { get; }=new(time ?? TimeProvider.System);
    internal int ActiveCount { get { lock (gate) return Occupied; } }
    private readonly ReadingWorkQueue hosted=new(hostedConcurrency,capacity);
    private readonly ReadingWorkQueue writers=localSlots<=1 ? ReadingWorkQueue.Local :
        new(Math.Min(localSlots,8),capacity);
    private readonly ReadingWorkQueue classifier=new(1,capacity);
    private readonly Dictionary<string,LocalCapacity> writerUsage=new(StringComparer.Ordinal);
    private LocalCapacity WriterUsage(string model,DateTimeOffset now)
    {
        if (writerUsage.TryGetValue(model,out var usage))
        {
            if (usage.LastStart is not {} start || now-start<=TimeSpan.FromMinutes(30)) return usage;
        }
        else if (writerUsage.Count>=16) writerUsage.Remove(writerUsage.Keys.First());
        return writerUsage[model]=new();
    }
    private readonly Lock gate=new();
    private readonly Dictionary<Guid,Job> active=[];
    private readonly Queue<(Audience Audience,AiJobSnapshot Snapshot)> history=[];
    private const int RecentLimit=4096, PerReading=64;

    private void Prune(DateTimeOffset now)
    {
        while (decisions.TryPeek(out var decision) && now-decision.At>TimeSpan.FromMinutes(30)) decisions.Dequeue();
        while (cacheEvents.TryPeek(out var sample) && now-sample.At>TimeSpan.FromMinutes(30)) cacheEvents.Dequeue();
        while (history.TryPeek(out var oldest) && (history.Count>RecentLimit ||
            now-oldest.Snapshot.FinishedAt>TimeSpan.FromMinutes(30))) RemoveOutcome(history.Dequeue().Snapshot.Id);
    }

    internal int RemoveExpired()
    {
        int removed;
        lock (gate)
        {
            int before=history.Count;
            Prune(clock.GetUtcNow());
            removed=before-history.Count+PruneMedia();
        }
        return removed+Activity.RemoveExpired();
    }

    internal IReadOnlyList<AiJobSnapshot> Snapshot(string owner,Guid reading,string digest)
    {
        var audience=new Audience(owner,reading,digest);
        lock (gate)
        {
            Prune(clock.GetUtcNow());
            return active.Values.Where(j=>j.Audience==audience).Select(j=>j.Snapshot)
                .OrderByDescending(j=>j.Status==AiJobStatus.Running).ThenBy(j=>j.QueuedAt)
                .Concat(history.Reverse().Where(h=>h.Audience==audience).Take(PerReading).Select(h=>h.Snapshot))
                .ToArray();
        }
    }

    internal async Task<bool> CancelAsync(string owner,Guid reading,string digest,Guid jobId)
    {
        Task cancellation;
        lock (gate)
        {
            if (!active.TryGetValue(jobId,out var job) || job.Audience!=new Audience(owner,reading,digest) ||
                !job.Snapshot.CanCancel || job.Stop==null || job.Selection?.Selected==true) return false;
            job.Cancelled=true;
            job.Snapshot=job.Snapshot with {CanCancel=false};
            cancellation=job.Stop.CancelAsync();
        }
        await cancellation.ConfigureAwait(false);
        return true;
    }

    internal async Task ForgetAsync(string owner,Guid reading)
    {
        Activity.Forget(owner,reading);
        Scheduler.Forget(owner,reading);
        bool Match(Audience key) => key.Owner==owner && key.Reading==reading;
        var cancellations=new List<Task>();
        lock (gate)
        {
            for (var i=decisions.Count;i>0;i--)
            {
                var sample=decisions.Dequeue();
                if (!Match(sample.Scope)) decisions.Enqueue(sample);
            }
            for (var i=cacheEvents.Count;i>0;i--)
            {
                var sample=cacheEvents.Dequeue();
                if (!Match(sample.Scope)) cacheEvents.Enqueue(sample);
            }
            foreach (var key in media.Keys.Where(k=>Match(k.Scope)).ToArray()) media.Remove(key);
            for (var i=history.Count;i>0;i--)
            {
                var item=history.Dequeue();
                if (!Match(item.Audience)) history.Enqueue(item);
                else RemoveOutcome(item.Snapshot.Id);
            }
            foreach (var job in active.Values.Where(j=>Match(j.Audience)))
            {
                job.Discard=true;
                if (job.Stop!=null) cancellations.Add(job.Stop.CancelAsync());
            }
            foreach (var page in preparations)
                if (page.Position.Owner==owner && page.Position.Reading==reading)
                    cancellations.Add(page.Stop.CancelAsync());
        }
        await Task.WhenAll(cancellations).ConfigureAwait(false);
    }

    internal async Task<T> ExecuteAsync<T>(ReadingWork issuer,AiRequest request,Func<CancellationToken,Task<T>> invoke,
        CancellationToken token,Action<AiCompletion<T>> completed)
    {
        var identity=issuer.Identity;
        var audience=new Audience(identity.Owner,identity.ReadingId,identity.EditionDigest);
        var priority=request.Priority;
        var selection=request.Local && priority==ReadingPriority.Speculative ? request.Selection : null;
        var lane=!request.Local ? hosted : request.Classification ? classifier :
            request.LocalWriter ? writers : ReadingWorkQueue.Local;
        // A selected turn owns its own cancellation and persistence protocol.
        // Optional reviews and prefetches can also be withdrawn by the reader.
        using var stop=priority==ReadingPriority.Foreground ? null : CancellationTokenSource.CreateLinkedTokenSource(token);
        var execution=stop?.Token ?? token;
        var now=clock.GetUtcNow();
        var job=new Job(audience,new(Guid.NewGuid(),request.Agent,request.Task,request.Model,priority switch
        {
            ReadingPriority.Foreground=>"Selected turn",
            ReadingPriority.Continuity=>"Confirmed continuity",
            ReadingPriority.Reflection=>"Reflection",
            ReadingPriority.Committed=>"Background",
            _=>"Preparation"
        },AiJobStatus.Queued,now,null,null,stop!=null,null,null,request.Local ? 0 : null,request.DependsOn)
            { ExchangeId=AgentBus.Current?.Id,WasPrepared=priority==ReadingPriority.Speculative },stop,selection)
            { UsesWriterLane=lane==writers,Priority=priority };
        // A selected draft keeps the same operation, receipt, provider and token.
        // User cancellation of optional work ends at selection. Reading deletion
        // and withdrawal of the owning page still cancel the computation.
        using var promotion=selection?.Observe(() =>
        {
            lock (gate)
                if (!job.Cancelled && job.Snapshot.CanCancel)
                    job.Snapshot=job.Snapshot with { Priority="Selected turn",CanCancel=false,SelectedAt=clock.GetUtcNow() };
        });
        bool admitted;
        RequestEstimate? estimate=null;
        var resources=request.Local ? SampleResources(now) : null;
        Preparation? page;
        lock (gate)
        {
            page=selection==null ? null : preparations.FirstOrDefault(p=>p.Running==selection);
            admitted=page==null
                ? CanAdmit(audience,selection?.Selected==true ? ReadingPriority.Foreground : priority)
                : request.LocalWriter && page.Matches(identity) && !page.Inference && !page.Stop.IsCancellationRequested;
            if (admitted)
            {
                if (TracksExecution(issuer.Predictions))
                    estimate=EstimateRequest(request,Occupied,resources?.VramFreeMiB);
                if (page!=null) page.Inference=true;
                active.Add(job.Snapshot.Id,job);
            }
        }
        var forecast=estimate?.Predict(issuer.Predictions);
        if (forecast!=null)
        {
            lock (gate) job.Snapshot=job.Snapshot with
            {
                PredictedMs=forecast.DurationMs,PredictedQueueMs=forecast.QueueMs,PredictedTokens=forecast.Tokens,
                FailureRisk=forecast.FailureRisk,RevisionRisk=forecast.RevisionRisk,QualityScore=forecast.Quality,
                ExpectedJobs=forecast.ExpectedJobs
            };
        }
        int writerLoad=0;
        if (admitted && request.LocalWriter && request.Local && localSlots>1)
        {
            lock (gate)
            {
                var budget=WriterUsage(request.Model,now).Plan(localSlots,now,resources,forecast);
                writers.SetLimit(budget.Slots);
            }
        }

        AiExecutionUsage.Measurement? usage=null;
        RequestEstimate? resolvedEstimate=null;
        async Task<T> Execute()
        {
            // Preserve the issuing operation's execution context and signed
            // allowance, while keeping model work off the UI synchronization context.
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            var hold=page?.Sample()?.Hold==true;
            var dispatchTime=clock.GetUtcNow();
            if (request.Local) resources=SampleResources(dispatchTime);
            int? retention=null;
            lock (gate)
            {
                execution.ThrowIfCancellationRequested();
                if (hold && selection?.Selected!=true) throw new TimeoutException("Preparation paused for memory pressure.");
                job.Snapshot=job.Snapshot with { Status=AiJobStatus.Running, StartedAt=dispatchTime };
                if (request is {Local:true,LocalWriter:true})
                {
                    writerLoad=active.Values.Count(j=>j.UsesWriterLane && j.Snapshot.Status==AiJobStatus.Running);
                    retention=WriterUsage(request.Model,dispatchTime).Plan(localSlots,dispatchTime,resources,forecast).KeepWarmSeconds;
                    job.Snapshot=job.Snapshot with {LocalConcurrency=writers.Limit};
                }
            }
            using var measurement=AiExecutionUsage.Capture();
            measurement.KeepWarmSeconds=retention;
            if (request is { Local:false, Model:"Hosted · automatic" } && estimate!=null)
            {
                measurement.Prefer=(original,candidate,fast)=>PreferAutomatic(request,original,candidate,fast,issuer.Predictions);
                // Automatic routes are unknown at admission. Capture their own
                // historical quality before dispatch, never from this response.
                measurement.Route=model=>
                {
                    lock (gate) resolvedEstimate=EstimateRequest(request with {Model=model},Occupied,null);
                };
            }
            using var dispatch=request.Local ? new LocalDispatchContext(identity,priority,selection) : null;
            usage=measurement;
            var reply=await invoke(execution).ConfigureAwait(false);
            execution.ThrowIfCancellationRequested();
            return reply;
        }
        Task<T> Submit() => lane.RunAsync(priority,Execute,execution,identity.Owner,selection);
        T? result=default;
        Exception? error=null;
        try
        {
            execution.ThrowIfCancellationRequested();
            if (!admitted) throw new TimeoutException("The reading model is busy.");
            if (!request.Local && priority==ReadingPriority.Speculative)
                throw new InvalidOperationException("Only local models can prepare unselected actions.");
            result=await (priority!=ReadingPriority.Foreground && !request.Local
                ? issuer.HostedReviews.RunAsync(priority,Submit,execution) : Submit()).ConfigureAwait(false);
        }
        catch (Exception ex) { error=ex; }

        AiJobSnapshot final;
        var after=resources==null ? null : SampleResources(clock.GetUtcNow());
        var compared=usage is { SingleModel:{} single,IsReplay:false } && usage.ComparedModel==single;
        var routedQuality=usage?.SingleModel==null ? null :
            resolvedEstimate?.Score(issuer.Predictions,PredictionTask.ModelQuality);
        lock (gate)
        {
            var end=clock.GetUtcNow();
            active.Remove(job.Snapshot.Id);
            if (admitted && page!=null) page.Inference=false;
            if (job.Cancelled || execution.IsCancellationRequested)
                error=new OperationCanceledException(execution);
            var status=error switch
            {
                OperationCanceledException=>AiJobStatus.Cancelled,
                null=>AiJobStatus.Completed,
                _=>AiJobStatus.Failed
            };
            final=job.Snapshot with { Status=status,CanCancel=false,FinishedAt=end,
                Model=request.Model=="Hosted · automatic" && usage?.SingleModel is {} resolved ? resolved : request.Model,
                QualityScore=routedQuality??job.Snapshot.QualityScore,
                ChangedRoute=compared ? usage!.ChangedRoute : null,
                ReservationReduction=compared && status==AiJobStatus.Completed && result!=null &&
                    usage is {Unavailable:false,CostCents:not null} ? usage.ReservationReduction : null,
                AvoidedUsd=compared && status==AiJobStatus.Completed && result!=null &&
                    usage is {Unavailable:false,CostCents:not null} ? usage.AvoidedUsd : null,
                VramPressure=status==AiJobStatus.Completed && usage?.Unavailable!=true &&
                    resources is {VramFreeMiB:>0} && after is {VramFreeMiB:>=0} &&
                    after.MeasuredAt>resources.MeasuredAt && after.MeasuredAt>=job.Snapshot.StartedAt
                        ? Math.Max(0,1-after.VramFreeMiB.Value/(double)resources.VramFreeMiB.Value) : null,
                KeepWarmSeconds=usage?.AppliedKeepWarmSeconds,
                ProviderFailed=usage?.Unavailable==true || error is TimeoutException or IOException or HttpRequestException ||
                    usage?.SingleModel!=null && result==null && status==AiJobStatus.Completed,
                InputTokens=usage?.InputTokens,OutputTokens=usage?.OutputTokens,
                CostCents=usage?.CostCents ?? job.Snapshot.CostCents };
            if (!job.Discard)
            {
                if (writerLoad>0 && final.StartedAt is {} beganWriter && status!=AiJobStatus.Cancelled &&
                    (final.ProviderFailed || status==AiJobStatus.Completed) && usage?.IsReplay!=true)
                {
                    int? decline=final.VramPressure.HasValue ? Math.Max(0,resources!.VramFreeMiB!.Value-after!.VramFreeMiB!.Value) : null;
                    WriterUsage(request.Model,end).Record(writerLoad,beganWriter,usage?.StartupMs,
                        final.OutputTokens,(end-beganWriter).TotalMilliseconds,final.ProviderFailed,decline);
                }
                history.Enqueue((audience,final));
                if (final.Agent=="Prose writer" && final.Status==AiJobStatus.Completed)
                    outcomes[final.Id]=DraftOutcome.Unknown;
                else if (final.Status==AiJobStatus.Completed &&
                    estimate?.Signals.ContainsKey(PredictionTask.ModelQuality)==true)
                    assessments[final.Id]=null;
            }
            Prune(end);
        }
        if (estimate!=null && !job.Discard && final.StartedAt!=null && final.Status!=AiJobStatus.Cancelled &&
            usage?.IsReplay!=true)
            RecordRequest(issuer,estimate,final,usage,
                usage?.SingleModel==null ? null : resolvedEstimate);
        // Exactly once, after releasing the queue and all model slots. Even a
        // cancelled waiter or a refused job has a terminal callback.
        StoryMetrics.InferenceEvents.Add(1,new("priority",final.Priority),new("status",final.Status.ToString()));
        if (final.StartedAt is {} began)
            StoryMetrics.InferenceWait.Record((began-final.QueuedAt).TotalMilliseconds,
                new KeyValuePair<string,object?>("priority",final.Priority));
        completed(new(final,error==null ? result : default,error));
        if (error!=null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return result!;
    }
}
