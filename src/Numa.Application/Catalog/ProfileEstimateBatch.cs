using Numa.Core;

namespace Numa.Web.Services;

// Only completed, edition-derived analyses belong here. An empty set records
// a successful analysis which found no evidence for a new estimate.
public sealed record ProfileEstimateBatch(string ActorId, string? TargetId, int Chapter,
    IReadOnlyList<ProfilePoint> Points);

public interface IProfileEstimateStore
{
    Task<IReadOnlyList<ProfileEstimateBatch>> LoadEstimatesAsync(PublishedBook book, string version,
        CancellationToken token);
    Task<ProfileEstimateBatch> StoreEstimatesAsync(PublishedBook book, string version, ProfileEstimateBatch batch,
        CancellationToken token);
}
