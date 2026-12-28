using System.Text.Json.Serialization;

namespace Numa.BookStudio;

// Private editorial projection. An unknown chapter never supplies a quotation or
// text to an adaptation writer. Causes identify prior evidence, not reader facts.
public sealed record ChapterPlan(int Chapter, string Treatment, string Reason, StudioEvidence? Evidence,
    int? Order, string? Title, string? Passage, IReadOnlyList<StudioEvidence> Causes)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ChapterJourney? Travel { get; init; }
}

public sealed record ChapterJourney(int FromOrder, int Minutes, StudioEvidence Evidence);

internal static partial class AlternativeHistories
{
    // One definition of a verifiable dependency for the published timer rules and
    // the whole-route planner. Older plans additionally restrict it to their
    // original (bounded) dependency set in CausalDescendants.
    private static DevelopmentReview[] UniqueCauses(DevelopmentReview[] developments,
        ILookup<StudioEvidence,LiteraryObservation> source, AlternativeHistory path)
    {
        var causes = developments.Where(r => r.Relation == "consequence" &&
                source[r.Earlier].First().Chapter < source[r.Later].First().Chapter)
            .GroupBy(r => r.Later)
            .Where(g => g.Select(r => r.Earlier).Distinct().Take(2).Count() == 1)
            .SelectMany(g => g).ToArray();
        return causes.Any(r => r.ThreadId == path.ThreadId && r.Earlier == path.Earlier && r.Later == path.Later)
            ? causes : [];
    }

