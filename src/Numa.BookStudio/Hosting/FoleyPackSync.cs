using System.Data.Common;
using System.Text.Json;
using Numa.Foley;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed class FoleyPackSync(IServiceProvider services, ILogger<FoleyPackSync> log) : BackgroundService
{
    private volatile string status = "Checking local sound packs…";
    public string Status => status;

    private volatile FoleyPackIndex? databaseIndex;
    public FoleyPackIndex? DatabaseIndex => databaseIndex;
    public bool CanSearchByMeaning => databaseIndex != null && services.GetService<IStoryMemoryRanker>() is OllamaMemoryRanker;

    internal async Task<IReadOnlyList<FoleyPackClip>?> ByMeaningAsync(string query,
        IEnumerable<FoleyPackClip> candidates, CancellationToken token)
    {
        if (services.GetService<IStoryMemoryRanker>() is not OllamaMemoryRanker ranker) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        try { return await ranker.SearchFoleyAsync(query, candidates, timeout.Token); }
        catch (Exception ex) when (!token.IsCancellationRequested && SemanticFailure(ex))
        {
            log.LogWarning("Sound search by meaning unavailable ({Failure}).", ex.GetType().Name);
            return null;
        }
    }

    private static bool SemanticFailure(Exception ex) => ex is HttpRequestException or
        IOException or InvalidOperationException or InvalidDataException or TimeoutException or
        OperationCanceledException or DbException or JsonException;

    internal async Task SyncAsync(CancellationToken token)
    {
        var index = services.GetRequiredService<FoleyPackIndex>();
        status = $"Checking {index.Clips.Count:N0} local recordings against PostgreSQL.";
        var store = services.GetRequiredService<PostgresReadingStore>();
        var added = await store.ImportFoleyPacksAsync(index, token);
        var saved = await store.LocalFoleyIndexAsync(token);
        if (saved is null)
        {
            status = "No local packs installed.";
            return;
        }
        databaseIndex = saved;
        var shared = saved.Clips.Count(c => c.SharedEligible);
        status = $"{saved.Clips.Count:N0} recordings in PostgreSQL ({added:N0} added). " +
            $"{shared:N0} shared and {saved.Clips.Count - shared:N0} local only.";
        log.LogInformation("Foley sync added {Added} recordings. Total {Total}, shared {Shared}.",
            added, saved.Clips.Count, shared);
        if (shared > 0 && services.GetService<IStoryMemoryRanker>() is OllamaMemoryRanker ranker)
        {
            try
            {
                var vectors = await ranker.IndexFoleyAsync(token);
                log.LogInformation("Indexed {Count} new CC0 descriptions in pgvector.", vectors);
            }
            catch (Exception ex) when (!token.IsCancellationRequested && SemanticFailure(ex))
            {
                log.LogWarning("Optional sound indexing unavailable ({Failure}).", ex.GetType().Name);
                status += " Semantic indexing unavailable. Keyword and UCS search are ready.";
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Local previews remain usable while PostgreSQL starts, or if Studio
        // was launched without a database. Resolve the store only when needed.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await SyncAsync(stoppingToken);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException
                or DbException or TimeoutException or JsonException or ArgumentException or FormatException
                or UnauthorizedAccessException)
            {
                log.LogWarning("Foley import attempt {Attempt} failed ({Failure}).", attempt, ex.GetType().Name);
                if (attempt >= 3 || ex is not (DbException { IsTransient: true } or TimeoutException or IOException))
                {
                    status = "Foley import incomplete. Book Studio will retry on its next start.";
                    return;
                }
                status = "Waiting for the local sound catalogue. Book Studio will retry automatically.";
                await Task.Delay(TimeSpan.FromSeconds(15 * attempt), stoppingToken);
            }
        }
    }
}
