using Numa.Core;

namespace Numa.BookStudio;

internal static partial class HistoryReactions
{
    internal static string ContactId(AlternativeHistory path) => EditionCompiler.HistoryKey(path)+".contact";
    internal static string WaitId(AlternativeHistory path) => EditionCompiler.HistoryKey(path)+".pause";
    internal static string EventId(AlternativeHistory path) => EditionCompiler.HistoryKey(path)+".response";

    internal static void Bind(BookEdition book,AlternativeHistory path,HistoryReaction reaction,
        Scene origin,StoryAction commit,Scene dilemma,Scene reckoning,string changed)
    {
        var scope=EditionCompiler.HistoryKey(path);
        if (book.FormatVersion<BookEdition.FutureFormat || origin.ViewpointId!=path.Viewpoint ||
            dilemma.HistoryScope!=scope || reckoning.HistoryScope!=scope || commit.To!=dilemma.Id ||
            !commit.Add.Contains(changed) || dilemma.Passage!=path.Story.Dilemma ||
            path.Counterpart!=reaction.ActorId || origin.People.Find(p=>p.Id==reaction.ActorId) is not {} person ||
            book.EventRules.Count>=BookEdition.EventRuleLimit)
            throw new InvalidDataException("Rebuild the character response for the current intervention.");

        // The commitment never needs the other person. Only a separate, optional
        // contact in the new situation can cause this private memory.
        dilemma.People.Add(new()
        {
            Id=person.Id,Name=person.Name,SubjectName=origin.ViewpointName,ObservesActions=true
        });
        var seen=scope+".seen";
        var paused=scope+".paused";
        var acted=scope+".acted";
        book.Facts.Add(new() { Id=seen,Kind="knowledge",Label=reaction.Knowledge,KnownTo=[person.Id],ReaderVisible=false });
        book.Facts.Add(new() { Id=paused,Kind="event",Label=reaction.Trigger,KnownTo=[path.Viewpoint],ReaderVisible=false });
        book.Facts.Add(new() { Id=acted,Kind="event",Label=reaction.Trigger,KnownTo=[person.Id],ReaderVisible=false });
        dilemma.Actions.Add(new()
        {
            Id=ContactId(path),Label=reaction.Contact.Label,Aliases=reaction.Contact.Aliases,
            Passage=reaction.Contact.Passage,WitnessSummary=reaction.Contact.Passage,
            Requires=[changed],Forbids=[seen],Add=[seen],
            EmotionalEffect=new(person.Id,reaction.Emotion,reaction.Knowledge,reaction.Reunion)
        });
        dilemma.Actions.Add(new()
        {
            Id=WaitId(path),Label=reaction.Wait.Label,Aliases=reaction.Wait.Aliases,
            Passage=reaction.Wait.Passage,Minutes=1,Requires=[changed,seen],Forbids=[paused,acted],Add=[paused]
        });

        // Any elapsed minute can resolve the initiative. Only someone staying
        // here and able to see it discovers the gesture. No later choice or
        // ending requires it, and the private editorial aim stays in Studio.
        var id=EventId(path);
        book.EventRules.Add(new(id,new(dilemma.Id,ContactId(path)),person.Id,dilemma.Id,reaction.Trigger)
        {
            Delay=1,Permanent=true,Initiative=new(10),Topic=id,Evidence=reaction.Trigger,
            Requires=[changed],ActorKnows=[seen],Add=[acted],
            Discoveries=[new(dilemma.Id,reaction.Behavior) { Sense="sight" }]
        });
    }
}
