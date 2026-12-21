using Numa.Core;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Operate only on a reader's projected mailbox and the letters they have
// already seen in the text. A deadline is measured on the story clock.
internal sealed class CorrespondenceBrowser
{
    internal enum When { Any, Overdue, Now, Upcoming }

    public string Person { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Query { get; set; } = "";
    public string Direction { get; set; } = "";
    public MailFollowUpKind? FollowUp { get; set; }
    public When Due { get; set; }
    public bool DeadlinesFirst { get; set; }
    public bool Active => Person.Length > 0 || Channel.Length > 0 || Query.Length > 0 || Direction.Length > 0 ||
        FollowUp != null || Due != When.Any || DeadlinesFirst;

    // Embedded letters carry no inferred sender, channel, deadline or follow-up.
    public bool IncludePassages => (Direction is "" or "In passage") && Person.Length == 0 &&
        Channel.Length == 0 && FollowUp == null && Due == When.Any;

    public static string[] Options(IEnumerable<string?> values) => values.OfType<string>()
        .Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.Ordinal)
        .Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    public static IEnumerable<WrittenRecord> Visible(ReadingView view, ViewpointNotes notes, int segment, int seenThrough) =>
        notes.VisibleMail(view, segment, seenThrough);

    public WrittenRecord[] Results(IReadOnlyList<WrittenRecord> entries, int minute)
    {
        var matches = entries.Where(m =>
            (Person.Length == 0 || m.Person == Person) &&
            (Channel.Length == 0 || m.Channel == Channel) &&
            (Due switch
            {
                When.Overdue => m.ReplyDeadline < minute,
                When.Now => m.ReplyDeadline == minute,
                When.Upcoming => m.ReplyDeadline > minute,
                _ => true
            }) && m.Matches(Query, Direction, FollowUp));
        return (DeadlinesFirst
            ? matches.OrderBy(m => m.ReplyDeadline == null).ThenBy(m => m.ReplyDeadline).ThenByDescending(m => m.Turn)
            : matches.OrderByDescending(m => m.Turn)).ToArray();
    }
}
