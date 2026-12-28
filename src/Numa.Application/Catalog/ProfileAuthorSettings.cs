using Numa.Core;

namespace Numa.Web.Services;

public sealed record ProfileAuthorSettings(long Revision, IReadOnlyList<ProfilePoint> Points)
{
    public IReadOnlyList<ApprovedTrait> Discoveries { get; init; } = [];
}

// Coordinates belong to the digest checked by the author store. Proposals
// and their prose never enter the author document or a saved reading.
public sealed record TraitOccurrence(string ActorId, string? TargetId, string SceneId, int Start, int Length,
    int Minute, bool Situational, int Value);

public sealed record ApprovedTrait(int Version, string Key, string Label, IReadOnlyList<TraitOccurrence> Occurrences);

public interface IProfileDiscoveryStore
{
    Task<long> SaveDiscoveriesAsync(PublishedBook book, long expected, IReadOnlyList<ApprovedTrait> discoveries,
        CancellationToken token);
}

public interface IProfileAuthorStore
{
    Task<ProfileAuthorSettings> LoadAuthorProfilesAsync(PublishedBook book, CancellationToken token);
    Task<ProfileAuthorSettings> SaveAuthorProfilesAsync(PublishedBook book, long expected,
        IReadOnlyList<ProfilePoint> points, CancellationToken token);
}
