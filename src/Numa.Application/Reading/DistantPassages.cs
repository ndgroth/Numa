using Numa.Core;
using System.Runtime.CompilerServices;

namespace Numa.Web.Services;

// A rare pair of words is a reason to check a remote passage, never a
// statement about what happened. Only the normal arrival can authorize prose.
internal static class DistantPassages
{
    private static readonly ConditionalWeakTable<List<Scene>,Index> Indexes=new();
    private const int TermLimit=120_000, MatchesPerTerm=24;

    private sealed class Index
    {
        internal readonly Dictionary<string,List<Scene>> Terms=new(StringComparer.Ordinal);
        internal Index(List<Scene> scenes)
        {
            foreach (var scene in scenes)
            {
                if (scene.Passage.Length>128*1024 || scene.Interventions.Count!=0 || scene.ReplyReturn!=null) continue;
                foreach (var word in ContinuityHistory.Words(scene.Passage).Where(w=>w.Length is >=5 and <=40)
                    .Distinct(StringComparer.Ordinal).Take(256))
                {
                    if (!Terms.TryGetValue(word,out var sites))
                    {
                        if (Terms.Count==TermLimit) continue;
                        Terms.Add(word,sites=[]);
                    }
                    // One sentinel above the limit excludes commonplace terms.
                    if (sites.Count<=MatchesPerTerm) sites.Add(scene);
                }
            }
        }
    }

    internal static IReadOnlyList<ChapterDependency> Include(BookEdition book,SavedRun save,Scene origin,
        IReadOnlyList<ChapterDependency> explicitLinks,ChapterPlan? prior,CancellationToken token)
    {
        var state=save.State;
        if (book.AuthorPolicy?.PassageDependencies is {Count:>0} links)
            explicitLinks=Approved(book,save,origin,links,prior,token).Concat(explicitLinks).Take(512).ToArray();
        if (state.Revision<1 || save.Moments.Count<2 || explicitLinks.Count>=512 ||
            origin.ViewpointId=="source-narrator" || book.Scenes.Count<10) return explicitLinks;
        var owner=book.ProfileIdentities.At(origin.ViewpointId,null,origin.Chapter);
        bool Eligible(Scene s)=>s.Chapter>origin.Chapter+8 && s.HistoryScope==origin.HistoryScope &&
            s.ViewpointId==origin.ViewpointId && ChapterPlan.Supported(book,s) &&
            book.ProfileIdentities.At(s.ViewpointId,null,s.Chapter)==owner;
        var used=explicitLinks.Select(d=>d.SceneId).ToHashSet(StringComparer.Ordinal);
        var results=new List<ChapterDependency>(explicitLinks);
        foreach (var (step,_) in ContinuityHistory.Confirmed(book,save,origin,true,JournalWindow.Limit,token).Take(32))
        {
            var index=save.Moments.Count-1+step.Number-state.Revision;
            if (ContinuityHistory.DeliveredOutcome(book,save,step,index) is not { } words ||
                step.After.Request is {Length:>0} request && words.Contains(request,StringComparison.Ordinal)) continue;
            var terms=Indexes.GetValue(book.Scenes,static scenes=>new(scenes)).Terms;
            var matches=new Dictionary<Scene,int>();
            foreach (var word in ContinuityHistory.Words(words).Except(ContinuityHistory.Words(origin.ViewpointName ?? ""))
                .Distinct(StringComparer.Ordinal).Take(64))
            {
                if (!terms.TryGetValue(word,out var targets) || targets.Count>MatchesPerTerm) continue;
                foreach (var target in targets)
                    if (!used.Contains(target.Id) && Eligible(target))
                        matches[target]=matches.GetValueOrDefault(target)+1;
            }
            foreach (var target in matches.Where(m=>m.Value>=2).OrderByDescending(m=>m.Value)
                .ThenByDescending(m=>m.Key.Ending).Take(8))
            {
                if (used.Add(target.Key.Id))
                    results.Add(new(target.Key.Id,target.Key.Chapter,"recurrence",step.Number));
                if (results.Count==512) return results;
            }
            token.ThrowIfCancellationRequested();
        }
        foreach (var old in prior?.Dependencies ?? [])
        {
            if (results.Count>=512) break;
            if (old.Kind=="recurrence" && old.CauseRevision<=state.Revision && book.FindScene(old.SceneId) is {} target &&
                Eligible(target) && used.Add(target.Id)) results.Add(old);
        }
        return results;
    }

    // Author approval supplies the target, never a claim that the source
    // action happened. Resolve it only from a contiguous, delivered decision
    // or a previously certified marker older than the retained journal tail.
    private static IEnumerable<ChapterDependency> Approved(BookEdition book,SavedRun save,Scene origin,
        IReadOnlyList<PassageDependency> links,ChapterPlan? prior,CancellationToken token)
    {
        var state=save.State;
        if (state.Branch!=null || ReadingWorld.Position(state)>=0 || state.SceneId!=origin.Id ||
            state.BookId!=book.Id || state.Edition!=book.Edition || state.Revision<1 || save.Moments.Count<2 ||
            save.Moments[^1] is not {Detour:null,ReadThrough:null} head || head.SceneId!=origin.Id ||
            head.Minute!=state.Minute || !ChapterPlan.Supported(book,origin)) yield break;
        int first=state.Revision-Math.Min(4096,save.Moments.Count-1)+1;
        var identity=book.ProfileIdentities.At(origin.ViewpointId,null,origin.Chapter);
        bool Same(Scene scene)=>scene.HistoryScope==origin.HistoryScope && scene.ViewpointId==origin.ViewpointId &&
            book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter)==identity && ChapterPlan.Supported(book,scene);
        var approved=BookDependencies.PolicyIndex(book,token);
        var revisions=new Dictionary<int,int>();
        foreach (var (step,_) in ContinuityHistory.Confirmed(book,save,origin,true,4096,token))
        {
            var pair=(step.Origin.Id,step.Turn.ActionId);
            if (!approved.Contains(pair) || step.Typed ||
                step.After is not {ReadThrough:null,Expansion:null,Wording:null} ||
                ContinuityHistory.DeliveredOutcome(book,save,step,save.Moments.Count-1+step.Number-state.Revision)
                    is not {Length:>0}) continue;
            foreach (var slot in approved[pair]) revisions.TryAdd(slot,step.Number);
            if (revisions.Count==links.Count) break;
        }
        if (prior!=null && prior.ReadingId==state.Id && prior.EditionDigest==save.EditionDigest &&
            prior.StoryRevision>=first-1 && prior.StoryRevision<=state.Revision)
            foreach (var old in prior.Dependencies)
                if (old.LinkIndex is int slot && (uint)slot<links.Count && old.SceneId==links[slot].Destination &&
                    old.CauseRevision>0 && old.CauseRevision<first)
                    revisions.TryAdd(slot,old.CauseRevision);
        foreach (var (slot,turn) in revisions.OrderByDescending(p=>p.Value).ThenBy(p=>p.Key))
        {
            token.ThrowIfCancellationRequested();
            var link=links[slot];
            if (book.FindScene(link.Origin) is not {} from || !Same(from) ||
                book.FindScene(link.Destination) is not {} to || !Same(to) || to.Id==origin.Id ||
                to.Chapter<origin.Chapter) continue;
            yield return new(to.Id,to.Chapter,"passage",turn) {LinkIndex=slot};
        }
    }
}
