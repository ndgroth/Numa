using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

internal enum ShelfFilter { All, Unstarted, Reading, Favourites, Finished, Together }
internal sealed record TogetherReading(Guid Id, string Role, string Route, bool Waiting, bool Finished,
    DateTimeOffset Updated = default)
{
    internal string Link => $"/together/{Id:D}";
    internal string Action => Waiting ? "Open lobby" : Finished ? "Revisit ending" : "Resume together";
}

internal sealed record ShelfTarget(string Action, string? Link, string? Detail, DateTimeOffset? Activity = null, RunCard? Run = null);

// Use only the reader's existing shelf summaries. Keep the order supplied by
// RefreshRuns so a matching older path can be resumed without opening its story.
internal sealed record ShelfListing(BookCard Book, RunCard[] Solo, TogetherReading[] Shared, bool HasSharedRoute)
{
    internal bool CanReadTogether => !Book.Personal && HasSharedRoute;
    internal bool MatchingReadings { get; private init; }
    // Keep playtests available for inspection and deletion without counting them as reading progress.
    private IEnumerable<RunCard> Progress => Solo.Where(run => !run.IsDebug);
    internal RunCard? Resume => Progress.FirstOrDefault(Active);
    internal TogetherReading? Room => Shared.FirstOrDefault(room => !room.Waiting && !room.Finished)
        ?? Shared.FirstOrDefault(room => room.Waiting && !room.Finished);
    internal DateTimeOffset? LastActive => new[] { Progress.FirstOrDefault()?.LastActive, Shared.FirstOrDefault()?.Updated }.Max();
    internal static string ReadingLink(RunCard run) => $"/read/{run.Id:D}";
    internal static string ReadingTitle(RunCard run) => run.IsDebug ? $"Debug reading · {run.SceneTitle}" : run.SceneTitle;
    private static bool Active(RunCard run) => !run.Ended && !run.IsPicker;

    // Both the home screen and library cover open the latest active reading.
    // Pending invitations and viewpoint pickers never displace an active path.
    internal ShelfTarget Open(bool together = false)
    {
        var room = Room;
        if (!together && Resume is { } run && (room is null || room.Waiting || run.LastActive >= room.Updated))
        {
            var detail = run.PathName ?? run.Viewpoint ?? run.SceneTitle;
            if (run.Chapter > 0) detail += $" · Chapter {run.ChapterLabel ?? run.Chapter.ToString()}";
            return new("Continue reading", ReadingLink(run), detail, run.LastActive, run);
        }
        if (room is not null)
            return new(room.Action, room.Link, $"{room.Role} · {room.Route}", room.Waiting ? null : room.Updated);
        if (together) return new("Read together", $"/together/start/{Book.Id}", null);
        if (Progress.FirstOrDefault(r => r.IsPicker && !r.Ended) is { } picker)
            return new("Choose a viewpoint", ReadingLink(picker), null);
        return new("Start reading", null, null);
    }

    internal bool Matches(ShelfFilter filter, bool favourite) => filter switch
    {
        ShelfFilter.Unstarted => Progress.All(r => r.IsPicker && !r.Ended) && Shared.All(s => s.Waiting && !s.Finished),
        ShelfFilter.Reading => Progress.Any(Active) || Shared.Any(s => !s.Finished),
        ShelfFilter.Finished => Progress.Any(r => r.Ended) || Shared.Any(s => s.Finished),
        ShelfFilter.Together => CanReadTogether,
        ShelfFilter.Favourites => favourite,
        _ => true
    };

    internal ShelfListing? Search(string term)
    {
        bool Contains(string? value) => ReaderDiscovery.Contains(value, term);
        if (string.IsNullOrWhiteSpace(term) || Contains(Book.Title) || Contains(Book.Author) ||
            Book.Genres?.Any(Contains) == true) return this;

        var solo = Solo.Where(r => Contains(r.PathName) || Contains(ReadingTitle(r)) || Contains(r.Viewpoint)).ToArray();
        var shared = Shared.Where(s => Contains(s.Role) || Contains(s.Route)).ToArray();
        return solo.Length + shared.Length == 0 ? null : this with { Solo = solo, Shared = shared, MatchingReadings = true };
    }
}
