using Numa.Core;

namespace Numa.Web.Services;

public sealed record WaitPreview(int Minutes, string Finish, int? EarlierStop, IReadOnlyList<string> Warnings);

// Build once when Plans and time opens. Editing the duration only consults
// relative deadlines and calendar units. No event is played to predict a wait.
public sealed class WaitSchedule
{
    private readonly StoryCalendar? calendar;
    private readonly bool relativeTime;
    private readonly int now, stop;
    private readonly int[] commitments, replies;
    public int Maximum { get; }
    public int? NextDeadline { get; }

    private WaitSchedule(BookEdition book, Scene scene, Reading state)
    {
        now = state.Minute;
        relativeTime = ReadingContext.UsesRelativeTime(book, state);
        Maximum = Math.Min(1440, int.MaxValue - now);
        stop = Maximum > 0 ? StoryTime.WaitDuration(book, scene, state, Maximum) : 0;
        // A date estimate can cross a season boundary. Omit future season names.
        if (book.Calendar is { } clock)
            calendar = new() { FirstYear = clock.FirstYear, DaysPerYear = clock.DaysPerYear,
                MinutesPerDay = clock.MinutesPerDay };

        int[] Offsets(IEnumerable<int?> entries) => entries.OfType<int>()
            .Where(due => due >= now && due <= now + Maximum).Select(due => due - now).ToArray();
        commitments = Offsets(ReadingReview.Commitments(book, scene, state).Select(c => c.Deadline));
        replies = Offsets(Correspondence.Review(book, scene, state).Where(m => m.Direction == "Sent")
            .Select(m => m.ReplyDeadline));
        NextDeadline = commitments.Concat(replies).Where(d => d > 0).Min(d => (int?)d);
    }

    internal static WaitSchedule For(BookEdition book, Scene scene, Reading state) => new(book, scene, state);

    public WaitPreview? Preview(int? requested, bool clockTarget = false)
    {
        if (requested is not int minutes || minutes < 1 || minutes > Maximum) return null;
        var warnings = new List<string>();
        void Describe(int[] times, string singular, string plural)
        {
            void Add(int count, string when)
            {
                if (count > 0) warnings.Add($"{count} {(count == 1 ? singular : plural)} due {when}");
            }
            Add(times.Count(t => t == 0), "now");
            var before = times.Where(t => t > 0 && t < minutes).ToArray();
            if (before.Length > 0)
                Add(before.Length, before.Length == 1 ? $"in {before[0]} min" :
                    $"before the requested finish · first in {before.Min()} min");
            Add(times.Count(t => t == minutes), "at the requested finish");
        }
        Describe(commitments, "commitment", "commitments");
        Describe(replies, "reply", "replies");
        var finish = relativeTime && !clockTarget ? ReadingContext.ElapsedTime(now + minutes) :
            ReadingContext.StoryClock(calendar, now + minutes);
        return new(minutes, finish, stop < minutes ? stop : null, warnings);
    }
}
