using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Caching.Memory;

namespace Numa.BookStudio.Pages;

[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class HistoriesModel(StudioWorkspace workspace, IMemoryCache editions) : PageModel
{
    internal sealed record Window(string Key,string Anchor,int Number,int Pages)
    {
        internal const int Size=10;
        internal int Offset => (Number-1)*Size;
        internal static Window For(string key,string anchor,int count,int? number,int focus=0)
        {
            var pages=Math.Max(1,(count+Size-1)/Size);
            return new(key,anchor,Math.Clamp(number ?? focus/Size+1,1,pages),pages);
        }
    }

    internal Window OriginalWindow { get; private set; } = null!;
    internal Window MovesWindow { get; private set; } = null!;
    internal Window OutlineWindow { get; private set; } = null!;
    internal IReadOnlyList<HistoryChapter> Rows { get; private set; } = [];
    internal IReadOnlyDictionary<int,AdaptedScene> FutureScenes { get; private set; } = null!;
    internal string? ReactionActor { get; private set; }
    internal HistoryFutureCoverage? Coverage { get; private set; }
    internal string? Filter { get; private set; }
    internal int? Section { get; private set; }
    internal int Unresolved { get; private set; }
    internal int Omitted { get; private set; }
    internal Dictionary<string,string> Link => new()
    {
        ["id"]=Project.Id.ToString(),["revision"]=Project.Draft!,["thread"]=Selected.ThreadId,["steps"]=Steps
    };

    internal Dictionary<string,string> Navigate(Window window,int number)
    {
        var link = Link;
        link[window.Key]=number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (window==OutlineWindow && Filter!=null) link["filter"]=Filter;
        return link;
    }

    private void PrepareOutline(HistoryContinuation trail,ReconstructionPlan plan,int? page)
    {
        var included=trail.Encounters.ToDictionary(e=>e.Chapter);
        var triggers=trail.Encounters.Where(e=>e.Choice!=null).ToLookup(e=>e.Choice!.ConsequenceChapter);
        Unresolved=plan.Chapters.Count(c=>c.Treatment=="unknown");
        Omitted=plan.Chapters.Count(c=>c.Treatment!="unknown" && !included.ContainsKey(c.Chapter));
        var result=plan.Chapters.Select(c=>new HistoryChapter(c,included.GetValueOrDefault(c.Chapter),triggers[c.Chapter].FirstOrDefault()))
            .Where(row=>(Section==null || row.Plan.Chapter==Section) && (Filter switch
            {
                "preserve" or "replace" => row.Encounter?.Treatment==Filter,
                "unknown" => row.Plan.Treatment=="unknown",
                "omitted" => row.Encounter==null && row.Plan.Treatment!="unknown",
                "linked" => row.Encounter?.Choice!=null || row.Trigger!=null,
                _ => true
            })).ToArray();
        OutlineWindow=Window.For("outlinePage","outline",result.Length,page);
        Rows=result.Skip(OutlineWindow.Offset).Take(Window.Size).ToArray();
    }

    internal StudioProject Project { get; private set; } = null!;
    internal AlternativeHistory Selected { get; private set; } = null!;
    internal IReadOnlyList<AlternativeHistory> Paths { get; private set; } = [];
    internal string Viewpoint { get; private set; } = "";
    internal DevelopmentReview? Decision { get; private set; }
    internal IReadOnlySet<StudioEvidence> Causal { get; private set; } = new HashSet<StudioEvidence>();
    internal HistoryComparison? Comparison { get; private set; }
    internal string Steps { get; private set; } = "";
    internal IReadOnlyDictionary<string,int> Chapters { get; private set; } = null!;
    internal string? Notice { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid id,string? revision,string? thread,string? steps,
        CancellationToken token,bool advance=false, int? originalPage=null, int? movesPage=null,
        int? outlinePage=null, int? section=null, string? filter=null)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(revision) || revision.Length>80 ||
            string.IsNullOrWhiteSpace(thread) || thread.Length>80 || steps?.Length>HistoryComparison.MaximumSteps ||
            originalPage<=0 || movesPage<=0 || outlinePage<=0 || section<=0 ||
            filter is not (null or "preserve" or "replace" or "unknown" or "omitted" or "linked") ||
            steps?.Any(c=>c<'1' || c-'0'>HistoryComparison.MaximumChoices)==true) return BadRequest();
        var snapshot = await workspace.ReadReviewAsync(id,token);
        if (snapshot == null) return NotFound();
        var (project,source,draft) = snapshot.Value;
        if (revision!=project.Draft) return StatusCode(409,"The draft changed. Reopen the history from the manuscript.");
        if (draft?.Histories is not { Paths.Count: >0 } plan) return NotFound();
        if (draft.Literary==null || draft.Literary.SourceHash!=source.Sha256 ||
            LiteraryAnalysis.Problems(draft.Literary,source).Count>0 ||
            draft.Causality!=null && !CausalReading.Valid(draft,source) ||
            StudioStoryThreads.Problems(draft.Threads,source).Count>0 || AlternativeHistories.Problems(draft,source).Count>0)
            return StatusCode(409,"The history no longer matches the manuscript. Review the current draft.");
        if (plan.Paths.SingleOrDefault(p=>p.ThreadId==thread) is not {} selected) return NotFound();
        Project=project;
        Selected=selected;
        Steps=steps ?? "";
        Paths=plan.Paths;
        if (Steps.Any(c=>c-'0'>HistoryComparison.ChoiceLimit(selected)) ||
            !HistoryComparison.Extended(selected) && (advance || Steps.Length>HistoryComparison.LegacyLimit)) return BadRequest();
        if (selected.Future is {} future)
        {
            // Validation above binds each reviewed order and citation to this
            // exact source and viewpoint. Retain only the passages on this path.
            var orders=future.Encounters.Select(e=>e.Order).ToHashSet();
            if (future.Return is {} destination) orders.Add(destination.Order);
            FutureScenes=draft.Scenes.Where(s=>s.Viewpoint==selected.Viewpoint && orders.Contains(s.Order))
                .ToDictionary(s=>s.Order);
            if (future.Reaction is {} reaction)
                ReactionActor=draft.Cast.Single(p=>p.Id==reaction.ActorId).Name;
        }
        if (selected.Continuation is { Reconstruction:{} reconstruction } trail)
        {
            Section=section;
            Filter=filter;
            PrepareOutline(trail,reconstruction,outlinePage);
        }
        Viewpoint=draft.Cast.Single(p=>p.Id==selected.Viewpoint).Name;
        Decision=CausalReading.Reviews(draft).FirstOrDefault(r=>r.ThreadId==selected.ThreadId &&
            r.Earlier==selected.Earlier && r.Later==selected.Later);
        Causal=AlternativeHistories.CausalDescendants(draft,selected).ToHashSet();
        var downstream=selected.Dependencies.Select(e=>e.ParagraphId).ToHashSet(StringComparer.Ordinal);
        Chapters=draft.Literary.Observations.Where(o=>downstream.Contains(o.Evidence.ParagraphId))
            .DistinctBy(o=>o.Evidence.ParagraphId).ToDictionary(o=>o.Evidence.ParagraphId,o=>o.Chapter,StringComparer.Ordinal);

        if (project.Build!=revision || project.Review?.Build!=revision)
        {
            if (Steps.Length>0) return StatusCode(409,"Rebuild the current draft before comparing moves.");
            Notice="Prepare the saved draft to try its choices. The source evidence is available below.";
            return Page();
        }
        try
        {
            var (edition,package)=StudioEditionCache.GetBuild(editions,workspace.BuildPath(project));
            var report=workspace.PlaytestReport(project);
            if (report==null || edition.Book.Id!=project.BookId || edition.Book.Edition!=project.Edition ||
                report.CheckedBookDigest!=Convert.ToHexString(package.BookDigest.Span) ||
                report.CheckedWorldDigest!=Convert.ToHexString(package.WorldDigest.Span))
                return StatusCode(409,"This build changed after review. Rebuild before comparing paths.");
            if (selected.Future!=null)
            {
                if (report.Histories?.Futures is not { Version:1 } coverage ||
                    coverage.Proposed!=plan.Paths.Count(p=>p.Future!=null))
                    return StatusCode(409,"The reviewed futures changed. Rebuild before comparing paths.");
                Coverage=coverage;
            }
            string? editor=null;
            if (HistoryComparison.Extended(selected) &&
                HttpContext?.Features.Get<Microsoft.AspNetCore.Http.Features.ISessionFeature>()?.Session is {} session)
            {
                await session.LoadAsync(token);
                // Establish a fresh Studio session if necessary. Only its ID scopes
                // the comparison. Never replace or read the editor's Preview keys.
                if (!session.Keys.Any()) session.Set("history-comparison",[1]);
                editor=session.Id;
            }
            Comparison=await HistoryComparison.FollowAsync(edition,draft,project,selected,Steps,advance,editions,editor,token);
            if (Comparison==null)
            {
                if (Steps.Length>0) return StatusCode(409,"The original decision is no longer reachable on this route.");
                var limit=HistoryComparison.Extended(selected) ? HistoryComparison.MaximumSteps : MatchedHistory.ChapterApproachDepth;
                Notice=$"The decision was not available on the principal route within {limit} steps. Try a different approach in Play draft.";
            }
            else
            {
                Steps=Comparison.Steps;
                var focus=Comparison.Original.TakeWhile(t=>t.Section<Comparison.CurrentSection).Count();
                OriginalWindow=Window.For("originalPage","original",Comparison.Original.Count,originalPage,focus);
                MovesWindow=Window.For("movesPage","moves",Steps.Length,movesPage,Steps.Length-1);
            }
        }
        catch (Exception ex) when (StudioEditionCache.IsPackageError(ex))
        {
            return StatusCode(409,"Studio could not replay this path. Open the latest draft and select an available choice.");
        }
        return Page();
    }
}
