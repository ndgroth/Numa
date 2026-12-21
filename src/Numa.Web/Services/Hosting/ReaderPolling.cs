namespace Numa.Web.Services;

internal static class ReaderPolling
{
    internal static async Task RunAsync(TimeSpan interval, CancellationToken stoppingToken,
        Func<Task> poll, bool immediately, TimeProvider? clock = null)
    {
        using var timer = new PeriodicTimer(interval, clock ?? TimeProvider.System);
        // Disposing wakes an idle wait with false. Passing the token to the wait
        // would throw on every normal shutdown, even with no work in progress.
        using var stop = stoppingToken.Register(timer.Dispose);
        if (immediately && !stoppingToken.IsCancellationRequested) await poll();
        while (await timer.WaitForNextTickAsync() && !stoppingToken.IsCancellationRequested)
            await poll();
    }
}
