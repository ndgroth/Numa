using System.Data.Common;
using Numa.BookStudio;

namespace Numa.Web.Services;

internal sealed class UploadProcessor(StudioWorkspace workspace, PostgresReadingStore store,
    CatalogRefreshService catalog, AiCreditAccess credits, ILogger<UploadProcessor> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        ReaderPolling.RunAsync(TimeSpan.FromSeconds(3), stoppingToken, async () =>
        {
            try
            {
                if (await store.TryClaimNextUploadAsync(stoppingToken) is { } claim)
                    await ProcessClaimAsync(claim, stoppingToken);
            }
            catch (Exception ex) when (ex is DbException or IOException or TimeoutException)
            {
                log.LogWarning(ex, "Personal upload queue temporarily unavailable.");
            }
        }, immediately: true);

    private async Task ProcessClaimAsync(UploadClaim claim, CancellationToken stoppingToken)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        using var heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(work.Token);
        var heartbeat = RenewWhileRunningAsync(claim, work, heartbeatStop.Token);
        bool published = false;
        try
        {
            if (await PrepareAsync(claim, work.Token) is { } folder)
            {
                // Publication holds the upload row in its transaction. Renew
                // once before taking that lock and retire the background renewal.
                await heartbeatStop.CancelAsync();
                await heartbeat;
                if (!await store.RenewUploadClaimAsync(claim, work.Token)) return;
                await store.CompleteUploadAsync(claim, folder, work.Token);
                published = true;
            }
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested) { }
        catch (UploadClaimLostException) { }
        catch (Exception ex) when (ex is not (OperationCanceledException or DbException or TimeoutException))
        {
            log.LogError(ex, "Could not prepare personal book {Project}.", claim.Upload.Id);
            await store.FailUploadAsync(claim, "This book could not be prepared. Retry or choose another edition.", stoppingToken);
        }
        finally
        {
            await work.CancelAsync();
            await heartbeat;
            // Keep the claim until the Studio task has returned from cancellation.
            // If PostgreSQL is unavailable or the worker crashes, the claim expires.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await store.ReleaseUploadClaimAsync(claim, timeout.Token); }
            catch (Exception ex) when (ex is OperationCanceledException or DbException or IOException or TimeoutException)
            {
                log.LogWarning("Could not release upload claim for {Project}. The claim will expire.", claim.Upload.Id);
            }
        }
        if (published) await catalog.TryRefreshAsync(stoppingToken);
    }

    private async Task RenewWhileRunningAsync(UploadClaim claim, CancellationTokenSource work, CancellationToken token)
    {
        try
        {
            await ReaderPolling.RunAsync(TimeSpan.FromSeconds(10), token, async () =>
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var progress = PublicProgress(workspace.ActiveProgress(claim.Upload.Id));
                if (!await store.RenewUploadClaimAsync(claim, timeout.Token, progress))
                    await work.CancelAsync();
            }, immediately: false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is OperationCanceledException or DbException or IOException or TimeoutException)
        {
            log.LogWarning("Could not renew the upload claim for {Project}. Pausing generation.", claim.Upload.Id);
            await work.CancelAsync();
        }
    }

    // Stage names are supplied by the preparation code. Detail may contain
    // manuscript text, character names or provider diagnostics.
    internal static string? PublicProgress(StudioStatus? status)
    {
        if (status is not { Busy: true, Stage.Length: > 0 and <= 80 } ||
            string.IsNullOrWhiteSpace(status.Stage) || status.Stage.Any(char.IsControl)) return null;
        return status.Total > 0
            ? $"{status.Stage} · {Math.Clamp(status.Completed, 0, status.Total)} / {status.Total}"
            : status.Stage;
    }

    private async Task<string?> PrepareAsync(UploadClaim claim, CancellationToken token)
    {
        var upload = claim.Upload;
        await store.RestoreUploadInputsAsync(upload.Id, workspace.Folder(upload.Id), token);
        var project = workspace.Project(upload.Id);
        if (project.Build is null)
        {
            if (upload.AiLimitCents <= 0)
            {
                await store.FailUploadAsync(claim, "Set an AI spending limit, then retry to continue from saved work.", token);
                return null;
            }

            using (credits.Authorize(upload.OwnerId, upload.Id, upload.AiLimitCents, claim.Token))
                await workspace.GenerateUploadAsync(project, upload, token);
            token.ThrowIfCancellationRequested();
            project = workspace.Project(upload.Id);
        }
        if (project.Build is not null) return workspace.BuildPath(project);

        var status = workspace.Status(upload.Id);
        log.LogWarning("Personal book {Project} stopped during {Stage}.", upload.Id, status.Stage);
        await store.FailUploadAsync(claim, status.Stage switch
        {
            "Provider payment required" or "Provider requests pending" => status.Detail,
            "AI credits required" => status.Detail,
            "Review required" => "The manuscript needs review. Check the source text before trying again.",
            _ => "Generation was interrupted. Retry to continue from the saved passages and artwork."
        }, token);
        return null;
    }
}
