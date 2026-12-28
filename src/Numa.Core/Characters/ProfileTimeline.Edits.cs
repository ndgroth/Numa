using System.Collections.ObjectModel;

namespace Numa.Core;

public static partial class ProfileTimeline
{
    // Preserve a more specific source vocabulary only for the same pair,
    // confirmed role holders and period. An untagged book stays general.
    public static ProfilePoint BindToSource(BookEdition book, ProfilePoint edit)
    {
        if (edit.TargetId == null || edit.Trait != "domination") return edit;
        var address = (edit.ActorId, edit.TargetId, edit.Trait);
        var owner = book.ProfileIdentities.At(edit.ActorId, edit.TargetId, edit.Chapter);
        bool Applies(ProfilePoint p) => p.SceneId == null && Position(p) <= Position(edit) &&
            (p.ThroughChapter == null || p.ThroughChapter >= edit.Chapter) &&
            book.ProfileIdentities.At(edit.ActorId, edit.TargetId, p.Chapter) == owner;
        var original = book.ProfileBaseline[address].LastOrDefault(Applies);
        return original != null && original.Trait != original.CatalogTrait ? edit with { Trait = original.Trait } : edit;
    }

    // Apply the shared adjustments before private changes. No reading, events,
    // or individual notes participate in this calculation.
    public static IReadOnlyList<ProfilePoint> AuthorBaseline(IReadOnlyList<ProfilePoint> source,
        IReadOnlyList<ProfilePoint> adjustments)
    {
        if (adjustments.Count == 0) return source;
        var basis = new Dictionary<long, ProfilePoint>();
        foreach (var point in source) basis[Position(point)] = point;
        return ApplyEdits(basis, adjustments.Where(p => ValidEdit(p) && p.EditRevision == null).OrderBy(Position)
            .Select(p => p with { Evidence = "Author baseline" }).ToArray());
    }

    // Keep the standing curve intact. Inserting a temporary knot directly
    // into it would change the slopes on both sides of the edited chapter.
    private sealed class ChapterOverlay(ProfilePoint[] visible, IReadOnlyList<ProfilePoint> standing,
        Dictionary<int, int> starts, IReadOnlyList<ProfilePoint>? adjusted = null)
        : ReadOnlyCollection<ProfilePoint>(visible)
    {
        internal IReadOnlyList<ProfilePoint> At(int chapter, int minute)
        {
            if (starts.TryGetValue(chapter, out int start) && minute >= start)
                return adjusted is ChapterOverlay local ? local.At(chapter, minute) : adjusted ?? this;
            return standing is ChapterOverlay other ? other.At(chapter, minute) : standing;
        }

        // A private adjustment can overlay an author's chapter-only edit.
        // Preserve the unmodified slopes before and after the author's window.
        internal ChapterOverlay WithPrivate(ProfilePoint[] edits)
        {
            var regular = ApplyEdits(standing.ToDictionary(Position), edits);
            var local = ApplyEdits(this.ToDictionary(Position), edits);
            return new(local.ToArray(), regular, starts, local);
        }
    }

    private static IReadOnlyList<ProfilePoint> ApplyEdits(Dictionary<long, ProfilePoint> baseline,
        ProfilePoint[] edits)
    {
        var lasting = edits.Where(p => p.Duration != ProfileDuration.ChapterOnly).ToArray();
        var temporary = edits.Where(p => p.Duration == ProfileDuration.ChapterOnly).ToArray();
        if (lasting.Any(p => p.Duration == ProfileDuration.FromHere))
        {
            int index = 0;
            foreach (long at in baseline.Keys.Order().ToArray())
            {
                while (index < lasting.Length && Position(lasting[index]) <= at) index++;
                if (index > 0 && lasting[index - 1].Duration == ProfileDuration.FromHere) baseline.Remove(at);
            }
        }
        foreach (var point in lasting)
            baseline[Position(point)] = point;

        var local = temporary.Length == 0 ? null : new Dictionary<long, ProfilePoint>(baseline);
        var standing = baseline.Values.OrderBy(Position).ToArray();
        if (local == null) return standing;

        // A temporary step must preserve the original approach to this
        // minute, including a gradual transition towards a later anchor.
        var starts = new Dictionary<int, int>();
        foreach (var point in temporary) starts.TryAdd(point.Chapter, point.Step ? point.Minute : 0);
        var chapters = starts.Keys;
        int next = 0;
        foreach (long at in local.Keys.Order().ToArray())
        {
            while (next < edits.Length && Position(edits[next]) <= at) next++;
            if (next > 0 && edits[next - 1].Duration == ProfileDuration.ChapterOnly &&
                edits[next - 1].Chapter == local[at].Chapter) local.Remove(at);
        }
        foreach (var point in temporary)
        {
            local[Position(point)] = point with { Step = point.Step || point.Minute == 0, ThroughChapter = point.Chapter };
        }
        foreach (var chapter in chapters)
        {
            long start = Position(chapter, 0);
            if (local.ContainsKey(start) || Boundary(chapter) is not { } entry) continue;
            local[start] = entry with { ThroughChapter = chapter };
        }
        foreach (var (time, point) in local)
            if (chapters.Contains(point.Chapter)) baseline[time] = point;
        foreach (var original in standing)
            if (chapters.Contains(original.Chapter) && !local.ContainsKey(Position(original)))
                baseline.Remove(Position(original));
        foreach (var chapter in chapters)
        {
            if (chapter == int.MaxValue || chapters.Contains(chapter + 1)) continue;
            long end = Position(chapter + 1, 0);
            if (baseline.TryGetValue(end, out var existing)) baseline[end] = existing with { Step = true };
            else if (Boundary(chapter + 1) is { } restored) baseline[end] = restored;
        }
        return new ChapterOverlay(baseline.Values.OrderBy(Position).ToArray(), standing, starts);

        ProfilePoint? Boundary(int chapter) => Evaluate(standing, chapter, 0) is { } value
            ? new(edits[0].ActorId, edits[0].TargetId, edits[0].Trait, chapter, 0, value, true,
                "Standing value at the start of the chapter.") : null;
    }
}
