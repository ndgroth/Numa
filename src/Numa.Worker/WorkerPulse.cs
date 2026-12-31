namespace Numa.Supervision;

// Only an explicitly supervised Windows worker inherits a rendezvous id.
// The two named events carry no commands, prompts or secrets. Heartbeats
// indicate process responsiveness only.
internal sealed class WorkerPulse : IAsyncDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Task monitor;
    internal CancellationToken Token => stop.Token;

    internal WorkerPulse()
    {
        var channel = Environment.GetEnvironmentVariable("NUMA_WORKER_CHANNEL");
        monitor = OperatingSystem.IsWindows() && Guid.TryParseExact(channel, "N", out var id)
            ? MonitorAsync(id) : Task.CompletedTask;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task MonitorAsync(Guid id)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            do
            {
                // Only the supervisor keeps handles between ticks. If it
                // exits, stop gracefully instead of leaving a hidden orphan.
                using var pulse = EventWaitHandle.OpenExisting($@"Local\Numa-{id:N}-pulse");
                using var shutdown = EventWaitHandle.OpenExisting($@"Local\Numa-{id:N}-stop");
                if (shutdown.WaitOne(0))
                {
                    await stop.CancelAsync();
                    return;
                }
                pulse.Set();
            } while (await timer.WaitForNextTickAsync(Token));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException)
        {
            await stop.CancelAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        await monitor;
        stop.Dispose();
    }
}
