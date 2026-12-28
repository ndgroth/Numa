using Numa.Core;

namespace Numa.Web.Services;

// Older books may introduce participants directly in a scene. Build the
// validation sets once per load, independent of the number of proposals.
public sealed class ProfilePointValidator(BookEdition edition)
{
    public const int AuthorLimit = 2048;
    // One chapter and scope per batch, matching the profile_estimates constraint.
    public const int EstimateLimit = 41;
    public const int DiscoveryLimit = 128;
    public const int OccurrenceLimit = 64;
    private readonly HashSet<int> chapters = edition.Scenes.Select(s => s.Chapter).ToHashSet();
    private readonly HashSet<string> actors = edition.Characters.Select(c => c.Id)
        .Concat(edition.ProfileCastNames.Keys)
        .Concat(edition.Scenes.SelectMany(s => s.People.Select(p => p.Id).Append(s.ViewpointId)))
        .Where(id => id != "source-narrator").ToHashSet(StringComparer.Ordinal);

    private bool Includes(string actor, string? target, int chapter) =>
        actors.Contains(actor) && target != actor && (target == null || actors.Contains(target)) &&
        chapters.Contains(chapter);

    private static bool ValidPoint(ProfilePoint point) =>
        point.Minute is >= 0 and < ProfileTimeline.MinutesPerChapter && point.Value is >= 0 and <= 100 &&
        point.EditRevision == null && !point.SceneOnly && ProfileCharacteristic.ValidKey(point.Trait);

    public void ValidateAuthorPoints(IReadOnlyList<ProfilePoint> points)
    {
        if (points.Count > AuthorLimit) throw new InvalidDataException("An edition can have up to 2048 author adjustments.");
        var seen = new HashSet<(string Actor, string? Target, string Trait, int Chapter, int Minute)>();
        foreach (var point in points)
            if (point == null || !Includes(point.ActorId, point.TargetId, point.Chapter) ||
                !ValidPoint(point) || !Enum.IsDefined(point.Duration) || point.Evidence != null ||
                point.SceneId != null || point.ThroughChapter != null ||
                !seen.Add((point.ActorId, point.TargetId, point.CatalogTrait, point.Chapter, point.Minute)))
                throw new InvalidDataException("Author adjustments need distinct valid scores without reading evidence.");
    }

    public void ValidateEstimates(ProfileEstimateBatch batch)
    {
        if (!Includes(batch.ActorId, batch.TargetId, batch.Chapter) || batch.Points is not { Count: <= EstimateLimit })
            throw new InvalidDataException("Invalid scope or size for a profile analysis.");
        var seen = new HashSet<(string Trait, int Minute)>();
        foreach (var point in batch.Points)
            if (point == null || point.ActorId != batch.ActorId || point.TargetId != batch.TargetId ||
                point.Chapter != batch.Chapter || point.ThroughChapter != null && point.ThroughChapter != batch.Chapter ||
                !point.Step || point.Duration != ProfileDuration.UntilNextPoint ||
                !ValidPoint(point) || !seen.Add((point.CatalogTrait, point.Minute)) ||
                string.IsNullOrWhiteSpace(point.Evidence) || point.Evidence.Length > 600 || point.Evidence.Contains('\0') ||
                point.SceneId != null && edition.FindScene(point.SceneId)?.Chapter != batch.Chapter)
                throw new InvalidDataException("A profile estimate needs a valid value, chapter and citation.");
    }

    public static bool ValidTraitLabel(string label) => label is { Length: >= 2 and <= 60 } &&
        label == label.Trim() && char.IsLetter(label[0]) &&
        label.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'' or '’');

    public void ValidateDiscoveries(IReadOnlyList<ApprovedTrait> traits)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (traits.Count > DiscoveryLimit) throw new InvalidDataException("Too many approved characteristics.");
        int total = 0;
        foreach (var trait in traits)
        {
            if (trait == null || trait.Version != 1 || !ProfileCharacteristic.ValidKey(trait.Key) ||
                !ValidTraitLabel(trait.Label) || !keys.Add(trait.Key) || !labels.Add(trait.Label) ||
                trait.Occurrences is not { Count: >= 2 and <= OccurrenceLimit } ||
                (total += trait.Occurrences.Count) > AuthorLimit ||
                ProfileCharacteristic.Find(trait.Label) is { } reserved && reserved.Key != trait.Key)
                throw new InvalidDataException("Each characteristic needs a distinct name and at least two citations.");
            var known = ProfileCharacteristic.Find(trait.Key);
            var seen = new HashSet<(string Actor, string? Target, string Scene, int Start)>();
            foreach (var item in trait.Occurrences)
            {
                if (item == null || item.SceneId == null ||
                    edition.FindScene(item.SceneId) is not { Ending: false, HistoryScope: null, ReplyReturn: null } scene ||
                    !Includes(item.ActorId, item.TargetId, scene.Chapter) || item.Value is < 0 or > 100 ||
                    item.Minute is < 0 or >= ProfileTimeline.MinutesPerChapter ||
                    item.Length is < 8 or > 320 || item.Start < 0 || item.Start > scene.Passage.Length - item.Length ||
                    char.IsLowSurrogate(scene.Passage[item.Start]) ||
                    char.IsHighSurrogate(scene.Passage[item.Start + item.Length - 1]) ||
                    scene.Passage.AsSpan(item.Start, item.Length).IsWhiteSpace() ||
                    known != null && (known.Key != trait.Key || known.Directed != (item.TargetId != null)) ||
                    !seen.Add((item.ActorId, item.TargetId, item.SceneId, item.Start)))
                    throw new InvalidDataException("An approved characteristic needs valid chapter evidence and compatible scope.");
            }
        }
    }
}
