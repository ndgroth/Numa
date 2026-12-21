namespace Numa.Web.Services;

// Ownership and publication can change without inserting another edition.
public sealed class CatalogRefreshService : BackgroundService
{
    private readonly SemaphoreSlim refresh = new(1,1);
    private readonly Func<CancellationToken, Task<long>> readRevision;
    private readonly Func<CancellationToken, Task<IReadOnlyList<StoredEdition>>> readCatalog;
    private readonly BookCatalog catalog;
    private readonly ILogger<CatalogRefreshService> logger;
    private readonly TimeProvider clock;
    private long revision = -1;
    internal CatalogHeartbeat Heartbeat { get; }

    public CatalogRefreshService(PostgresReadingStore store, BookCatalog catalog, ILogger<CatalogRefreshService> logger,
        TimeProvider clock) : this(store.CatalogRevisionAsync, store.LoadCatalogAsync, catalog, logger, clock) { }

    internal CatalogRefreshService(Func<CancellationToken, Task<long>> readRevision,
        Func<CancellationToken, Task<IReadOnlyList<StoredEdition>>> readCatalog, BookCatalog catalog,
        ILogger<CatalogRefreshService> logger, TimeProvider clock)
    {
        this.readRevision = readRevision;
        this.readCatalog = readCatalog;
        this.catalog = catalog;
        this.logger = logger;
        this.clock = clock;
        Heartbeat = new(clock);
    }

    internal async Task RefreshAsync(CancellationToken token = default)
    {
        var started = clock.GetTimestamp();
        var outcome = "failed";
        try
        {
            await refresh.WaitAsync(token);
            try
            {
                var next = await readRevision(token);
                token.ThrowIfCancellationRequested();
                var changed = next != revision;
                if (changed)
                {
                    var records = await readCatalog(token);
                    catalog.Replace(records, token);
                    revision = next;
                }
                Heartbeat.MarkCurrent();
                outcome = changed ? "reloaded" : "unchanged";
            }
            finally { refresh.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            outcome = "cancelled";
            throw;
        }
        finally
        {
            var tag = new KeyValuePair<string, object?>("outcome", outcome);
            StoryMetrics.CatalogRefreshes.Add(1, tag);
            StoryMetrics.CatalogRefreshDuration.Record(clock.GetElapsedTime(started).TotalMilliseconds, tag);
        }
    }

    // Publication and review commit in PostgreSQL before a local refresh.
    // A failed refresh leaves the revision pending for the normal poll.
    internal async Task<bool> TryRefreshAsync(CancellationToken token = default)
    {
        try
        {
            await RefreshAsync(token);
            return true;
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            logger.LogWarning("Catalogue refresh failed ({Failure}). Retaining the previous snapshot until the next poll.",
                ex.GetType().Name);
            return false;
        }
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        ReaderPolling.RunAsync(CatalogHeartbeat.Interval, stoppingToken,
            () => TryRefreshAsync(stoppingToken), immediately: false, clock);
}

// Replicas already poll the database for catalogue changes. Health probes
// share the successful poll, including when the revision did not change.
internal sealed class CatalogHeartbeat(TimeProvider clock)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);
    private long checkedAt = long.MinValue;

    internal void MarkCurrent() => Interlocked.Exchange(ref checkedAt, clock.GetTimestamp());

    internal bool Fresh
    {
        get
        {
            var last = Interlocked.Read(ref checkedAt);
            return last != long.MinValue && clock.GetElapsedTime(last) < Interval * 3;
        }
    }
}
