using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Numa.BookStudio;

namespace Numa.Web.Services;

public sealed class UploadService(AuthenticationStateProvider identity, PostgresReadingStore store,
    ReaderLibrary library, CatalogRefreshService catalog, StripeMarketplace payments)
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0013", Justification = "Resolve the current reader at the operation boundary.")]
    private async Task<string?> AccountIdAsync()
    {
        var principal = (await identity.GetAuthenticationStateAsync()).User;
        return principal.HasClaim("numa.account", "true") ? principal.FindFirstValue(ClaimTypes.NameIdentifier) : null;
    }

    private async Task<string> RequireAccountAsync() =>
        await AccountIdAsync() ?? throw new UnauthorizedAccessException("Sign in to manage your uploads.");

    public async Task<bool> IsAdministratorAsync(CancellationToken token = default) =>
        await AccountIdAsync() is { } id && await store.IsAdministratorAsync(id, token);

    public async Task<IReadOnlyList<PersonalUpload>> MineAsync(CancellationToken token = default) =>
        await store.MyUploadsAsync(await RequireAccountAsync(), token);

    public async Task<IReadOnlyList<PersonalUpload>> PendingAsync(CancellationToken token = default) =>
        await store.PendingUploadsAsync(await RequireAccountAsync(), token);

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

    public async Task<bool> SubmitAsync(Guid id, int revision, int priceCents)
    {
        var owner = await RequireAccountAsync();
        if (priceCents > 0 && !await payments.PayoutsReadyAsync(owner))
            throw new InvalidOperationException("Complete author payout setup before submitting a paid book.");
        await store.SubmitUploadAsync(owner,id,revision,priceCents);
        return await catalog.TryRefreshAsync();
    }

    public async Task RetryAsync(Guid id, int revision, int limit)
    {
        var owner = await RequireAccountAsync();
        if (limit is < 100 or > AiCreditAccess.MaximumImportLimitCents)
            throw new AiCreditsException("Enter a total AI spending limit between €1 and €100.");
        if (await store.AvailableAiCreditsAsync(owner) == 0)
            throw new AiCreditsException("Add AI credits before retrying this manuscript.");
        await store.RetryUploadAsync(owner, id, revision, limit);
    }

    public async Task<bool> ReviewAsync(Guid id, int revision, bool approve, string? reason)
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
        return await catalog.TryRefreshAsync();
    }

    public async Task<ReadingView> PreviewAsync(Guid id, ReaderLibrary? reader = null)
    {
        var upload = (await PendingAsync()).SingleOrDefault(u => u.Id == id)
            ?? throw new InvalidOperationException("This submission is no longer waiting for review.");
        await catalog.RefreshAsync();
        return await (reader ?? library).PreviewUploadAsync(upload.BookId, upload.Edition);
    }
}
