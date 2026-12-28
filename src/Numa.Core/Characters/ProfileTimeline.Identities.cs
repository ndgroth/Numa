using System.Collections.ObjectModel;

namespace Numa.Core;

// Keep the published role as the address. This second key partitions a
// role's private history. An unassigned date can only match its own chapter.
internal readonly record struct ProfileOwners(string? Actor, string? Target, int? Unassigned);

internal sealed class ProfileIdentityIndex
{
    internal static ProfileIdentityIndex Empty { get; } = new(new Dictionary<string, IReadOnlyDictionary<int, string>>());
    private readonly Dictionary<string, Dictionary<int, string>> roles;

    internal ProfileIdentityIndex(IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> source) =>
        roles = source.ToDictionary(p => p.Key, p => new Dictionary<int, string>(p.Value), StringComparer.Ordinal);

    internal ProfileOwners At(string actor, string? target, int chapter)
    {
        if (roles.Count == 0) return default;
        var first = roles.GetValueOrDefault(actor);
        var second = target == null ? null : roles.GetValueOrDefault(target);
        if (first == null && second == null) return default;
        string? a = first?.GetValueOrDefault(chapter), b = second?.GetValueOrDefault(chapter);
        bool unknown = first != null && a == null || second != null && b == null;
        return new(a, b, unknown ? chapter : null);
    }
}

public static partial class ProfileTimeline
{
    public static ProfilePoint? SourcePoint(IReadOnlyList<ProfilePoint> track, int chapter, int minute)
    {
        if (track is RelationshipTrack dynamicTrack) return dynamicTrack.Source(chapter, minute);
        if (track is DatedTrack dated) track = dated.ForChapter(chapter);
        return track.LastOrDefault(p => p.Chapter < chapter || p.Chapter == chapter && p.Minute <= minute);
    }

    // Chart samples must select the same owner as a live decision at that
    // chapter. In particular neither a spline nor an onward edit may cross
    // from one holder of a role to another.
    private sealed class DatedTrack(ProfilePoint[] visible, ProfileIdentityIndex identities, Track key,
        Dictionary<ProfileOwners, IReadOnlyList<ProfilePoint>> series) : ReadOnlyCollection<ProfilePoint>(visible)
    {
        internal IReadOnlyList<ProfilePoint> ForChapter(int chapter) =>
            series.GetValueOrDefault(identities.At(key.Actor, key.Target, chapter)) ?? [];

        internal double? At(int chapter, int minute) => EvaluateCurve(ForChapter(chapter), chapter, minute);
    }

    private static IReadOnlyList<ProfilePoint> Dated(BookEdition book, Scene here, Evolution history, Track key)
    {
        var address = (key.Actor, key.Target, key.Trait);
        var identities = book.ProfileIdentities;
        history.Dates.TryGetValue(key with { Owners = default }, out var recorded);
        if (recorded == null && !book.ProfileBaseline.Contains(address) && !book.ProfileAuthors.Contains(address))
            return [];
        // Partition once, even when a generic label has many holders.
        ProfileOwners At(int chapter) => identities.At(key.Actor, key.Target, chapter);
        var manuscript = book.ProfileBaseline[address].ToLookup(p => At(p.Chapter));
        var authors = book.ProfileAuthors[address].ToLookup(p => At(p.Chapter));
        var owners = manuscript.Select(g => g.Key).Concat(authors.Select(g => g.Key)).ToHashSet();
        if (recorded != null) owners.UnionWith(recorded);
        var visited = recorded == null ? null : history.Chapters.ToLookup(At);

        var series = new Dictionary<ProfileOwners, IReadOnlyList<ProfilePoint>>();
        var visible = new List<ProfilePoint>();
        foreach (var owner in owners)
        {
            var source = OnRoute(book, here, history, manuscript[owner], authors[owner]);
            var (basis, curve) = Project(here, history, key with { Owners = owner }, source,
                visited == null ? history.Chapters : visited[owner].ToHashSet());
            var track = curve?.Visible() ?? basis;
            series.Add(owner, track);
            foreach (var point in track)
                if (At(point.Chapter) == owner) visible.Add(point);
        }
        return new DatedTrack(visible.OrderBy(Position).ToArray(), identities, key, series);
    }
}