    internal static IReadOnlyList<ChapterPlan> PlanChapters(StudioDraft draft, ImportedBook source,
        AlternativeHistory path, CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if (!draft.IncludesCompleteSource || draft.Literary is not { } reading ||
            reading.SourceHash != source.Sha256 || path.Viewpoint == FullBookCompiler.BaselineId ||
            path.LaterChapter <= path.Chapter) return [];
        var route = draft.Scenes.Where(s=>s.Viewpoint==path.Viewpoint).OrderBy(s=>s.Order).ToArray();
        var origin = route.FirstOrDefault(s=>s.Order==path.OriginOrder && s.Chapter==path.Chapter);
        if (origin == null || route.DistinctBy(s=>s.Order).Count()!=route.Length) return [];
        var index = new SceneEvidenceIndex(source);
        var roles = ManuscriptCast.UniqueNames(draft.Cast.Where(c=>c.Id!=FullBookCompiler.BaselineId));
        bool AtFocus(LiteraryObservation item) => TryActor(item,path.Viewpoint,roles,out _);
        var observed = new List<LiteraryObservation>();
        foreach (var item in CausalReading.Observations(draft))
        {
            token.ThrowIfCancellationRequested();
            if (item.Basis=="source" && item.Kind!="belief" && Exact(index,item.Evidence,item.Chapter))
                observed.Add(item);
        }
        var citations = observed.ToLookup(o=>o.Evidence);
        var verified = VerifiedDevelopments(draft,citations);
        if (!verified.Any(r=>r.ThreadId==path.ThreadId && r.Earlier==path.Earlier && r.Later==path.Later) ||
            !citations[path.Earlier].Any(o=>o.Chapter==path.Chapter && AtFocus(o)) ||
            !citations[path.Later].Any(o=>o.Chapter==path.LaterChapter && AtFocus(o)) ||
            !origin.Evidence.Any(e=>Encloses(e,path.Earlier) && Exact(index,e,origin.Chapter))) return [];

        var affected = DescendantCauses(path.Later,UniqueCauses(verified,citations,path));
        // A disclosure, change or ambiguous link can make preservation unsafe
        // without establishing enough causality to replace the encounter.
        var reviews=CausalReading.Reviews(draft).ToArray();
        var questions=CausalReading.Uncertain(draft,path).ToArray();
        var uncertain = DescendantCauses(path.Later,reviews,draft.Causality is { Version:>=2 } ? questions : []).Keys
            .Concat(path.Dependencies).Concat(questions)
            .Select(e=>e.ParagraphId).ToHashSet(StringComparer.Ordinal);
        var local = observed.Where(AtFocus).ToLookup(o=>o.Evidence.ParagraphId,StringComparer.Ordinal);
        var byChapter = route.Index().Where(s=>s.Item.Order>path.OriginOrder).ToLookup(s=>s.Item.Chapter);
        var result = new List<ChapterPlan>();
        var site = origin;
        AdaptedScene? departure = null;
        foreach (var chapter in source.Chapters)
        {
            token.ThrowIfCancellationRequested();
            if (chapter.Number<=path.Chapter) continue;
            if (chapter.Number==path.LaterChapter)
            {
                site=origin;
                departure=null;
                continue;
            }
            var next = Decide(chapter.Number);
            result.Add(next);
            if (next.Order is int order) site=byChapter[chapter.Number].First(s=>s.Item.Order==order).Item;
            departure=next.Treatment=="preserve" && chapter.Number>path.LaterChapter ? site : null;
        }
        return result;

        ChapterPlan Decide(int chapter)
        {
            var reason="No local viewpoint";
            var score=-1;
            ChapterPlan? best=null;
            foreach (var (position,scene) in byChapter[chapter])
            {
                token.ThrowIfCancellationRequested();
                var moment = scene.Evidence.Where(e=>Exact(index,e,chapter)).SelectMany(e=>local[e.ParagraphId]
                        .Where(o=>o.Chapter==chapter && Encloses(e,o.Evidence)))
                    .OrderByDescending(o=>affected.ContainsKey(o.Evidence)).ThenByDescending(o=>o.Importance)
                    .FirstOrDefault();
                if (moment==null) { reason="No direct evidence for this observer"; continue; }
                var replacement=affected.TryGetValue(moment.Evidence,out var cause);
                if (!replacement && scene.Evidence.Any(e=>uncertain.Contains(e.ParagraphId)))
                { reason="Uncertain dependency"; continue; }
                if (!Standalone(scene, replacement, moment.Evidence))
                { reason="Encounter needs additional context"; continue; }
                ChapterJourney? journey=null;
                if (!SameSite(site,scene))
                {
                    if (departure==null || position==0 || route[position-1]!=departure ||
                        (journey=Journey(departure,scene,index))==null)
                    { reason="Travel not established"; continue; }
                }
                var weight=moment.Importance+(replacement ? 4 : 0);
                if (weight<=score) continue;
                score=weight;
                best=new(chapter,replacement ? "replace" : "preserve",
                    replacement ? "Verified downstream consequence" : "Independent source encounter",
                    moment.Evidence,scene.Order,scene.Title,scene.Passage,replacement ? [cause!] : [])
                    { Travel=journey };
            }
            return best ?? new(chapter,"unknown",reason,null,null,null,null,[]);
        }
    }

    private static bool Exact(SceneEvidenceIndex source,StudioEvidence evidence,int chapter) =>
        source.Locate(evidence,chapter,out var p,out int end) &&
        p.Text.LastIndexOf(evidence.Quote,StringComparison.Ordinal)==end-evidence.Quote.Length;

    private static bool Encloses(StudioEvidence scene,StudioEvidence observation) =>
        scene.ParagraphId==observation.ParagraphId && scene.Quote.Contains(observation.Quote,StringComparison.Ordinal);

    // Every reachable citation has one predecessor in the strict graph. A
    // predecessor pointer is sufficient even for long chains. Visiting each
    // node once also bounds the conservative search over disputed links.
    private static Dictionary<StudioEvidence,StudioEvidence> DescendantCauses(StudioEvidence root,
        IEnumerable<DevelopmentReview> edges,IEnumerable<StudioEvidence>? otherRoots=null)
    {
        var lookup=edges.ToLookup(r=>r.Earlier);
        var result=new Dictionary<StudioEvidence,StudioEvidence>();
        var queue=new Queue<StudioEvidence>(otherRoots ?? []);
        queue.Enqueue(root);
        while (queue.TryDequeue(out var current))
            foreach (var edge in lookup[current])
                if (edge.Later!=root && result.TryAdd(edge.Later,current)) queue.Enqueue(edge.Later);
        return result;
    }
}
