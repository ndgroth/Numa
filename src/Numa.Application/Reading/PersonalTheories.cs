using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;

namespace Numa.Web.Services;

public sealed record TheoryLink(Guid Id,int Turn,int Start,int End,string Fingerprint,bool Supports);
public sealed record TheoryState(string Fingerprint,IReadOnlyList<TheoryLink> Links,IReadOnlyList<string> Earlier,bool Remind);
public sealed record StoredTheory(PersonalMark Note,Guid Version,TheoryState? State);
public sealed record TheoryEvidence(Guid Id,ReadingExcerpt Excerpt,bool Supports);
public sealed record TheoryReview(Guid Id,Guid Version,string Idea,IReadOnlyList<TheoryEvidence> Evidence,
    IReadOnlyList<string> Earlier,bool Remind);
public enum TheoryChange { Supports,Challenges,Reverse,Unlink,Restore,Reminders }
public sealed record TheoryEdit(TheoryChange Change,Guid Evidence=default,int Index=-1);

public interface IPersonalTheoryStore
{
    Task<IReadOnlyList<StoredTheory>> RemindersAsync(string owner,Guid reading,CancellationToken token);
    Task<StoredTheory?> GetTheoryAsync(string owner,Guid reading,Guid id,CancellationToken token);
    Task SaveTheoryAsync(string owner,Guid reading,int revision,StoredTheory next,StoredTheory? expected,CancellationToken token);
}

// The note store is private to the reader. A passage selection stores only
// coordinates and a fingerprint. The quotation is rechecked on every display.
internal static class ReaderAnchor
{
    internal static string Hash(object value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    internal static string? Scope(ReadingView view,int turn)
    {
        if (view.Snapshot is not {} row || view.ReadingEdition is not {} edition || row.Revision!=view.Revision ||
            row.Save.EditionDigest!=edition.Digest || row.Save.State is not {} state || state.Id!=view.Id ||
            state.BookId!=edition.Book.Id || state.Edition!=edition.Book.Edition || state.Branch!=null ||
            row.Save.Moments.Count!=state.Revision+1 || view.History.Count!=row.Save.Moments.Count ||
            (uint)turn>=view.History.Count || view.Personas.Count!=0 ||
            row.Save.Moments[^1] is not {Detour:null} last || last.SceneId!=state.SceneId ||
            row.Save.Moments[turn] is not {Detour:null} target ||
            edition.Book.FindScene(state.SceneId) is not {} here || edition.Book.FindScene(target.SceneId) is not {} site ||
            site.ViewpointId!=here.ViewpointId || target.ViewpointId!=here.ViewpointId ||
            here.ViewpointId!=view.ViewpointId || here.HistoryScope!=site.HistoryScope ||
            edition.Book.ProfileIdentities.At(site.ViewpointId,null,site.Chapter)!=
                edition.Book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter)) return null;
        return Hash(new {view.Id,edition.Digest,turn,target.SceneId,site.ViewpointId,site.HistoryScope,
            profile=edition.Book.ProfileIdentities.At(site.ViewpointId,null,site.Chapter)});
    }

    internal static (ReadingExcerpt Excerpt,string Fingerprint)? Read(ReadingView view,int turn,int segment,int seen,
        int start,int end)
    {
        if (Scope(view,turn) is not {} scope || start<0 || end<=start || end-start>1200) return null;
        var parts=AnnotationText.Read(view,turn,segment,seen,start,end).ToArray();
        if (parts.Length==0 || parts[0].Start!=start || parts[^1].End!=end) return null;
        string text=string.Join("\n\n",parts.Select(p=>p.Text));
        return new(new(turn,start,end,text),Hash(new {scope,start,end,text}));
    }
}

public sealed partial class ReaderLibrary
{
    public bool CanReviewTheories=>store is IPersonalTheoryStore;
    public const int MaximumTheoryLinks=24;
    private const int TheoryVersions=8;

