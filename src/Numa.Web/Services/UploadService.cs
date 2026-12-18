using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Numa.BookStudio;

namespace Numa.Web.Services;

public sealed class UploadService(AuthenticationStateProvider identity, PostgresReadingStore store,
    ReaderLibrary library, StudioWorkspace workspace, CatalogRefreshService catalog, StripeMarketplace payments)
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Resolve the current reader at the operation boundary.")]
    private async Task<string?> AccountIdAsync()
    {
        var principal = (await identity.GetAuthenticationStateAsync()).User;
        return principal.HasClaim("numa.account", "true") ? principal.FindFirstValue(ClaimTypes.NameIdentifier) : null;
    }

    private async Task<string> RequireAccountAsync() =>
        await AccountIdAsync() ?? throw new UnauthorizedAccessException("Sign in to manage your uploads.");

    public async Task<bool> IsAdministratorAsync() =>
        await AccountIdAsync() is { } id && await store.IsAdministratorAsync(id);

    public async Task<IReadOnlyList<PersonalUpload>> MineAsync()
    {
        var uploads = await store.MyUploadsAsync(await RequireAccountAsync());
        return uploads.Select(upload => upload.Status == "processing"
            ? upload with { Progress = ProgressFor(upload.Id) } : upload).ToList();
    }

    private string ProgressFor(Guid id)
    {
        var status = workspace.Status(id);
        if (!status.Busy) return "Preparing your book…";
        return status.Total > 0 ? $"{status.Stage} · {status.Completed} / {status.Total}" : status.Stage;
    }

    public async Task<IReadOnlyList<PersonalUpload>> PendingAsync() =>
        await store.PendingUploadsAsync(await RequireAccountAsync());

    public async Task<EditionPlaytestReport?> PlaytestAsync(Guid id)
    {
        var owner = await RequireAccountAsync();
        var upload = (await store.MyUploadsAsync(owner)).SingleOrDefault(u => u.Id == id)
            ?? (await store.PendingUploadsAsync(owner)).SingleOrDefault(u => u.Id == id);
        if (upload is null)
            throw new InvalidOperationException("The import report is unavailable.");
        if (upload.Status is "processing" or "failed") return null;
        var report = await store.EditorialFileAsync(upload.BookId,upload.Edition,"authoring/" + EditionPlaytest.FileName,default);
        return report is null ? null : System.Text.Json.JsonSerializer.Deserialize<EditionPlaytestReport>(report,System.Text.Json.JsonSerializerOptions.Web);
    }

    public async Task<bool> PayoutsReadyAsync() => await payments.PayoutsReadyAsync(await RequireAccountAsync());

    public async Task SubmitAsync(Guid id, int revision, int priceCents)
    {
        var owner = await RequireAccountAsync();
        if (priceCents > 0 && !await payments.PayoutsReadyAsync(owner))
            throw new InvalidOperationException("Complete author payout setup before submitting a paid book.");
        await store.SubmitUploadAsync(owner,id,revision,priceCents);
        await catalog.RefreshAsync();
    }

    public async Task RetryAsync(Guid id, int limit)
    {
        var owner = await RequireAccountAsync();
        if (limit is < 100 or > AiCreditAccess.MaximumImportLimitCents)
            throw new AiCreditsException("Enter a total AI spending limit between €1 and €100.");
        if (await store.AvailableAiCreditsAsync(owner) == 0)
            throw new AiCreditsException("Add AI credits before retrying this manuscript.");
        await store.RetryUploadAsync(owner,id,limit);
    }

    public async Task ReviewAsync(Guid id, int revision, bool approve, string? reason)
    {
        var admin = await RequireAccountAsync();
        if (approve)
        {
            var upload = (await store.PendingUploadsAsync(admin)).SingleOrDefault(item => item.Id == id && item.Revision == revision)
                ?? throw new InvalidOperationException("The upload has changed. Refresh the review queue.");
            if (upload.PriceCents > 0 && !await payments.PayoutsReadyAsync(upload.OwnerId))
                throw new InvalidOperationException("The author needs to complete payout setup before this book can be approved for sale.");
        }
        await store.ReviewUploadAsync(admin,id,revision,approve,reason);
        await catalog.RefreshAsync();
    }

    public async Task<ReadingView> PreviewAsync(Guid id, ReaderLibrary? reader = null)
    {
        var upload = (await PendingAsync()).SingleOrDefault(u => u.Id == id)
            ?? throw new InvalidOperationException("This submission is no longer waiting for review.");
        await catalog.RefreshAsync();
        return await (reader ?? library).PreviewUploadAsync(upload.BookId, upload.Edition);
    }
}
