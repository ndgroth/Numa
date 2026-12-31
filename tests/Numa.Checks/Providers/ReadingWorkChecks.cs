using System.Collections.Concurrent;
using Numa.Intelligence;

namespace Numa.Checks;

internal static class ReadingWorkChecks
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal static async Task RunAsync()
    {
        await PriorityAsync();
        await CancellationAsync();
        await CapacityAsync();
        await IsolationAsync();
    }

    private static async Task PriorityAsync()
    {
        var queue = new ReadingWorkQueue(1);
        var started = Signal();
        var release = Signal();
        var order = new ConcurrentQueue<string>();
        Task<string> Schedule(string name, ReadingPriority priority) => queue.RunAsync(priority, async () =>
        {
            order.Enqueue(name);
            if (name == "running")
            {
                started.SetResult();
                await release.Task.WaitAsync(Limit);
            }
            return name;
        }, default);
        var running = Schedule("running", ReadingPriority.Speculative);
        await started.Task.WaitAsync(Limit);
        var waiting = new[]
        {
            Schedule("draft", ReadingPriority.Speculative), Schedule("review", ReadingPriority.Committed),
            Schedule("selected", ReadingPriority.Foreground), Schedule("another", ReadingPriority.Foreground),
            Schedule("second review", ReadingPriority.Committed),
            Schedule("journal", ReadingPriority.Reflection), Schedule("continuity",ReadingPriority.Continuity)
        };
        Check.That(order.SequenceEqual(["running"]), "New work interrupted the active inference.");
        release.SetResult();
        await Task.WhenAll(waiting.Append(running)).WaitAsync(Limit);
        Check.That(order.SequenceEqual(["running","selected","another","continuity","review","second review","journal","draft"]),
            "Submitted choices must overtake queued reviews and drafts while preserving order within a priority.");
    }

    private static async Task CancellationAsync()
    {
        var queue = new ReadingWorkQueue(1);
        using var active = new CancellationTokenSource();
        using var queued = new CancellationTokenSource();
        var started = Signal();
        var calls = 0;
        Task<int> Record() => Task.FromResult(Interlocked.Increment(ref calls));
        var running = queue.RunAsync(ReadingPriority.Speculative, async () =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan,active.Token);
            return -1;
        }, active.Token);
        await started.Task.WaitAsync(Limit);
        var pending = queue.RunAsync(ReadingPriority.Foreground,Record,queued.Token);
        queued.Cancel();
        await Check.ThrowsAsync<OperationCanceledException>(() => pending.WaitAsync(Limit),
            "A canceled waiter kept waiting for a model slot.");
        await Check.ThrowsAsync<OperationCanceledException>(() =>
            queue.RunAsync(ReadingPriority.Foreground,Record,queued.Token).WaitAsync(Limit),
            "A previously withdrawn request joined the queue.");
        var failed = queue.RunAsync<int>(ReadingPriority.Committed, () => throw new InvalidDataException(), default);
        var next = queue.RunAsync(ReadingPriority.Speculative, Record, default);
        Check.That(calls == 0 && !running.IsCompleted, "Canceling queued work disrupted the running task.");
        active.Cancel();
        await Check.ThrowsAsync<OperationCanceledException>(() => running.WaitAsync(Limit), "Running cancellation was lost.");
        await Check.ThrowsAsync<InvalidDataException>(() => failed.WaitAsync(Limit), "The failed job did not retain its error.");
        Check.That(await next.WaitAsync(Limit) == 1 && calls == 1, "A cancellation or exception leaked capacity.");
    }

    private static async Task CapacityAsync()
    {
        var queue = new ReadingWorkQueue(2);
        var full = Signal();
        var release = Signal();
        var running = 0;
        var entered = 0;
        Task<int> Schedule(int index) => queue.RunAsync(ReadingPriority.Committed, async () =>
        {
            var concurrent = Interlocked.Increment(ref running);
            try
            {
                Check.That(concurrent <= 2, "The model ran above its configured capacity.");
                if (Interlocked.Increment(ref entered) == 2) full.TrySetResult();
                await release.Task.WaitAsync(Limit);
                return index;
            }
            finally { Interlocked.Decrement(ref running); }
        }, default);
        var jobs = Enumerable.Range(0,66).Select(Schedule).ToArray();
        await full.Task.WaitAsync(Limit);
        Check.That(entered == 2 && running == 2, "The queue did not occupy exactly its two available slots.");
        await Check.ThrowsAsync<TimeoutException>(() => Schedule(66),
            "More than 64 pending requests were admitted.");
        release.SetResult();
        var results = await Task.WhenAll(jobs).WaitAsync(Limit);
        Check.That(running == 0 && entered == jobs.Length && results.SequenceEqual(Enumerable.Range(0,jobs.Length)),
            "The bounded queue lost a request, ran it twice, or delivered a result to the wrong caller.");
    }

    private static async Task IsolationAsync()
    {
        var local = new ReadingWorkQueue(1);
        var other = new ReadingWorkQueue(1);
        var owner = new AsyncLocal<string?>();
        var entered = Signal();
        var release = Signal();
        owner.Value = "first";
        var first = local.RunAsync(ReadingPriority.Foreground, async () =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(Limit);
            return owner.Value;
        }, default);
        await entered.Task.WaitAsync(Limit);
        owner.Value = "second";
        var second = local.RunAsync(ReadingPriority.Committed, () => Task.FromResult(owner.Value), default);
        owner.Value = "third";
        var independent = await other.RunAsync(ReadingPriority.Committed, () => Task.FromResult(owner.Value), default)
            .WaitAsync(Limit);
        Check.That(independent == "third" && !second.IsCompleted, "A busy queue blocked an independent provider.");
        release.SetResult();
        Check.That(await first.WaitAsync(Limit) == "first" && await second.WaitAsync(Limit) == "second" &&
            owner.Value == "third", "One reader inherited another reader's request scope.");
    }
}
