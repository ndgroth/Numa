namespace Numa.Web.Services;

public sealed record CandidateImage(string Extension, byte[] Bytes)
{
    public decimal? CostUsd { get; init; }
    public bool Reused { get; init; }
}

public interface IGeneratedImageCache
{
    Task<CandidateImage> GetOrCreateImageAsync(byte[] requestHash, Func<CancellationToken,Task<CandidateImage>> create,
        CancellationToken token);
}

public sealed record PaidImage(CandidateImage Image, string Owner, Guid Reservation, int ChargedCents, string? GenerationId);

public interface IPaidImageCache : IGeneratedImageCache
{
    Task<CandidateImage> GetOrCreatePaidImageAsync(byte[] requestHash, Func<CancellationToken,Task<PaidImage>> create,
        CancellationToken token);
}
