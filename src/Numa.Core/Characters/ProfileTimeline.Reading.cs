namespace Numa.Core;

public static partial class ProfileTimeline
{
    private static bool ValidEdit(ProfilePoint point) =>
        point.Value is >= 0 and <= 100 && point.Chapter >= 0 && point.Minute is >= 0 and < MinutesPerChapter &&
        point.SceneId == null && point.ThroughChapter == null && Enum.IsDefined(point.Duration);

    // Keep the continuous manuscript and edit curve separate from private
    // events. A reaction cannot alter the slope leading up to its cause.
    public static IReadOnlyList<ProfilePoint> Resolve(BookEdition book, Reading state,
        string actorId, string? targetId, string trait)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || actorId == targetId ||
            book.FindScene(state.SceneId) is not { } here) return [];
        var history = Experiences(book, state, here);
        if (targetId != null) trait = ProfileCharacteristic.CatalogKey(trait);
        var key = history.Current(actorId, targetId, trait);
        var direct = ResolveDirect(book, here, history, key);
        return targetId != null && ProfileCharacteristic.Find(trait)?.DynamicRelationship == true
            ? new RelationshipInputs(book, state, here, history, key).Combine(direct) : direct;
    }

    private static IReadOnlyList<ProfilePoint> ResolveDirect(BookEdition book, Scene here, Evolution history, Track key)
    {
        if (key.Owners != default) return Dated(book, here, history, key);
        var (basis, curve) = Project(book, here, history, key);
        return curve?.Visible() ?? basis;
    }

    // The inspector and chart need the history. Live dialogue and ranking
    // need a single sample and should not render all earlier chapter points.
    private static (IReadOnlyList<ProfilePoint> Basis, ExperienceCurve? Curve) Project(
        BookEdition book, Scene here, Evolution history, Track key) =>
        Project(here, history, key, OnRoute(book, here, history, key), history.Chapters);

    private static (IReadOnlyList<ProfilePoint> Basis, ExperienceCurve? Curve) Project(
        Scene here, Evolution history, Track key, IReadOnlyList<ProfilePoint> source, IReadOnlySet<int> visited)
    {
        var basis = Edited(history, key, source);
        return (basis, history.Changes.TryGetValue(key, out var changes)
            ? new ExperienceCurve(key, basis, changes, history.Edits.GetValueOrDefault(key) ?? [],
                Position(here.Chapter, history.Elapsed), visited, history) : null);
    }

    internal static int? BeforeExperience(BookEdition book, Reading state, string actorId, string? targetId, string trait)
    {
        if (state.BookId != book.Id || state.Edition != book.Edition || actorId == targetId ||
            book.FindScene(state.SceneId) is not { } here) return null;
        var history = Experiences(book, state, here);
        var key = history.Current(actorId, targetId, targetId == null ? trait : ProfileCharacteristic.CatalogKey(trait));
        return Evaluate(Edited(history, key, OnRoute(book, here, history, key)), here.Chapter, history.Elapsed);
    }

    private static IReadOnlyList<ProfilePoint> Edited(Evolution history, Track key, IReadOnlyList<ProfilePoint> basis)
    {
        if (!history.Edits.TryGetValue(key, out var edits)) return basis;
        return basis is ChapterOverlay overlay ? overlay.WithPrivate(edits) : ApplyEdits(basis.ToDictionary(Position), edits);
    }

    private static bool HasReset(BookEdition book, Reading state, Scene here, string actorId, string? targetId,
        string trait, long start, long now)
    {
        var history = Experiences(book, state, here);
        return OnRoute(book, here, history, history.Current(actorId, targetId, trait))
            .Any(point => Position(point) > start && Position(point) <= now);
    }

    private static IReadOnlyList<ProfilePoint> OnRoute(BookEdition book, Scene here, Evolution history, Track key)
    {
        var address = (key.Actor, key.Target, key.Trait);
        var source = book.ProfileBaseline[address];
        var author = book.ProfileAuthors[address];
        if (key.Owners == default) return OnRoute(book, here, history, source, author);
        bool Belongs(ProfilePoint p) => key.Owners == book.ProfileIdentities.At(key.Actor, key.Target, p.Chapter);
        return OnRoute(book, here, history, source.Where(Belongs), author.Where(Belongs));
    }

    private static IReadOnlyList<ProfilePoint> OnRoute(BookEdition book, Scene here, Evolution history,
        IEnumerable<ProfilePoint> source, IEnumerable<ProfilePoint> author)
    {
        var baseline = new Dictionary<long, ProfilePoint>();
        foreach (var point in source)
        {
            if (point.SceneId is { } id)
            {
                if (point.SceneOnly && id != here.Id || point.Chapter > here.Chapter || book.FindScene(id) is not { } origin ||
                    origin.Chapter != point.Chapter || origin.HistoryScope != here.HistoryScope ||
                    !history.Observed.Contains(id)) continue;
            }
            // A manuscript event in a wholly skipped chapter didn't happen
            // on this path. Dated assessments apply throughout their period.
            else if (point.Step && point.ThroughChapter == null && point.Chapter < here.Chapter &&
                !history.Chapters.Contains(point.Chapter)) continue;
            baseline[Position(point)] = point;
        }
        return AuthorBaseline(baseline.Values.OrderBy(Position).ToArray(), author.ToArray());
    }

    private static bool AttitudeTrack(string trait) => trait is "trust" or "loyalty" or "suspicion" or "resentment";

}
