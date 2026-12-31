using Numa.Web.Services;

namespace Numa.Checks;

internal static class ResourceSamplingChecks
{
    private sealed class Clock : TimeProvider
    {
        internal int Seconds;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => TimeSpan.FromSeconds(Seconds).Ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
    }

    internal static async Task RunAsync()
    {
        Storage();
        Check.That(InferenceResources.MachinePercent(60,80,20)==40 &&
            InferenceResources.MachinePercent(80,80,0)==0 && InferenceResources.MachinePercent(0,0,9)==100 &&
            InferenceResources.MachinePercent(30,10,20)==null && InferenceResources.MachinePercent(0,0,0)==null,
            "Machine utilization must count idle time once and reject inconsistent counters.");
        Check.That(InferenceResources.ParseVideoMemory(" 9023, 16384\r\n")== (9023,16384) &&
            InferenceResources.ParseVideoMemory("0,8192")== (0,8192) &&
            new[] { "n/a,1000","2,1","-1,2","1,0","20 MiB, 100 MiB","5,8\n6,9","1,2,3",new string('1',120) }
                .All(value => InferenceResources.ParseVideoMemory(value)==null),
            "Only one plausible adapter reading should be admitted.");

        var clock = new Clock();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var caller = new AsyncLocal<string?> { Value="request" };
        int calls = 0;
        bool captured = false;
        async Task<ResourceSample> Sample(CancellationToken token)
        {
            captured |= caller.Value != null;
            int n = Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            if (n == 2) throw new IOException("Synthetic failure");
            return new(clock.GetUtcNow(),n,4096,8192,1000,2000);
        }
        await using var shared = new InferenceResources(clock,Sample);
        Check.That(calls==0 && shared.Current.MeasuredAt==default,"Initial access should return an empty observation.");
        var limit = TimeSpan.FromSeconds(5);
        await entered.Task.WaitAsync(limit);
        Check.That(Enumerable.Range(0,128).All(_ => shared.Current.CpuPercent==null) && calls==1 && !captured,
            "Readers should share one worker without copying their execution context.");
        release.SetResult();
        await shared.WhenIdleAsync().WaitAsync(limit);
        var first = shared.Current;
        clock.Seconds = 9;
        Check.That(first.CpuPercent==1 && shared.Current==first && calls==1,"The sampler refreshed too frequently.");
        clock.Seconds = 10;
        _ = shared.Current;
        await shared.WhenIdleAsync().WaitAsync(limit);
        Check.That(shared.Current==first && calls==2,"A failed refresh must retain its old timestamp and wait before retrying.");
        clock.Seconds = 30;
        Check.That(calls==2 && shared.Current==first,"An idle host polled or blocked while retrieving its last observation.");
        await shared.WhenIdleAsync().WaitAsync(limit);
        Check.That(shared.Current.CpuPercent==3 && shared.Current.MeasuredAt==clock.GetUtcNow(),
            "A later successful sample must supersede stale data.");

        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new InferenceResources(clock,async token =>
        {
            blocked.SetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan,token); }
            finally { stopped.SetResult(); }
            throw new InvalidOperationException();
        });
        _ = pending.Current;
        await blocked.Task.WaitAsync(limit);
        await pending.DisposeAsync().AsTask().WaitAsync(limit);
        clock.Seconds += 20;
        Check.That(stopped.Task.IsCompleted && pending.Current.MeasuredAt==default && pending.WhenIdleAsync().IsCompleted,
            "Disposal must stop in-flight observation and disable future polling.");

        // The default constructor may read host counters but never launches a utility.
        await using var passive = new InferenceResources();
        _ = passive.Current;
        await passive.WhenIdleAsync().WaitAsync(limit);
        var actual = passive.Current;
        Check.That(actual.MeasuredAt!=default && actual.CpuPercent is >= 0 and <= 100 &&
            actual.VramFreeMiB==null && actual.VramTotalMiB==null &&
            (OperatingSystem.IsWindows() ? actual.RamAvailableBytes>=0 && actual.RamTotalBytes>=actual.RamAvailableBytes :
                actual.ProcessCpu && actual.RamAvailableBytes==null && actual.RamTotalBytes==null),
            "The default monitor must distinguish machine and process statistics without querying a GPU.");
        Console.WriteLine("Passed bounded host measurements, unavailable devices, refresh coalescing, shutdown and storage totals.");
    }

    private static void Storage()
    {
        var id = Guid.NewGuid();
        Check.That(PostgresReadingStore.ValidStorageRequest("reader",id,"digest",0) &&
            !PostgresReadingStore.ValidStorageRequest(" ",id,"digest",1) &&
            !PostgresReadingStore.ValidStorageRequest("reader",Guid.Empty,"digest",1) &&
            !PostgresReadingStore.ValidStorageRequest("reader",id,"",1) &&
            !PostgresReadingStore.ValidStorageRequest("reader",id,"digest",-1),
            "An incomplete reading identity must be rejected before acquiring a connection.");
        var inline = new ReadingStorage(512,0,0,0,false,0);
        var segmented = inline with { JournalBytes=3_000_000_000, JournalRows=8192,
            PlanBytes=96, Pending=true, NoteBytes=64 };
        Check.That(inline.TotalBytes==512 && segmented.TotalBytes==3_000_000_672 &&
            (segmented with { JournalRows=0, Pending=false }).TotalBytes==segmented.TotalBytes,
            "The original payloads must retain their 64-bit totals.");
        Check.That((segmented with {PrivateBytes=240,FeedbackBytes=80}).TotalBytes==3_000_000_992,
            "Theory, position and response payloads must be counted exactly once.");
        Check.Throws<OverflowException>(() => _ = (segmented with { HeadBytes=long.MaxValue }).TotalBytes,
            "Storage totals should never wrap to negative values.");
    }
}
