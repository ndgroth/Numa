using System.Runtime.CompilerServices;
using Numa.Core;
using Numa.Intelligence;

namespace Numa.BookStudio;

public sealed record EditorialConnection(string Category,string Origin,string Action,string Destination,
    string Quote,string Reason,int Confidence)
{
    public string Status { get; init; }="Untested";
    public string Basis { get; init; }="";
    public string Viewpoint { get; init; }="";
    public bool Approved { get; init; }
    public bool Anchored { get; init; }
    public bool CanPropose { get; init; }
    public int SourceChapter { get; init; }
    public int DestinationChapter { get; init; }
    public string SourceTitle { get; init; }="";
    public string DestinationTitle { get; init; }="";
    public string Decision { get; init; }="";
    public string Outcome { get; init; }="";
    internal string? RequiredAction { get; init; }
    internal string? Thread { get; init; }
    internal string? Resolution { get; init; }
}

public sealed record EditorialCoverage(string Category,int Covered,int Total,string Detail)
{
    public int Score=>Total==0 ? 0 : (int)Math.Round(100d*Covered/Total);
}

public sealed record NarrativeBreakdown(int ContinuingArcs,int Arcs,int LinkedSetups,int Setups);

public sealed record EditorialIssue(string Category,string Viewpoint,string Depth,int Chapter,
    string Scene,string Reason,int Score)
{
    public string Title { get; init; }="";
    public string? Evidence { get; init; }
}

// A transient index over a single validated edition. Only measure counts
// travel into the authoring report. A candidate cannot alter a reading or
// acquire approval merely by being included here.
public sealed partial class ManuscriptAtlas
{
    private sealed class Cache
    {
        internal readonly Lock Gate=new();
        internal ManuscriptAtlas? Current;
    }

    private static readonly ConditionalWeakTable<BookEdition,Cache> Editions=new();
    private const int ConnectionLimit=4096,IssueLimit=256;
    private readonly record struct Key(string Kind,string Id,string? Stage=null);
    private readonly record struct Origin(Scene Scene,StoryAction Action);
    private readonly record struct Site(Scene Scene,string Name,ViewpointDepth Depth,StoryAction[] Decisions);
    private readonly record struct Measure(string Category,string Detail);
    private static readonly Measure[] Measures=
    [
        new("Story","Playable scenes with at least two authored decisions."),
        new("Character","Scenes grounded in a named encounter, an interior moment or a viewpoint trait."),
        new("Relationship","Encounter scenes with an authored relationship change or response."),
        new("Knowledge","Encounters and information gates with a witnessed account, a known fact or a knowledge requirement."),
        new("Physical","Scenes involving objects or conditions with a custody check, a state claim or a transfer."),
        new("Chronological","Playable scenes with timed decisions or triggered events."),
        new("Emotional","Encounters or interior scenes with an emotional response, interior consequence or direction."),
        new("Narrative","Arcs with a later beat and setups with a resolution, abandonment or ending in a later chapter of the same role."),
        new("Causal","Decision scenes with a structured dependency in a later chapter. Direct navigation and inferred encounters are excluded."),
        new("Literary voice","Scenes with an explicit technique cue, attributed speech or an edition voice profile.")
    ];

    public IReadOnlyList<EditorialConnection> Connections { get; }
    public IReadOnlyList<EditorialCoverage> Coverage { get; }
    public IReadOnlyList<EditorialIssue> Issues { get; }
    public IReadOnlyList<DependencyCandidate> Proposals { get; }
    public NarrativeBreakdown Narrative { get; }
    public int CitedOrigins { get; }
    public IReadOnlyList<string> Limits { get; }
    public bool Truncated { get; }

    public static ManuscriptAtlas For(BookEdition book,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var cache=Editions.GetOrCreateValue(book);
        lock (cache.Gate)
        {
            token.ThrowIfCancellationRequested();
            return cache.Current??=new ManuscriptAtlas(book,token);
        }
    }

