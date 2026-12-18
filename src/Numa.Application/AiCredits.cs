using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

public sealed class AiCreditsException(string message) : Exception(message);

public interface IAiCreditStore
{
    Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner, Guid operation);
    Task<Guid?> ReserveAiCreditsAsync(string owner, Guid operation, int maximumCents, int reservationCents, CancellationToken token);
    Task<Guid?> ReserveAiCreditsAsync(AiCreditAccess.Authorization authorization, int reservationCents, CancellationToken token) =>
        authorization.UploadClaimToken is null
            ? ReserveAiCreditsAsync(authorization.Owner, authorization.Operation, authorization.MaximumCents, reservationCents, token)
            : throw new NotSupportedException("The credit store cannot validate this upload claim.");
    Task SettleAiCreditsAsync(Guid reservation, int chargedCents, string? generationId, decimal? providerCostUsd);
}

public sealed class AiCreditAccess(IAiCreditStore store)
{
    public const int PromptLimitCents = 100;
    public const int DefaultImportLimitCents = 1000;
    public const int MaximumImportLimitCents = 10000;
    public const decimal ProviderShare = 0.70m;
    public static IReadOnlyList<int> Packs { get; } = Array.AsReadOnly(new[] { 500, 1000, 2500, 5000 });

    public static decimal LoadedEuroPerUsd(IConfiguration config) =>
        Math.Clamp(config.GetValue("Numa:Credits:LoadedEuroPerUsd", 1.20m), 0.01m, 100m);

    public static int PriceCents(decimal costUsd, decimal loadedEuroPerUsd) =>
        (int)decimal.Ceiling(costUsd * loadedEuroPerUsd * 100 / ProviderShare);

    private readonly AsyncLocal<Authorization?> current = new();
    public Authorization? Current => current.Value;
    internal Task<IAsyncDisposable?> TryLockAsync(string owner, Guid operation) => store.TryLockAiOperationAsync(owner,operation);

    public IDisposable Authorize(string owner, Guid operation, int maximumCents, Guid? uploadClaimToken = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumCents);
        if (operation == Guid.Empty) throw new ArgumentException("Supply an operation ID.", nameof(operation));
        var previous = current.Value;
        current.Value = new(owner, operation, maximumCents, uploadClaimToken);
        return new Scope(this, previous);
    }

    public sealed record Authorization(string Owner, Guid Operation, int MaximumCents, Guid? UploadClaimToken = null);

    private sealed class Scope(AiCreditAccess access, Authorization? previous) : IDisposable
    {
        public void Dispose() => access.current.Value = previous;
    }
}
