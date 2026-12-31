namespace Numa.Web.Services;

public sealed record LearningHealth(string State,long Collected,long Written,DateTimeOffset? LastWrite,
    DateTimeOffset? LastRefresh,int WriteFailures,int TrainingFailures,int? PreviousGpu,int? LatestGpu);

// A silent reading is normal. Only warn about the collection path when
// work has actually been waiting, or a worker heartbeat has stopped.
internal sealed class LearningMonitor
{
    private readonly Lock gate=new();
    private TimeProvider clock=TimeProvider.System;
    private DateTimeOffset? started,heartbeat,oldest,writtenAt,refreshedAt,backlog;
    private long collected,written,evaluated;
    private int writeFailures,trainingFailures;
    private bool retryWrite,retryTraining;
    private DateTimeOffset measuredAt;
    private int? previousGpu,latestGpu;

    internal void Start(TimeProvider time)
    {
        lock(gate)
        {
            clock=time;
            started=heartbeat=time.GetUtcNow();
        }
    }

    internal void Collected()
    {
        lock(gate)
        {
            collected++;
            oldest??=clock.GetUtcNow();
        }
    }

    internal void Written(int count)
    {
        lock(gate)
        {
            written+=count;
            writtenAt=clock.GetUtcNow();
            oldest=written>=collected ? null : writtenAt;
        }
    }

    internal void RecordTick(bool success)
    {
        lock(gate)
        {
            heartbeat=clock.GetUtcNow();
            retryWrite=!success;
            if (!success) writeFailures++;
        }
    }

    internal void Device(ResourceSample? sample)
    {
        if (sample?.GpuPercent is not (>=0 and <=100)) return;
        lock(gate)
        {
            if (sample.MeasuredAt<=measuredAt) return;
            measuredAt=sample.MeasuredAt;
            previousGpu=latestGpu;
            latestGpu=sample.GpuPercent;
        }
    }

    internal void Refresh(LearningOverview? overview,bool success)
    {
        lock(gate)
        {
            retryTraining=!success;
            if (!success) { trainingFailures++; return; }
            refreshedAt=clock.GetUtcNow();
            if (overview==null) return;
            if (overview.Latest-overview.Evaluated<PredictionSchema.MinimumTest) backlog=null;
            else if (backlog==null || overview.Evaluated!=evaluated) backlog=refreshedAt;
            evaluated=overview.Evaluated;
        }
    }

    internal LearningHealth Snapshot()
    {
        lock(gate)
        {
            var now=clock.GetUtcNow();
            string state=started==null ? "Starting" :
                now-heartbeat>TimeSpan.FromSeconds(30) || now-oldest>TimeSpan.FromSeconds(30) ? "Collection stalled" :
                retryWrite ? "Retrying storage" : retryTraining ? "Refresh failed" :
                now-(refreshedAt??started)>TimeSpan.FromMinutes(6) || now-backlog>TimeSpan.FromMinutes(10)
                    ? "Training stalled" :
                refreshedAt==null ? "Starting" : collected==0 ? "Awaiting observations" : "Healthy";
            return new(state,collected,written,writtenAt,refreshedAt,writeFailures,trainingFailures,previousGpu,latestGpu);
        }
    }
}