    private ManuscriptAtlas(BookEdition book,CancellationToken token)
    {
        var graph=new Compiler(book,token);
        graph.Index();
        graph.Connect();
        var links=graph.Connections.OrderByDescending(c=>c.Approved)
            .ThenByDescending(c=>c.Confidence).ThenBy(c=>c.SourceChapter).ThenBy(c=>c.DestinationChapter).ToArray();
        var weak=new List<EditorialIssue>();
        int arcs=book.Arcs.Count(a=>ManuscriptEvidence.Continues(book,a,token));
        Coverage=Array.AsReadOnly(MeasureRoutes(book,graph,weak,arcs,token));
        var narrative=Coverage.Single(c=>c.Category=="Narrative");
        Narrative=new(arcs,book.Arcs.Count,narrative.Covered-arcs,narrative.Total-book.Arcs.Count);
        CitedOrigins=graph.Cited.Count;
        // Give each viewpoint a first example before adding more categories
        // for the same role. Distinct roles may share a display name.
        Issues=Array.AsReadOnly(weak.OrderBy(i=>i.Score).ThenBy(i=>i.Chapter)
            .ThenBy(i=>i.Category,StringComparer.Ordinal).GroupBy(i=>graph.Sites[i.Scene].Scene.ViewpointId)
            .SelectMany(group=>group.Select((issue,rank)=>(issue,rank))).OrderBy(x=>x.rank)
            .ThenBy(x=>x.issue.Score).Select(x=>x.issue).Take(IssueLimit).ToArray());
        var proposed=links.Where(c=>c.CanPropose).Select(c=>new DependencyCandidate(
            new(c.Origin,c.Action,c.Destination,c.Quote),c.Reason,c.Confidence))
            .DistinctBy(c=>c.Link).Take(129).ToArray();
        int slots=Math.Min(128,256-(book.AuthorPolicy?.PassageDependencies?.Count ?? 0));
        Proposals=Array.AsReadOnly(proposed.Take(slots).ToArray());
        Truncated=graph.Limits.Count!=0;
        if (weak.Count>IssueLimit)
            graph.Limits.Add($"The review shows {IssueLimit} of {weak.Count} examples, giving each role a turn.");
        if (proposed.Length>slots)
        {
            graph.Limits.Add($"The editor can offer {slots} more connections in this revision.");
            var offered=Proposals.Select(p=>p.Link).ToHashSet();
            for (int i=0;i<links.Length;i++)
                if (links[i] is {CanPropose:true} c && !offered.Contains(new(c.Origin,c.Action,c.Destination,c.Quote)))
                    links[i]=c with {CanPropose=false};
        }
        Connections=Array.AsReadOnly(links);
        Limits=Array.AsReadOnly(graph.Limits.ToArray());
    }

