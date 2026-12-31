using System.Diagnostics;
using Numa.Web.Services;

namespace Numa.Intelligence;

// Confirmed work outlives the page that submitted it. One worker owns a
// reading at a time. A different reading can run even if a local model is busy.
internal sealed class ReadingReviewQueue<T>(int capacity=512, int hostedConcurrency=8,int localSlots=1) : IAsyncDisposable
    where T : class
{
    private sealed class Entry(ReadingJob job)
    {
        internal readonly ReadingJob Job = job;
        internal readonly CancellationTokenSource Stop = new(TimeSpan.FromMinutes(2));
        internal readonly TaskCompletionSource<T?> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly Lock gate = new();
    private readonly Dictionary<(string Owner,Guid Reading),Entry> active = [];
    private readonly ReadingWorkQueue local = new(Math.Clamp(localSlots,1,8),capacity);
    private readonly ReadingWorkQueue hosted = new(hostedConcurrency,capacity);
    private bool closed;

    internal Task<T?>? Find(ReadingJob job)
    {
        lock (gate) return active.TryGetValue((job.Owner,job.ReadingId),out var current) && current.Job==job
            ? current.Result.Task : null;
    }

    internal Task<T?> Start(ReadingJob job,bool onDevice,Func<CancellationToken,Task<T?>> run,
        bool observer=false)
    {
        var key = (job.Owner,job.ReadingId);
        lock (gate)
        {
            if (closed) return Task.FromResult<T?>(null);
            if (active.TryGetValue(key,out var existing))
                return existing.Job == job ? existing.Result.Task : Task.FromResult<T?>(null);
            if (active.Count >= capacity) return Task.FromResult<T?>(null);
            var entry = new Entry(job);
            active.Add(key,entry);
            // Never inherit the request's model allowance, scoped progress
            // handler or Blazor synchronization context into a new operation.
            using (ExecutionContext.SuppressFlow())
                _ = Task.Run(() => ExecuteAsync(entry,observer ? null : onDevice ? local : hosted,run));
            return entry.Result.Task;
        }
    }

    private async Task ExecuteAsync(Entry entry, ReadingWorkQueue? queue,Func<CancellationToken,Task<T?>> run)
    {
        using var activity = StoryMetrics.Start("committed-reading-work")?.SetTag("reading",entry.Job.ReadingId)
            ?.SetTag("revision",entry.Job.Revision);
        T? result = null;
        try
        {
            var token = entry.Stop.Token;
            // A remote worker owns its own execution slot. Its observers are
            // bounded by the same admission cap, without blocking inference.
            result = queue==null ? await run(token) :
                await queue.RunAsync(ReadingPriority.Committed,()=>run(token),token,entry.Job.Owner);
        }
        catch (OperationCanceledException) when (entry.Stop.IsCancellationRequested)
        {
            activity?.SetTag("outcome","cancelled");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Optional reviews must never reject a turn which is already saved.
            // Provider errors can contain private text. Record only the type.
            activity?.SetStatus(ActivityStatusCode.Error)?.SetTag("error.type",error.GetType().Name);
        }
        finally
        {
            lock (gate)
            {
                active.Remove((entry.Job.Owner,entry.Job.ReadingId));
                entry.Result.TrySetResult(result);
                entry.Stop.Dispose();
            }
        }
    }

    internal async Task InterruptAsync(string owner, Guid id, int revision)
    {
        Task<T?> completion;
        Task cancellation;
        lock (gate)
        {
            if (!active.TryGetValue((owner,id),out var current) || current.Job.Revision > revision) return;
            completion = current.Result.Task;
            cancellation = current.Stop.CancelAsync();
        }
        await cancellation.ConfigureAwait(false);
        // Wait for the worker's write or cancellation AND the release of
        // its per-reading provider lease before submitting another action.
        await completion.ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        Task[] pending;
        lock (gate)
        {
            closed = true;
            pending = active.Values.SelectMany(e => new Task[] { e.Stop.CancelAsync(),e.Result.Task }).ToArray();
        }
        await Task.WhenAll(pending).ConfigureAwait(false);
    }
}
