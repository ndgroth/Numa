using System.Diagnostics;
using System.Diagnostics.Metrics;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Per execution of an import. A resumed run reports its own work only.
// Billing and reservations remain with the provider and the credit ledger.
public sealed record ImportEffort(long Milliseconds,long Requests,long Retries,long InputTokens,long OutputTokens,
    long PricedResponses,decimal ReportedUsd,int Reused,int ModelAttempts);

internal sealed class ImportMeasurement : IDisposable
{
    private static readonly AsyncLocal<ImportMeasurement?> Active=new();
    private readonly ImportMeasurement? previous=Active.Value;
    private readonly MeterListener listener=new();
    private readonly long started=Stopwatch.GetTimestamp();
    private long requests,retries,input,output,priced;
    private int reused,attempts;
    private decimal cost;
    private readonly Lock sync=new();

    internal ImportMeasurement()
    {
        listener.InstrumentPublished=(instrument,meter)=>
        {
            if (instrument==StoryMetrics.ProviderRequests || instrument==StoryMetrics.ProviderRetries ||
                instrument==StoryMetrics.ProviderCost || instrument==StoryMetrics.ProviderTokens)
                meter.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((instrument,value,tags,_)=>
        {
            if (Active.Value!=this) return;
            if (instrument==StoryMetrics.ProviderRequests) Interlocked.Add(ref requests,value);
            else if (instrument==StoryMetrics.ProviderRetries) Interlocked.Add(ref retries,value);
            else foreach (var tag in tags)
            {
                if (tag.Key!="direction") continue;
                if (tag.Value is "input") Interlocked.Add(ref input,value);
                if (tag.Value is "output") Interlocked.Add(ref output,value);
            }
        });
        listener.SetMeasurementEventCallback<double>((_,value,_,_)=>
        {
            if (Active.Value!=this || !double.IsFinite(value) || value is <0 or >1_000_000) return;
            lock (sync)
            {
                priced++;
                cost+=(decimal)value;
            }
        });
        listener.Start();
        Active.Value=this;
    }

    internal static void Checkpoint()
    {
        if (Active.Value is {} job) Interlocked.Increment(ref job.reused);
    }

    internal static void Attempt()
    {
        if (Active.Value is {} job) Interlocked.Increment(ref job.attempts);
    }

    internal static ImportEffort? Snapshot()
    {
        if (Active.Value is not {} job) return null;
        lock (job.sync)
            return new((long)Stopwatch.GetElapsedTime(job.started).TotalMilliseconds,job.requests,job.retries,
                job.input,job.output,job.priced,job.cost,job.reused,job.attempts);
    }

    public void Dispose()
    {
        Active.Value=previous;
        listener.Dispose();
    }
}
