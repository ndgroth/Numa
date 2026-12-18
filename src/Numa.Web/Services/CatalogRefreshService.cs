namespace Numa.Web.Services;

// Ownership and publication can change without inserting another edition.
public sealed class CatalogRefreshService(PostgresReadingStore store, BookCatalog catalog, ILogger<CatalogRefreshService> logger) : BackgroundService
{
    private readonly SemaphoreSlim refresh = new(1,1);
    private long revision = -1;

    internal async Task RefreshAsync(CancellationToken token = default)
    {
        await refresh.WaitAsync(token);
        try
        {
            var next = await store.CatalogRevisionAsync();
            if (next == revision) return;
            catalog.Replace(await store.LoadCatalogAsync(token:token));
            revision = next;
        }
        finally { refresh.Release(); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not refresh the published book catalogue; retaining the previous snapshot.");
            }
        }
    }
}
