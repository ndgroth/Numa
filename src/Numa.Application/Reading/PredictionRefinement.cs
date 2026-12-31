using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Numa.Web.Services;

// Reader and review hosts share a PostgreSQL training lease. Training never
// runs in a foreground operation, holds a DB connection or contacts a provider.
public sealed class PredictionRefinement(ReadingPredictions predictions,IPredictionStore store,
    TrainPredictions train,AiCreditAccess credits,TimeProvider clock,ILogger<PredictionRefinement> log,
    ReadingSeriesForecast? series=null)
    : BackgroundService
{
    private static readonly TimeSpan RefreshInterval=TimeSpan.FromMinutes(1);
    private IReadOnlyList<byte[]> pending=[];
    private bool writeWarning,trainingWarning;

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        predictions.Monitor.Start(clock);
        return Task.WhenAll(RecordAsync(stoppingToken),RefreshAsync(stoppingToken),CheckCapacityAsync(stoppingToken));
    }

    // Measure real changes during startup without requiring a reading, creating
    // a draft, or leaving a hardware poll running on an idle host.
    private async Task CheckCapacityAsync(CancellationToken token)
    {
        if (credits.Resources is not {} resources) return;
        try
        {
            _=resources.Current;
            await resources.WhenIdleAsync().WaitAsync(token);
            var before=resources.Current;
            int depth=credits.Executor.PreparationDepth;
            await Task.Delay(TimeSpan.FromSeconds(12),clock,token);
            _=resources.Current;
            await resources.WhenIdleAsync().WaitAsync(token);
            var after=resources.Current;
            predictions.Monitor.Device(before);
            predictions.Monitor.Device(after);
            ObserveCapacity(before,after,depth,clock.GetUtcNow(),predictions.Current);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    internal static void ObserveCapacity(ResourceSample before,ResourceSample after,int depth,DateTimeOffset now,
        PredictionEngine engine)
    {
        static PreparationResources Capacity(ResourceSample s) =>
            new(s.MeasuredAt,s.CpuPercent,s.RamAvailableBytes,s.VramFreeMiB);
        var first=Capacity(before);
        var next=Capacity(after);
        if (!first.Fresh(now) || !next.Fresh(now) || next.MeasuredAt<=first.MeasuredAt ||
            before.CpuPercent is not (>=0 and <=100) || after.CpuPercent is not (>=0 and <=100) ||
            before.RamAvailableBytes is not >=0 || after.RamAvailableBytes is not >=0 ||
            before.VramFreeMiB.HasValue!=after.VramFreeMiB.HasValue) return;
        engine.Observe(PredictionTask.ResourcePressure,first.PressureFeatures(false,depth,false),
            next.Limit(false)?1:0,first.Limit(false)?1:0);
    }

    internal async Task FlushAsync(CancellationToken token)
    {
        try { await FlushGlobalAsync(token); }
        finally { await predictions.FlushPersonalAsync(token); }
    }

    private async Task FlushGlobalAsync(CancellationToken token)
    {
        // Keep a failed batch for the next tick. Never back-pressure readers.
        for (int i=0;i<8;i++)
        {
            if (pending.Count==0) pending=predictions.Drain();
            if (pending.Count==0) return;
            await store.AppendPredictionsAsync(pending,token);
            predictions.Monitor.Written(pending.Count);
            pending=[];
        }
    }

    private async Task RecordAsync(CancellationToken token)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(2),clock);
        string? lastAlert=null;
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                try
                {
                    await FlushAsync(token);
                    predictions.Monitor.RecordTick(true);
                    var state=predictions.WorkerStatus;
                    if (state is "Collection stalled" or "Training stalled")
                    {
                        if (state!=lastAlert) log.LogWarning("Learning worker needs attention: {State}",state);
                        lastAlert=state;
                    }
                    else lastAlert=null;
                    writeWarning=false;
                }
                catch (Exception ex) when (!token.IsCancellationRequested && ex is not OutOfMemoryException)
                {
                    predictions.Monitor.RecordTick(false);
                    if (!writeWarning) log.LogWarning("Cannot store prediction observations ({Reason}). Retrying.",ex.GetType().Name);
                    writeWarning=true;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(4));
            try { await FlushAsync(timeout.Token); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log.LogWarning("Some queued observations were lost at shutdown ({Reason}).",ex.GetType().Name);
            }
        }
    }

    internal async Task RefreshOnceAsync(CancellationToken token)
    {
        var active=await store.PredictionsAsync(token);
        predictions.Restore(active);
        var evaluation=PredictionEvaluation.From(active,clock.GetUtcNow());
        predictions.Update(active,evaluation,"Collecting");
        if (credits.Executor.ActiveCount!=0) { predictions.Status("Waiting for the executor"); return; }
        if (credits.Resources?.Current is {} sample && clock.GetUtcNow()-sample.MeasuredAt<TimeSpan.FromSeconds(30) &&
            (sample.CpuPercent>=85 || sample.RamAvailableBytes<1_500_000_000L))
        { predictions.Status("Waiting for device capacity"); return; }
        if (series!=null)
        {
            try { credits.Executor.Scheduler.RefineSeries(series,token); }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is not OutOfMemoryException)
            {
                log.LogWarning("Timing forecasts unavailable ({Reason}). Using measured durations.",ex.GetType().Name);
            }
        }
        if (active.Latest-active.TrainedThrough<PredictionSchema.MinimumTest) return;
        var lease=Guid.NewGuid();
        if (!await store.ClaimPredictionsAsync(lease,active.Latest,token))
        { predictions.Status("Waiting for another trainer"); return; }
        predictions.Status("Evaluating");
        var rows=await store.PredictionWindowAsync(active.Latest,token);
        var result=await evaluation.EvaluateAsync(active,rows,(data,model,report,ct)=>
        {
            predictions.Status("Training");
            return train(data,model,report,ct);
        },detail=>log.LogDebug("Prediction training {Detail}",detail),clock.GetUtcNow(),token);
        token.ThrowIfCancellationRequested();
        var candidate=result.Release;
        var bytes=candidate==null ? null : PredictionFiles.EncodePackage(candidate);
        if (!await store.FinishPredictionsAsync(lease,active.Latest,active.Id,candidate?.Id,bytes,token,
            result.Progress,result.Rollback))
        {
            predictions.Status("Waiting for refresh");
            return;
        }
        var saved=await store.PredictionsAsync(token);
        predictions.Restore(saved);
        predictions.Update(saved,PredictionEvaluation.From(saved,clock.GetUtcNow()),"Collecting");
        if (result.Rollback) log.LogWarning("Reverted prediction release {Version} after repeated degradation.",active.Id);
        if (candidate!=null) log.LogInformation("Saved prediction release {Version} with {Count} models.",candidate.Id,candidate.Models.Length);
    }

    private async Task RefreshAsync(CancellationToken token)
    {
        using var timer=new PeriodicTimer(RefreshInterval,clock);
        try
        {
            do
            {
                try
                {
                    await RefreshOnceAsync(token);
                    predictions.Monitor.Refresh(predictions.Overview,true);
                    trainingWarning=false;
                }
                catch (Exception ex) when (!token.IsCancellationRequested && ex is not OutOfMemoryException)
                {
                    predictions.Status("Refresh unavailable");
                    predictions.Monitor.Refresh(predictions.Overview,false);
                    if (!trainingWarning) log.LogWarning("Prediction refresh unavailable ({Reason}). Retaining current estimates.",ex.GetType().Name);
                    trainingWarning=true;
                }
            }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