    public static bool VisibleTheory(ReadingView view,PersonalMark note,int segment,int seen)=>
        note.Kind==PersonalMarkKind.Theory && ReaderAnchor.Read(view,note.Turn,segment,seen,note.Start,note.End)!=null;

    private static TheoryState Details(ReadingView view,PersonalMark note,TheoryState? details,int segment,int seen)
    {
        if (note.Kind!=PersonalMarkKind.Theory || ReaderAnchor.Read(view,note.Turn,segment,seen,note.Start,note.End)
            is not {} selected || details!=null && (details.Fingerprint!=selected.Fingerprint ||
                details.Links.Count>MaximumTheoryLinks || details.Earlier.Count>TheoryVersions))
            throw new InvalidOperationException("Reopen the original passage to review this theory.");
        return details ?? new(selected.Fingerprint,[],[],false);
    }

    private static TheoryState Revised(TheoryState state,string before,string after)
    {
        if (before==after) return state;
        var drafts=state.Earlier.Append(before).ToArray();
        return state with {Earlier=drafts.Length<=TheoryVersions ? drafts :
            [drafts[0],..drafts.TakeLast(TheoryVersions-1)]};
    }

    private static TheoryReview Project(ReadingView view,StoredTheory theory,int segment,int seen)
    {
        var details=Details(view,theory.Note,theory.State,segment,seen);
        var evidence=new List<TheoryEvidence>();
        foreach (var link in details.Links)
            if (ReaderAnchor.Read(view,link.Turn,segment,seen,link.Start,link.End) is {} selected &&
                selected.Fingerprint==link.Fingerprint)
                evidence.Add(new(link.Id,selected.Excerpt,link.Supports));
        return new(theory.Note.Id,theory.Version,theory.Note.Body,evidence,details.Earlier,details.Remind);
    }

    private async Task SaveTheoryNoteAsync(IPersonalTheoryStore theories,ReadingView view,PersonalMark note,
        int segment,int seen,CancellationToken token)
    {
        var owner=await OwnerAsync();
        var current=await theories.GetTheoryAsync(owner,view.Id,note.Id,token);
        var state=Details(view,note,current?.State,segment,seen);
        if (current!=null)
        {
            if ((current.Note with {Body=note.Body})!=note)
                throw new InvalidOperationException("The original quotation changed.");
            state=Revised(state,current.Note.Body,note.Body);
        }
        await theories.SaveTheoryAsync(owner,view.Id,view.Revision,new(note,Guid.NewGuid(),state),current,token);
    }

    public async Task<TheoryReview> ReviewTheoryAsync(ReadingView view,Guid theory,int segment,int seen,
        CancellationToken token=default)
    {
        if (store is not IPersonalTheoryStore theories ||
            await theories.GetTheoryAsync(await OwnerAsync(),view.Id,theory,token) is not {} current)
            throw new InvalidOperationException("This theory is unavailable.");
        return Project(view,current,segment,seen);
    }

