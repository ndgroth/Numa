using Numa.Web.Services;
using Numa.Core;
using Numa.BookStudio.Pages;

namespace Numa.BookStudio;

internal sealed class LiteraryMapView
{
    internal static readonly IReadOnlyDictionary<string,string> States=new Dictionary<string,string>
    {
        ["authored"]="Authored treatment",["possible"]="Treatment to consider",["after"]="Proposed outcome treatment",["approved"]="Explicit approval",["candidate"]="Review candidate",
        ["incomplete"]="Missing evidence",["protected"]="Protected text",["unmarked"]="Unmarked"
    };

    internal static readonly IReadOnlyDictionary<string,string> Origins=new Dictionary<string,string>
    {
        ["Authored"]="Edition",["Proposal"]="Editorial proposal",["Profile"]="Directed profile",
        ["Reviewed"]="Specialist comparison",["Wording"]="Words to inspect"
    };

    internal static string Status(LiteraryPassage passage) => passage.Site.Status switch
    {
        ExpansionStatus.Authored=>"protected",ExpansionStatus.Approved=>"approved",
        ExpansionStatus.Candidate=>"candidate",ExpansionStatus.Incomplete=>"incomplete",_=>"unmarked"
    };

    internal sealed record Row(int Number,LiteraryPassage[] Passages);
    internal LiteraryMap Map { get; }
    internal string[] Viewpoints { get; }
    internal IReadOnlyList<LiteraryPassage> Matches { get; }
    internal Row[] Timeline { get; }
    internal Row[] Visible { get; }
    internal int Pages { get; }
    internal int Current { get; }
    internal int? Selected { get; }
    internal int? Previous { get; }
    internal int? Next { get; }
    internal bool Open { get; }
    internal IReadOnlyList<LiteraryProbe> Probes { get; }
    private readonly Dictionary<string,string> filters;

    internal Dictionary<string,string> Link(int? chapter=null,int page=1,bool play=false,string? motif=null)
    {
        var link=new Dictionary<string,string>(filters) {["mapPage"]=page.ToString()};
        if (chapter.HasValue)
        {
            link["mapChapter"]=chapter.Value.ToString();
            if (play) link["compareChapter"]=chapter.Value.ToString();
        }
        if (motif!=null) link["mapMotif"]=motif;
        return link;
    }

    internal LiteraryMapView(ReviewModel page,ThemeReview review,PublishedBook edition,CancellationToken token)
    {
        Map=LiteraryMap.Read(edition.Book,review.Expansions,review.Annotations,review.WardrobeNotes,
            review.Study,review.Sites,token);
        Viewpoints=Map.Passages.Select(p=>p.Viewpoint).Distinct().Order(StringComparer.Ordinal).ToArray();
        filters=new(){["id"]=page.Id,["tab"]="themes"};
        bool Add(string key,string? value,bool valid)
        {
            if (!valid || string.IsNullOrEmpty(value)) return false;
            filters.Add(key,value);
            return true;
        }
        bool byRole=Add("mapViewpoint",page.MapViewpoint,Viewpoints.Contains(page.MapViewpoint));
        bool byArea=Add("mapArea",page.MapArea,LiterarySignals.Dimensions.ContainsKey(page.MapArea??""));
        bool byKind=Add("mapKind",page.MapKind,LiteraryTreatment.Kinds.ContainsKey(page.MapKind??""));
        bool byOrigin=Add("mapEvidence",page.MapEvidence,Origins.ContainsKey(page.MapEvidence??""));
        bool byState=Add("mapState",page.MapState,States.ContainsKey(page.MapState??""));
        bool byMotif=Add("mapMotif",page.MapMotif,Map.Motifs.Any(m=>m.Name==page.MapMotif));
        Selected=page.MapChapter is >0 ? page.MapChapter : null;
        Open=filters.Count>2 || Selected.HasValue || page.MapPage.HasValue;
        bool Accept(LiteraryPassage p)
        {
            if (byRole && p.Viewpoint!=page.MapViewpoint) return false;
            bool authored=p.Treatments.Any(t=>!byKind || t.Kind==page.MapKind);
            bool proposed=p.Suggestions.Any(m=>!byKind || m.ReviewKind==page.MapKind);
            bool after=p.AfterDecision.Any(m=>!byKind || m.Kind==page.MapKind);
            if (byKind && !authored && !proposed && !after || byState && !(page.MapState switch
                {
                    "authored"=>authored,"possible"=>proposed,"after"=>after,_=>Status(p)==page.MapState
                })) return false;
            return !byArea && !byOrigin && !byMotif || p.Marks.Any(m=>
                (!byArea || m.Area==page.MapArea) && (!byOrigin || m.Origin.ToString()==page.MapEvidence) &&
                (!byMotif || string.Equals(m.Motif,page.MapMotif,StringComparison.OrdinalIgnoreCase)));
        }
        var rows=Map.Passages.Where(Accept).ToArray();
        Timeline=rows.GroupBy(p=>p.Chapter).Select(g=>new Row(g.Key,g.ToArray())).ToArray();
        Matches=Selected.HasValue ? rows.Where(p=>p.Chapter==Selected).ToArray() : rows;
        Previous=Timeline.LastOrDefault(r=>r.Number<Selected)?.Number;
        Next=Timeline.FirstOrDefault(r=>r.Number>Selected)?.Number;
        const int size=12;
        Pages=Math.Max(1,((Selected.HasValue ? Matches.Count : Timeline.Length)+size-1)/size);
        Current=Math.Clamp(page.MapPage ?? 1,1,Pages);
        int skip=(Current-1)*size;
        Visible=Selected is int n ? [new(n,Matches.Skip(skip).Take(size).ToArray())] :
            Timeline.Skip(skip).Take(size).ToArray();
        Probes=Selected.HasValue && review.SelectedChapter==Selected
            ? new AgencyPlaytest(edition.Book,edition.StartReading).ProbeLiterary(Visible.SelectMany(r=>r.Passages),token)
            : [];
    }
}
