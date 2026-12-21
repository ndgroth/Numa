using Numa.Core;
using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Filter the viewpoint's review. Passing a deadline alone cannot establish
// whether a promise was broken or completed out of sight.
internal sealed class CommitmentBrowser
{
    internal enum When { Any, Past, Now, Upcoming, Undated }
    internal enum Responder { Any, Me, Them }

    public string Person { get; set; } = "";
    public CommitmentKind? Kind { get; set; }
    public Responder Answer { get; set; }
    public When Due { get; set; }
    public bool Active => Person.Length > 0 || Kind != null || Answer != Responder.Any || Due != When.Any;

    public CommitmentNote[] Results(ViewpointNotes notes, int? minute) => notes.Outstanding.Where(n =>
        (Person.Length == 0 || n.Person == Person) &&
        (Kind == null || n.Kind == Kind) &&
        (Answer == Responder.Any || n.Kind == CommitmentKind.Offer && n.MyAnswer == (Answer == Responder.Me)) &&
        (Due switch
        {
            When.Past => n.Deadline < minute,
            When.Now => minute.HasValue && n.Deadline == minute,
            When.Upcoming => n.Deadline > minute,
            When.Undated => n.Deadline == null,
            _ => true
        })).ToArray();

    public static AgreementTimeline? Timeline(ViewpointNotes notes, CommitmentNote note) =>
        note.Origin is int origin ? notes.Agreements.FirstOrDefault(a =>
            a.Origin == origin && a.Person == note.Person && a.Steps.Count != 0) : null;

    public static IEnumerable<ChoiceCard> Actions(IEnumerable<CommitmentNote> displayed, ReadingView? view, int segment)
    {
        if (view == null) return [];
        return displayed.Where(n => n.Origin != null && n.Person != null)
            .SelectMany(n => view.Contacts.Where(p => p.Name == n.Person)
                .SelectMany(p => ReaderSubjects.ConversationChoices(view, p, segment, n.Origin)))
            .DistinctBy(c => c.Id).Take(StoryEngine.MaximumSuggestions);
    }
}