    public async Task<TheoryReview> EditTheoryAsync(ReadingView view,Guid id,Guid version,int segment,int seen,
        TheoryEdit edit,ReadingExcerpt? anchor,CancellationToken token=default)
    {
        var owner=await OwnerAsync();
        if (store is not IPersonalTheoryStore theories ||
            await theories.GetTheoryAsync(owner,view.Id,id,token) is not {} current || current.Version!=version)
            throw new InvalidOperationException("The theory changed elsewhere. Reopen it before editing.");
        var note=current.Note;
        var state=Details(view,note,current.State,segment,seen);
        switch (edit.Change)
        {
            case TheoryChange.Supports or TheoryChange.Challenges:
                if (anchor==null || ReaderAnchor.Read(view,anchor.Turn,segment,seen,anchor.Start,anchor.End)
                    is not {} selected || anchor.Text!=selected.Excerpt.Text || state.Fingerprint==selected.Fingerprint ||
                    state.Links.Any(l=>l.Fingerprint==selected.Fingerprint) || state.Links.Count>=MaximumTheoryLinks)
                    throw new ArgumentException("Choose another visible passage. Each theory can hold 24 different links.");
                state=state with {Links=[..state.Links,new(Guid.NewGuid(),anchor.Turn,anchor.Start,anchor.End,
                    selected.Fingerprint,edit.Change==TheoryChange.Supports)]};
                break;
            case TheoryChange.Reverse or TheoryChange.Unlink:
                if (!Project(view,current,segment,seen).Evidence.Any(e=>e.Id==edit.Evidence))
                    throw new ArgumentException("Choose a visible link.");
                state=state with {Links=state.Links.Where(l=>l.Id!=edit.Evidence || edit.Change!=TheoryChange.Unlink)
                    .Select(l=>l.Id==edit.Evidence ? l with {Supports=!l.Supports} : l).ToArray()};
                break;
            case TheoryChange.Restore when (uint)edit.Index<state.Earlier.Count:
                var restored=state.Earlier[edit.Index];
                state=Revised(state,note.Body,restored);
                note=note with {Body=restored};
                break;
            case TheoryChange.Reminders:
                state=state with {Remind=!state.Remind};
                break;
            default: throw new ArgumentException("Choose an existing theory entry.");
        }
        var next=new StoredTheory(note,Guid.NewGuid(),state);
        await theories.SaveTheoryAsync(owner,view.Id,view.Revision,next,current,token);
        return Project(view,next,segment,seen);
    }

    private sealed record ConsiderReminder(int TurnsLater,int CommonTerms) : IAgentQuestion<bool>;

    private static int MatchingTerms(ReadingView view,ReadingExcerpt source,int seen,IReadOnlyList<ReadingExcerpt> visible)
    {
        var words=ContinuityHistory.Words(source.Text).Take(64).ToHashSet(StringComparer.Ordinal);
        return visible.Where(e=>e.Turn==view.History.Count-1 && e.End<=seen)
            .Select(e=>ContinuityHistory.Words(e.Text).Distinct().Count(words.Contains)).DefaultIfEmpty().Max();
    }

    public async Task<PersonalMark?> TheoryReminderAsync(ReadingView view,int segment,int seen,
        IReadOnlyList<ReadingExcerpt> visible,CancellationToken token)
    {
        if (store is not IPersonalTheoryStore theories || view.History.Count<2 || visible.Count==0) return null;
        var owner=await OwnerAsync();
        var candidates=await theories.RemindersAsync(owner,view.Id,token);
        if (candidates.Count==0 || view.ReadingEdition is not {} book) return null;
        using var bus=new AgentBus(new(owner,view.Id,view.Revision,book.Digest,Guid.NewGuid()),
            creditAccess?.Executor.Activity,token);
        // The reflection specialist sees two counts only. No private wording,
        // excerpt, note ID or prediction can enter a prompt or activity trace.
        bus.Handle<ConsiderReminder,bool>(AgentDirectory.ConsiderReminder,
            (_,question,_)=>ValueTask.FromResult(question.TurnsLater>0 && question.CommonTerms>=2));
        foreach (var candidate in candidates.Take(24))
        {
            token.ThrowIfCancellationRequested();
            if (candidate.State is not {Remind:true} details || candidate.Note.Turn>=view.History.Count-1 ||
                !VisibleTheory(view,candidate.Note,segment,seen)) continue;
            var source=ReaderAnchor.Read(view,candidate.Note.Turn,segment,seen,candidate.Note.Start,candidate.Note.End);
            if (source is not {} basis || basis.Fingerprint!=details.Fingerprint) continue;
            if (await bus.AskAsync(AgentRole.Orchestrator,new ConsiderReminder(view.History.Count-1-candidate.Note.Turn,
                MatchingTerms(view,basis.Excerpt,seen,visible)),token))
                return candidate.Note;
        }
        return null;
    }
}
