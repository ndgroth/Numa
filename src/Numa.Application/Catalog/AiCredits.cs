using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

public interface IAiCreditStore
{
    Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner, Guid operation);
    Task<Guid?> ReserveAiCreditsAsync(string owner, Guid operation, int maximumCents, int reservationCents, CancellationToken token);
    Task<Guid?> ReserveAiCreditsAsync(AiCreditAccess.Authorization authorization, int reservationCents, CancellationToken token) =>
        authorization is { UploadClaimToken: null, ReadingId: null, ReadingLimitCents: null }
            ? ReserveAiCreditsAsync(authorization.Owner, authorization.Operation, authorization.MaximumCents, reservationCents, token)
            : throw new NotSupportedException("The credit store cannot enforce this authorization.");
    Task<long> ReadingSpendAsync(string owner, Guid readingId, CancellationToken token = default) =>
        throw new NotSupportedException("The credit store cannot report spending for a reading.");
    Task SettleAiCreditsAsync(Guid reservation, int chargedCents, string? generationId, decimal? providerCostUsd);
}

public sealed partial class AiCreditAccess(IAiCreditStore store, InferenceResources? resources=null,IInferenceCapacity? capacity=null,
    ReadingPredictions? predictions=null)
{
    internal InferenceResources? Resources { get; }=resources;
    internal ReadingPredictions? Learning { get; }=predictions;
    // The host owns one executor alongside the operation authorizations.
    // Independent hosts and test stores never share their activity history.
    internal AiExecutor Executor { get; } = new(localSlots:capacity?.LocalSlots ?? 1,
        resolvePredictions:predictions==null ? null : ()=>predictions.Current,
        sampleResources:()=>resources?.Current is {} s ? new(s.MeasuredAt,s.CpuPercent,s.RamAvailableBytes,s.VramFreeMiB) : null);
    // The sound endpoint has already checked the owner and visible reading
    // window. Telemetry supplies no permission to contact a provider.
    public IDisposable ObserveMedia(string owner,StoredRun row,int part=0,int? start=null,int? end=null,
        CancellationToken token=default)
    {
        var job=new ReadingJob(owner,row.Save.State.Id,row.Revision,row.Save.EditionDigest,Guid.NewGuid());
        return new ReadingWork(job,executor:Executor)
        {
            SoundReceipt=start is int from && end is int through ?
                Executor.BeginMix(job,new(part,from,through),token) : null
        };
    }
    public const int PromptLimitCents = GenerationSettings.MaximumTurnLimitCents;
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

    public Task<long> ReadingSpendAsync(string owner, Guid readingId, CancellationToken token = default) =>
        store.ReadingSpendAsync(owner, readingId, token);

    public IDisposable Authorize(string owner, Guid operation, int maximumCents, Guid? uploadClaimToken = null) =>
        Begin(new(owner, operation, maximumCents, uploadClaimToken));

    public IDisposable AuthorizeReading(string owner, Guid operation, int maximumCents, Guid readingId, int readingLimitCents,
        string? model = null)
    {
        if (readingId == Guid.Empty) throw new ArgumentException("Supply a reading ID.", nameof(readingId));
        if (ReadingWork.Current?.Identity is { } job &&
            (job.Owner != owner || job.ReadingId != readingId || job.Operation != operation))
            throw new AiCreditsException("This authorization belongs to another reading operation.");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(readingLimitCents);
        return Begin(new(owner, operation, maximumCents)
            { ReadingId = readingId, ReadingLimitCents = readingLimitCents, Model = model });
    }

    private IDisposable Begin(Authorization authorization)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorization.Owner);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(authorization.MaximumCents);
        if (authorization.Operation == Guid.Empty) throw new ArgumentException("Supply an operation ID.", nameof(authorization));
        var previous = current.Value;
        current.Value = authorization;
        return new Scope(this, previous);
    }

    public sealed record Authorization(string Owner, Guid Operation, int MaximumCents, Guid? UploadClaimToken = null)
    {
        public Guid? ReadingId { get; init; }
        public int? ReadingLimitCents { get; init; }
        public string? Model { get; init; }
    }

    private sealed class Scope(AiCreditAccess access, Authorization? previous) : IDisposable
    {
        public void Dispose() => access.current.Value = previous;
    }
}
