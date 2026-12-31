using System.Text.Json.Serialization;

namespace Numa.Core;

public enum ProfileDuration { UntilNextPoint, ChapterOnly, FromHere }

// A step takes effect at this point. Gradual anchors describe a transition
// from the preceding point. A null target describes the actor alone.
public sealed record ProfilePoint(string ActorId, string? TargetId, string Trait, int Chapter, int Minute,
    int Value, bool Step = false, string? Evidence = null, string? SceneId = null, int? ThroughChapter = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ProfileDuration Duration = ProfileDuration.UntilNextPoint,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? EditRevision = null)
{
    [JsonIgnore] public string CatalogTrait => TargetId == null ? Trait : ProfileCharacteristic.CatalogKey(Trait);
    // A projected discovery can be about a particular scene, rather than a
    // standing trait. This ephemeral restriction is never an author edit.
    [JsonIgnore] public bool SceneOnly { get; init; }

    // A measurement or observed action, distinct from an explicit change.
    // Chapter snapshots use Step for validity even without a sudden event.
    [JsonIgnore] public bool IsObservation { get; init; }
}

public static partial class ProfileTimeline
{
    // Reserve one week of story minutes on each chapter's chart interval.
    // Changing pages, revisiting a sentence or waiting in real time has no effect.
    public const int MinutesPerChapter = 7 * 24 * 60;
    private const int HistoryLimit = 4096;

    public static int Elapsed(BookEdition book, Reading state) =>
        book.FindScene(state.SceneId) is { } scene
            ? Elapsed(book, state, scene, state.Revision, state.Minute)
            : 0;

    private static int Elapsed(BookEdition book, Reading state, Scene scene, int revision, int minute)
    {
        int first = Math.Max(0, state.Turns.Count - HistoryLimit);
        for (int i = Math.Min(revision, state.Turns.Count) - 1; i >= first; i--)
        {
            var turn = state.Turns[i];
            if (turn.Revision != i + 1 || turn.Minute > minute) continue;
            if (book.FindScene(turn.FromSceneId) is { } from &&
                from.Chapter == scene.Chapter && from.HistoryScope == scene.HistoryScope) continue;
            return Offset(turn.Minute);
        }
        // For a truncated journal report only the time covered by the window.
        return Offset(first > 0 ? state.Turns[first].Minute :
            book.Scenarios.Find(s => s.Id == state.ScenarioId)?.StartMinute ?? 0);

        int Offset(int start) => Math.Clamp(minute - start, 0, MinutesPerChapter - 1);
    }

    private static long Position(int chapter, int minute) => (long)chapter * MinutesPerChapter + minute;
    private static long Position(ProfilePoint point) => Position(point.Chapter, point.Minute);

    public static int? Evaluate(IReadOnlyList<ProfilePoint> track, int chapter, int minute) =>
        Rating(EvaluateCurve(track, chapter, minute));

    private static int? Rating(double? score) => score is { } value
            ? (int)Math.Round(value, MidpointRounding.AwayFromZero) : null;

    // A sorted, single track has no value before its first observation. Use
    // cubic Hermite segments with slopes limited by both adjacent secants.
    // This preserves monotonicity even when anchors are minutes apart.
    public static double? EvaluateCurve(IReadOnlyList<ProfilePoint> track, int chapter, int minute)
    {
        if (minute is < 0 or >= MinutesPerChapter) throw new ArgumentOutOfRangeException(nameof(minute));
        if (track is RelationshipTrack dynamicTrack) return dynamicTrack.At(chapter, minute);
        if (track is DatedTrack dated) return dated.At(chapter, minute);
        if (track is ExperiencedTrack experienced) return experienced.Curve.At(Position(chapter, minute));
        if (track is ChapterOverlay overlay) track = overlay.At(chapter, minute);
        long x = Position(chapter, minute);
        int low = 0, high = track.Count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (Position(track[middle]) <= x) low = middle + 1;
            else high = middle;
        }
        if (low == 0) return null;
        var a = track[low - 1];
        if (a.ThroughChapter < chapter) return null;
        if (low == track.Count || !Connects(a, track[low]) || x == Position(a)) return a.Value;
        var b = track[low];
        double width = Position(b) - Position(a);
        double t = (x - Position(a)) / width;
        double delta = b.Value - a.Value;
        double incoming = low < 2 || !Connects(track[low - 2], a) ? 0 : Slope(track[low - 2], a);
        double outgoing = low + 1 == track.Count || !Connects(b, track[low + 1]) ? 0 : Slope(b, track[low + 1]);
        double left = Limited(incoming * width, delta);
        double right = Limited(outgoing * width, delta);
        double value = a.Value + t * t * (3 - 2 * t) * delta +
            t * (1 - t) * ((1 - t) * left - t * right);
        return Math.Clamp(value, Math.Min(a.Value, b.Value), Math.Max(a.Value, b.Value));

        static bool Connects(ProfilePoint from, ProfilePoint to) =>
            !to.Step && (from.ThroughChapter == null || from.ThroughChapter >= to.Chapter ||
                to.Minute == 0 && from.ThroughChapter == to.Chapter - 1);
        static double Slope(ProfilePoint from, ProfilePoint to) =>
            (double)(to.Value - from.Value) / (Position(to) - Position(from));
        static double Limited(double slope, double delta) =>
            slope * delta > 0 ? Math.CopySign(Math.Min(Math.Abs(slope), Math.Abs(delta)), delta) : 0;
    }
}