    private static EditorialCoverage[] MeasureRoutes(BookEdition book,Compiler graph,
        List<EditorialIssue> issues,int arcs,CancellationToken token)
    {
        var coverage=Measures.ToDictionary(m=>m.Category,_=>(Covered:0,Total:0),StringComparer.Ordinal);
        coverage["Narrative"]=(arcs,book.Arcs.Count);
        var relations=book.Facts.Where(f=>f.Relationship!=null).Select(f=>f.Id).ToHashSet(StringComparer.Ordinal);
        var info=book.Facts.Where(f=>f.ReaderVisible && f.KnownTo.Count>0).Select(f=>f.Id).ToHashSet(StringComparer.Ordinal);
        var timed=book.EventRules.SelectMany(e=>e.Trigger==null ? e.AlsoTriggeredBy :
            e.AlsoTriggeredBy.Append(e.Trigger)).Select(t=>t.SceneId).ToHashSet(StringComparer.Ordinal);
        // Keep the weakest example for each dimension and role. A long
        // principal route must not crowd every supporting role out of review.
        var examples=new Dictionary<(string Actor,string Category),EditorialIssue>();
        var roleCounts=new Dictionary<(string Actor,string Category),(int Covered,int Total)>();
        foreach (var site in graph.Sites.Values)
        {
            token.ThrowIfCancellationRequested();
            var scene=site.Scene;
            var actions=site.Decisions;
            bool people=scene.People.Count!=0;
            bool held=scene.Possessions.Count+scene.InitialPlacements.Count+scene.LocationClaims.Count+
                scene.SituationClaims.Count+scene.SituationChanges.Count+scene.SourceHandoffs.Count>0 ||
                actions.Any(a=>a.Held!=null || a.Handoff!=null || a.Exchange!=null ||
                    a.SituationRequires.Count+a.SituationChanges.Count>0);
            bool knowledgeable=actions.Any(a=>a.BeliefRequires!=null || a.KnowledgeRequires!=null ||
                a.Account!=null || a.Add.Any(info.Contains));
            void Register(string category,bool met,string? reason=null,string? evidence=null)
            {
                var previous=coverage[category];
                coverage[category]=(previous.Covered+(met ? 1 : 0),previous.Total+1);
                var key=(scene.ViewpointId,category);
                var prior=roleCounts.GetValueOrDefault(key);
                roleCounts[key]=(prior.Covered+(met ? 1 : 0),prior.Total+1);
                if (met || reason==null || site.Depth.Category=="Cameo" && category is "Story" or "Causal") return;
                if (!examples.TryGetValue(key,out var existing) || scene.Chapter<existing.Chapter)
                    examples[key]=new(category,site.Name,site.Depth.Category,scene.Chapter,scene.Id,reason,0)
                    {
                        Title=scene.Title,Evidence=evidence ?? ManuscriptEvidence.Sentences(scene).FirstOrDefault().Text
                    };
            }
            if (!scene.Ending)
            {
                Register("Story",actions.Length>=2,site.Depth.Category=="Principal"
                    ? "Check whether the principal role needs a second consequential option here."
                    : "Check whether the supporting role has a meaningful reason to act.");
                Register("Chronological",actions.Any(a=>a.Minutes>0 || a.Timing!=null) || timed.Contains(scene.Id));
            }
            Register("Character",people || scene.Interior!=null || scene.ViewpointTraits.Count>0);
            if (people)
                Register("Relationship",actions.Any(a=>a.EmotionalEffect!=null ||
                    a.Add.Concat(ManuscriptEvidence.Removes(a)).Any(relations.Contains)),
                    "Check whether this encounter should affect a later relationship.");
            if (people || knowledgeable) Register("Knowledge",knowledgeable,
                "Check who actually heard or observed the relevant information.");
            if (held) Register("Physical",scene.LocationClaims.Count+scene.SituationClaims.Count+
                    scene.SourceHandoffs.Count>0 || scene.Arrivals.Any(a=>a.Held!=null) ||
                    actions.Any(a=>a.Held!=null || a.Handoff!=null || a.Exchange!=null || a.SituationRequires.Count>0),
                    "Check whether a later passage depends on custody or a changed condition.");
            if (people || scene.Interior!=null || actions.Any(a=>a.EmotionalEffect!=null))
                Register("Emotional",scene.Interior!=null || scene.Direction?.Techniques.ContainsKey("psychology")==true ||
                    actions.Any(a=>a.EmotionalEffect!=null || a.AfterInterior!=null));
            foreach (var seed in (scene.World?.Narrative ?? []).Where(r=>r.Kind=="seed"))
                Register("Narrative",graph.Paired.Contains((scene.Id,seed.Key)),
                    "Follow this setup to an authored payoff or mark where it is deliberately left open.",seed.Evidence);
            if (actions.Length>0) Register("Causal",graph.Structural.Contains(scene.Id),
                "Check whether a consequence should persist beyond this decision.");
            Register("Literary voice",scene.Speech.Count>0 || scene.Direction!=null || book.NarrativeStyle?.Voice!=null);
        }
        foreach (var (key,example) in examples)
        {
            var count=roleCounts[key];
            issues.Add(example with {Score=(int)Math.Round(100d*count.Covered/count.Total)});
        }
        return Measures.Select(m=>new EditorialCoverage(m.Category,coverage[m.Category].Covered,
            coverage[m.Category].Total,m.Detail)).ToArray();
    }
}
