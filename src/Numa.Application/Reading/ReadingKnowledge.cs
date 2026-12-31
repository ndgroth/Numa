using System.Runtime.CompilerServices;
using Numa.Core;

namespace Numa.Web.Services;

// A projection of the saved reading, never an additional copy of its journal.
// Replacing a head on a turn, fork, correction or replay creates a new key.
internal static class ReadingKnowledge
{
    private static readonly ConditionalWeakTable<SavedRun,ConditionalWeakTable<BookEdition,Lazy<CausalMemory>>> graphs=new();

    internal static CausalMemory Causes(PublishedBook book,SavedRun save)
    {
        var state=save.State;
        if (state.Id==Guid.Empty || save.EditionDigest!=book.Digest || state.BookId!=book.Book.Id ||
            state.Edition!=book.Book.Edition || state.Revision<2 || state.Turns.Count!=state.Revision ||
            save.Moments.Count!=state.Revision+1 || save.Moments[^1].SceneId!=state.SceneId ||
            state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            book.Book.FindScene(state.SceneId) is not { } here || here.ViewpointId=="source-narrator")
            return CausalMemory.Empty;
        return graphs.GetOrCreateValue(save).GetValue(book.Book,_=>new(()=>DecisionJournal.Memory(book,save,here))).Value;
    }
}

public sealed partial class DecisionJournal
{
    // Use the journal's validated eligibility, visibility, interruption and
    // event-chain rules. A shared noun or a later date is not a causal link.
    internal static CausalMemory Memory(PublishedBook published,SavedRun save,Scene here)
    {
        var journal=new DecisionJournal(published,save);
        var book=published.Book;
        var last=save.State.Revision;
        var window=journal.BuildWindow(Math.Max(1,last-Horizon+1),last);
        var identity=book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter);
        bool Visible(int n) => journal.Recorded(n,out var step) &&
            step.Origin.ViewpointId==here.ViewpointId && step.Origin.HistoryScope==here.HistoryScope &&
            step.Destination.HistoryScope==here.HistoryScope && step.Origin.Chapter<=here.Chapter &&
            book.ProfileIdentities.At(here.ViewpointId,null,step.Origin.Chapter)==identity &&
            book.ProfileIdentities.At(here.ViewpointId,null,step.Destination.Chapter)==identity;
        return new(window.Parents.Values.SelectMany(items=>items)
            .Where(link=>Visible(link.From) && Visible(link.To))
            .Select(link=>new CausalLink(link.From,link.To,window.Points[link.From].Chapter,
                window.Points[link.To].Chapter,Explain(link.Basis)) { OpeningOnly=link.Basis==Basis.Arrival }));
    }
}
