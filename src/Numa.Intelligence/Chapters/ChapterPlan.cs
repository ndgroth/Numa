using System.Runtime.CompilerServices;
using Numa.Core;

namespace Numa.Intelligence;

// One working edition per reading. Only the edition index is shared between
// readers. No worker advances a clock, walks an action graph or assumes that
// the reader will take a particular route.
internal sealed record ChapterPlan(int Format, Guid ReadingId, string EditionDigest, int Revision,
    int StoryRevision, string OriginId, IReadOnlyList<WovenScene> Scenes, IReadOnlyList<ChapterFocus> Focus)
{
    internal const int Version = 1;
    internal const int MaximumScenes = 48;
    internal const int MaximumHorizon = MaximumScenes * 4;
    private const int ExpandedVersion = 2;
    // Older plans have no horizon and remain usable as the first pass.
    public int Horizon { get; init; }
    // Persist the bounded continuation alongside the private recipe. It
    // confers no authority to read a later scene or execute an inference.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Expandable { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Capped { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HashSet<string>? Scanned { get; init; }
    public IReadOnlyList<ChapterDependency> Dependencies { get; init; }=[];
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ChapterCause>? CauseMap { get; init; }
    private const int ChapterCount = 8;
    private sealed class Index(BookEdition book)
    {
        internal readonly ILookup<(string,string?), Scene[]> ByRole =
            book.Scenes.Where(s => Supported(book,s))
                .GroupBy(s => (s.ViewpointId,s.HistoryScope,s.Chapter))
                .OrderBy(g => g.Key.Chapter)
                .ToLookup(g => (g.Key.ViewpointId,g.Key.HistoryScope), g => g.ToArray());
    }
    private static readonly ConditionalWeakTable<BookEdition,Index> Indexes = new();

    internal static bool Supported(BookEdition book, Scene scene) =>
        scene.Interventions.Count == 0 && scene.ReplyReturn == null &&
        AuthorialIntegrity.CanRewrite(book,scene) &&
        !PovChoices.IsPicker(book,scene);

    private static bool SameRole(BookEdition book, Scene origin, Scene target) =>
        origin.ViewpointId == target.ViewpointId && origin.HistoryScope == target.HistoryScope &&
        book.ProfileIdentities.At(origin.ViewpointId,null,origin.Chapter) ==
        book.ProfileIdentities.At(target.ViewpointId,null,target.Chapter);

    internal static Scene[] Targets(BookEdition book, Scene origin, ChapterPlan? previous,
        IReadOnlyList<ChapterDependency>? dependencies=null)
    {
        var index = Indexes.GetValue(book,static edition => new(edition));
        var chapters = index.ByRole[(origin.ViewpointId,origin.HistoryScope)]
            .Where(g => g[0].Chapter >= origin.Chapter && SameRole(book,origin,g[0]))
            .Take(ChapterCount+1).ToArray();
        // Resolve retained IDs before clipping a dense chapter. The current
        // scene may have moved, making yesterday's 48th option today's 49th.
        // Reserve one position per chapter before filling remaining slots.
        var retained = (previous?.Scenes.Select(s => s.SceneId)
                .Concat(previous.Focus.Select(f => f.SceneId)) ?? [])
            .Distinct(StringComparer.Ordinal).Where(id => id != origin.Id)
            .Select(book.FindScene).OfType<Scene>()
            .Where(s => Supported(book,s) && SameRole(book,origin,s)).ToLookup(s => s.Chapter);
        var near=chapters.SelectMany(g => retained[g[0].Chapter].Select(s => (scene:s, ongoing:true))
                .Concat(g.Where(s => s.Id != origin.Id).Select(s => (scene:s, ongoing:false)))
                .DistinctBy(p => p.scene.Id).Take(MaximumScenes).Select((p,i) => (p.scene,p.ongoing,i)))
            .OrderByDescending(p => p.i == 0).ThenByDescending(p => p.ongoing)
            .ThenBy(p => p.i).Take(MaximumScenes)
            .Select(p => book.FindScene(p.scene.Id) ?? p.scene).ToArray();
        if (dependencies is not {Count:>0} || chapters.Length==0) return near;
        // Keep three quarters of a full window for immediate reading. Spend
        // remaining slots on actual dependencies, including the ending.
        var edge=chapters[^1][0].Chapter;
        var priorIds=retained.SelectMany(g=>g).Select(s=>s.Id).ToHashSet(StringComparer.Ordinal);
        var distant=dependencies.Where(d=>d.Chapter>edge)
            .Select(d=>book.FindScene(d.SceneId)).OfType<Scene>()
            .Where(s=>s.Chapter>edge && Supported(book,s) && SameRole(book,origin,s))
            .DistinctBy(s=>s.Id).GroupBy(s=>s.Chapter)
            .SelectMany(g=>g.OrderByDescending(s=>s.Ending).ThenByDescending(s=>priorIds.Contains(s.Id))
                .Select((s,i)=>(s,i)))
            .OrderBy(x=>x.i).ThenByDescending(x=>x.s.Ending).ThenByDescending(x=>priorIds.Contains(x.s.Id))
            .Take(Math.Max(MaximumScenes/4,MaximumScenes-near.Length)).Select(x=>x.s).ToArray();
        return [.. near.Take(MaximumScenes-distant.Length),.. distant];
    }

    internal sealed record Range(Scene[] Scenes,bool More,bool Capped=false);

    // Retain already adapted material before adding new sites. A target
    // surviving a head change is revised from its prior anchored recipe.
    // Idle sweeps can visit the rest of the same role without selecting an
    // action, assuming an outcome, or making a claim about a future page.
    internal static Range Select(BookEdition book,Scene origin,ChapterPlan? previous,
        IReadOnlyList<ChapterDependency> dependencies,bool extend,CancellationToken token)
    {
        var near=Targets(book,origin,previous,dependencies);
        var priorLimit=Math.Max(MaximumScenes,previous?.Horizon ?? 0);
        int limit=Math.Min(MaximumHorizon,extend && previous!=null ? previous.Horizon+MaximumScenes : priorLimit);
        var selected=new List<Scene>(limit);
        var visited=new HashSet<string>(StringComparer.Ordinal);
        bool Add(Scene? scene)
        {
            token.ThrowIfCancellationRequested();
            if (scene==null || scene.Id==origin.Id || scene.Chapter<origin.Chapter ||
                !visited.Add(scene.Id) || !SameRole(book,origin,scene) || !Supported(book,scene)) return true;
            if (selected.Count==limit) return false;
            selected.Add(scene);
            return true;
        }

        // Keep verified world edits and the nearest reading window. Give new
        // explicit dependencies space ahead of incidental word matches even
        // when an older sweep has already reached its ceiling.
        if (!extend && dependencies.Any(d=>d.LinkIndex!=null))
        {
            foreach (var scene in near.Take(8)) Add(scene);
            foreach (var id in previous?.Scenes.Select(s=>s.SceneId) ?? [])
                if (!Add(book.FindScene(id))) return new([..selected],limit<MaximumHorizon,limit==MaximumHorizon);
            foreach (var link in dependencies.Where(d=>d.LinkIndex!=null))
                if (!Add(book.FindScene(link.SceneId))) return new([..selected],limit<MaximumHorizon,limit==MaximumHorizon);
        }
        if (previous!=null && (extend || previous.Format==ExpandedVersion))
        {
            foreach (var id in previous.Scenes.Select(s=>s.SceneId).Concat(previous.Focus.Select(f=>f.SceneId)))
                if (!Add(book.FindScene(id))) return new([..selected],limit<MaximumHorizon,limit==MaximumHorizon);
        }
        foreach (var scene in near)
            if (!Add(scene)) return new([..selected],limit<MaximumHorizon,limit==MaximumHorizon);
        if (!extend && priorLimit==MaximumScenes)
        {
            // The first pass stays within the normal chapter horizon.
            var groups=Indexes.GetValue(book,static edition=>new(edition)).ByRole[(origin.ViewpointId,origin.HistoryScope)];
            bool more=groups.Where(g=>g[0].Chapter>=origin.Chapter && SameRole(book,origin,g[0]))
                .Any(g=>g.Any(s=>s.Id!=origin.Id && !visited.Contains(s.Id)));
            return new([..selected],more);
        }
        foreach (var link in dependencies)
            if (!Add(book.FindScene(link.SceneId))) return new([..selected],limit<MaximumHorizon,limit==MaximumHorizon);
        var chapters=Indexes.GetValue(book,static edition=>new(edition)).ByRole[(origin.ViewpointId,origin.HistoryScope)];
        foreach (var chapter in chapters)
            if (chapter[0].Chapter>=origin.Chapter && SameRole(book,origin,chapter[0]))
                foreach (var scene in chapter)
                    if (!Add(scene)) return new([..selected],limit<MaximumHorizon,limit==MaximumHorizon);
        return new([..selected],false);
    }

    internal bool Compatible(BookEdition book, Reading state, ReadingJob job) =>
        (Format==Version && Horizon is >=0 and <=MaximumScenes ||
            Format==ExpandedVersion && Horizon is >0 and <=MaximumHorizon) &&
        ReadingId == job.ReadingId && ReadingId == state.Id &&
        EditionDigest == job.EditionDigest && Revision >= 0 && Revision <= job.Revision &&
        StoryRevision >= 0 && StoryRevision <= state.Revision &&
        book.Id == state.BookId && book.Edition == state.Edition &&
        !string.IsNullOrEmpty(OriginId) && book.FindScene(OriginId) is { } original &&
        book.FindScene(state.SceneId) is { } here && SameRole(book,original,here) &&
        (!Expandable || Scanned is { Count:>0 and <MaximumHorizon }) &&
        (Scanned==null || Scanned.Count==Horizon && Scanned.All(id=>!string.IsNullOrEmpty(id) && id!=OriginId &&
            book.FindScene(id) is {} site && SameRole(book,original,site) && Supported(book,site))) &&
        Scenes is {Count: <= MaximumHorizon} && Focus is {Count: <= MaximumHorizon} &&
        Scenes.Count<=Math.Max(MaximumScenes,Horizon) && Focus.Count<=Math.Max(MaximumScenes,Horizon) &&
        Dependencies is {Count: <=512} && Dependencies.All(d=>d!=null && !string.IsNullOrEmpty(d.SceneId) &&
            d.CauseRevision>=0 && d.CauseRevision<=StoryRevision &&
            (d.LinkIndex==null ? d.Kind!="passage" : d.Kind=="passage" && d.CauseRevision>0 &&
                book.AuthorPolicy?.PassageDependencies is {} links && (uint)d.LinkIndex.Value<links.Count &&
                links[d.LinkIndex.Value].Destination==d.SceneId) &&
            book.FindScene(d.SceneId) is { } site && site.Chapter==d.Chapter && SameRole(book,original,site)) &&
        (CauseMap==null || CauseMap.Count<=512 &&
            CauseMap.All(c=>c is {Slot:>=0,Revision:>0} && c.Revision<=StoryRevision) &&
            CauseMap.DistinctBy(c=>c.Slot).Count()==CauseMap.Count) &&
        Scenes.All(s => s != null && !string.IsNullOrEmpty(s.SceneId) && s.ReadingId == ReadingId &&
            s.Revision <= StoryRevision && s.BookId == state.BookId && s.Edition == state.Edition) &&
        Focus.All(f => f != null && !string.IsNullOrEmpty(f.SceneId));

    internal static ChapterPlan Revise(ReadingJob job, Reading state, Scene[] targets,
        ChapterPlan? previous, IReadOnlyList<ChapterFocus> focus, CancellationToken token) =>
        Compose(job,state,Openings(state,targets,previous,token),focus,targets.Length);

    internal static ChapterPlan Compose(ReadingJob job, Reading state, IReadOnlyList<WovenScene> drafts,
        IReadOnlyList<ChapterFocus> focus,int horizon,bool expanded=false) =>
        new(expanded || horizon>MaximumScenes ? ExpandedVersion : Version,state.Id,job.EditionDigest,job.Revision,
            state.Revision,state.SceneId,drafts,focus) {Horizon=horizon};

    internal static IReadOnlyList<WovenScene> Openings(Reading state, Scene[] targets,
        ChapterPlan? previous, CancellationToken token)
    {
        var drafts = new List<WovenScene>();
        foreach (var target in targets)
        {
            token.ThrowIfCancellationRequested();
            var prior = previous?.Scenes.FirstOrDefault(s => s.SceneId == target.Id);
            // A new decision may affect a different chapter or clause.
            // Validate the old recipe against the new live conditions before
            // reusing it. Unchanged edits keep their actual update revision.
            if (prior!=null && ChapterWeaving.Read(target,state,prior) is {} passage)
            {
                drafts.Add(prior.Passage==passage ? prior : prior with {Passage=passage});
                continue;
            }
            if (ChapterWeaving.Update(target,state,prior) is { } revised)
                drafts.Add(revised);
        }
        return drafts;
    }

    internal string? Open(BookEdition book, Scene destination, Reading next)
    {
        if (next.Id != ReadingId || next.SceneId != destination.Id || next.Revision < StoryRevision ||
            !Supported(book,destination) ||
            book.FindScene(OriginId) is not { } origin || !SameRole(book,origin,destination) ||
            Scenes.FirstOrDefault(s => s.SceneId == destination.Id) is not { } previous) return null;
        // A choice can change a dependency on the very turn we arrive, even
        // when an earlier pass finished just before the reader clicked.
        return ChapterWeaving.Update(destination,next,previous)?.Passage;
    }
}
