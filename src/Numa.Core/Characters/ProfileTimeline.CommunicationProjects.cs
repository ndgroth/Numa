namespace Numa.Core;

public static partial class ProfileTimeline
{
    // One project per question. Multiple witnesses forwarding the same
    // account count as one source, even if the answer came via a new contact.
    private static IEnumerable<PersonalProject> CommunicationProjects(BookEdition book,Reading state,
        Scene here,string actor,string? other)
    {
        var exchanges=Experiences(book,state,here).Exchanges.TakeLast(128)
            .Where(e=>e.Revision<=state.Revision && e.Minute<=state.Minute &&
                (e.Kind=="question" && e.From==actor || e.Kind=="answer" && e.To==actor) &&
                (other==null || e.From==other || e.To==other) &&
                book.ProfileIdentities.At(actor,other,e.Chapter)==book.ProfileIdentities.At(actor,other,here.Chapter) &&
                RecallAllowed(here,state,actor,e.From==actor ? e.To : e.From))
            .OrderBy(e=>e.Revision).ThenBy(e=>e.Minute).ToArray();
        foreach (var group in exchanges.GroupBy(e=>e.Topic))
        {
            var last=group.Last();
            bool noAnswer=last.Kind=="question";
            var preferred=KnowledgeHistory.Preferred(state,actor,group.Key);
            var active=last.Received!=null && KnowledgeHistory.Current(state,last.Received);
            var confirmed=!noAnswer && active && ReferenceEquals(preferred,last.Received);
            var status=noAnswer ? "blocked" : confirmed ? "completed" : !active ? "expired" : "adapting";
            yield return new("resolve a question",status,noAnswer ? "seek a different available source" :
                confirmed ? "retain the answer" : !active ? "check for newer evidence" : "compare independent evidence",
                group.First().Revision,last.Revision,group.Count(),null,group.Count()>1 ? "cooperation" : null);
        }
    }
}
