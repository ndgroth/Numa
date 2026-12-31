using Numa.Core;

namespace Numa.Web.Services;

internal static class CharacterJournal
{
    internal static (string Name,string Outcome)? Subject(PublishedBook book,SavedRun save,RecordedTurn step)
    {
        if (save.Generation is not {CharacterJournal:true,Mode:GenerationMode.FullyDynamic,Model:not null} settings ||
            !settings.Valid() || step.After.Reflection!=null || step.Origin.ViewpointName is not {Length:>0 and <=120} name ||
            step.Turn.Attempt?.Result=="failure" || step.Turn.Participation!=null ||
            !ReadingContext.IsDecision(book.Book,step.Origin,step.Before,step.After,step.Turn) ||
            ContinuityHistory.DeliveredOutcome(book.Book,save,step,save.Moments.Count-1) is not {Length:>=12 and <=1000} outcome ||
            step.After.Request is {Length:>0} request && outcome.Contains(request,StringComparison.Ordinal) ||
            !PassageSafety.Allows(book.Book,step.Destination,save.State,outcome)) return null;

        var recent=save.Moments.SkipLast(1).TakeLast(12).Select(m=>m.Reflection)
            .OfType<CharacterEntry>().FirstOrDefault(e=>e.Actor==step.Origin.ViewpointId);
        // Give a significant decision space. Do not commission a diary for
        // every navigation link, or repeatedly describe the same encounter.
        if (recent!=null && recent.Chapter==step.Origin.Chapter && step.Number-recent.Revision<4) return null;
        return (name,outcome);
    }

    // History retrieval and cue selection belong to the background job.
    // Only the two witnessed excerpts of a freshly accepted connection can
    // cross the handoff. The relation, scores and private analysis stay here.
    internal static async ValueTask<JournalMaterial?> MaterialAsync(AgentContext journal,PublishedBook book,SavedRun save,RecordedTurn step,
        PassageConnection? approved=null)
    {
        if (Subject(book,save,step) is not { } subject) return null;
        bool Allowed(string text) => text is { Length: >=6 and <=320 } && !text.Any(char.IsControl) &&
            PassageSafety.Allows(book.Book,step.Destination,save.State,text);
        var link = save.Generation?.ReviewMemories==true && approved!=null &&
            approved.EarlierChapter<=step.Destination.Chapter && Allowed(approved.Earlier) &&
            Allowed(approved.Current) && step.After.Text.Contains(approved.Current,StringComparison.Ordinal)
            ? new JournalMemory(approved.Earlier,approved.Current) : null;
        var earlier=(await journal.AskAsync(new StoryWriter.EarlierDecisions()))
            .Where(item=>item.Revision<step.Number && item.Outcome.Length<=400 && item.Outcome!=link?.Earlier)
            .TakeLast(link==null ? 2 : 1)
            .Select(item=>item.Outcome).ToArray();
        return new(subject.Name,subject.Outcome,earlier,await journal.AskAsync(new StoryWriter.VisibleThreads()))
            { Memory=link };
    }

    internal static bool Allowed(PublishedBook book,SavedRun save,RecordedTurn step,string outcome,string text) =>
        ReadingIntelligence.Plain(text) && !save.Moments.TakeLast(24).Any(m=>m.Reflection?.Text==text) &&
        LiteraryReview.CopyReason(text,outcome)==null && CharacterConsistency.Prose(text,outcome)==null &&
        PassageSafety.AllowsSupplement(book.Book,step.Destination,save.State,text);

    internal static IReadOnlyList<CharacterEntry> Entries(ReadingView view)
    {
        if (view.Snapshot is not { } row || view.ReadingEdition is not { } book ||
            row.Save.State.SceneId is not { } id || book.Book.FindScene(id) is not { } here ||
            row.Save.EditionDigest!=book.Digest || here.ViewpointId=="source-narrator") return [];
        var save=row.Save;
        var owner=book.Book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter);
        var entries=new List<CharacterEntry>();
        for (int i=save.Moments.Count-1; i>0 && entries.Count<100; i--)
        {
            if (save.Moments[i].Reflection is not {Version:1,Text.Length:>=12 and <=480} note ||
                note.Actor!=here.ViewpointId || RecordedTurn.At(book.Book,save,i) is not { SameViewpoint:true } step ||
                note.Revision!=step.Number || note.Minute!=step.Turn.Minute || note.Chapter!=step.Origin.Chapter ||
                step.Origin.ViewpointId!=note.Actor || step.Origin.HistoryScope!=here.HistoryScope ||
                note.Name!=step.Origin.ViewpointName ||
                book.Book.ProfileIdentities.At(note.Actor,null,note.Chapter)!=owner) continue;
            entries.Add(note);
        }
        return entries;
    }
}

public sealed partial class ReaderLibrary
{
    public static IReadOnlyList<CharacterEntry> Reflections(ReadingView view) => CharacterJournal.Entries(view);
}

public sealed partial class StoryWriter
{
    internal async Task<CharacterEntry?> ReflectAsync(PublishedBook book,SavedRun save,PassageConnection? approved=null)
    {
        if (!Enabled || Preparation!=null || AgentBus.Current is not {Role:AgentRole.Journal} journal ||
            ReadingIntelligence.Delivered(book,save) is not { } step ||
            await CharacterJournal.MaterialAsync(journal,book,save,step,approved) is not { } material) return null;
        var state=save.State;
        bool Allowed(string text) => CharacterJournal.Allowed(book,save,step,material.Outcome,text);
        var entry=await JournalWriter.WriteAsync(AgentAsync,material,await journal.AskAsync(new CharacterVoice()),Allowed);
        return entry==null ? null : new(1,step.Number,step.Origin.Chapter,state.Minute,step.Origin.ViewpointId,
            material.Viewpoint,entry);
    }
}
