using Numa.Core;

namespace Numa.BookStudio;

internal static partial class AmbitionReview
{
    private const int ReturnLimit=48;

    // Select across the whole timeline before spending on any one encounter.
    // Favour independently noted conflicts and pairs with repeated contact.
    private static Site[] SelectSites(List<Site> candidates,int maximum,HashSet<string> conflicts,CancellationToken token)
    {
        if (candidates.Count==0) return [];
        var frequency=new Dictionary<(string Role,string First,string Second),int>();
        static IEnumerable<(string,string,string)> Contacts(Site site)
        {
            var people=site.People.Select(p=>p.Id).Order(StringComparer.Ordinal).ToArray();
            for (int i=0;i<people.Length;i++)
                for (int j=i+1;j<people.Length;j++)
                    yield return (site.Origin.Viewpoint,people[i],people[j]);
        }
        foreach (var site in candidates)
        {
            token.ThrowIfCancellationRequested();
            foreach (var pair in Contacts(site)) frequency[pair]=frequency.GetValueOrDefault(pair)+1;
        }
        var sorted=candidates.OrderBy(s=>s.Origin.Chapter).ThenBy(s=>s.Origin.Order)
            .ThenBy(s=>s.Origin.Viewpoint,StringComparer.Ordinal).ToArray();
        int start=sorted[0].Origin.Chapter;
        long span=sorted[^1].Origin.Chapter-start+1L;
        var ranked=sorted.GroupBy(s=>(s.Origin.Chapter-start)*maximum/span)
            .SelectMany(g=>g.OrderByDescending(s=>s.Opening.Any(e=>conflicts.Contains(e.ParagraphId)))
                .ThenByDescending(s=>Contacts(s).Max(p=>frequency[p])>1)
                .Select((s,rank)=>(Site:s,Rank:rank)))
            .OrderBy(x=>x.Rank);
        var chosen=new List<Site>();
        var used=new HashSet<string>(StringComparer.Ordinal);
        foreach (var (candidate,_) in ranked)
        {
            token.ThrowIfCancellationRequested();
            var citations=candidate.Opening.Concat(candidate.Remaining).Select(e=>e.ParagraphId);
            if (citations.Any(used.Contains) || chosen.Any(s=>s.Origin.Viewpoint==candidate.Origin.Viewpoint &&
                s.Origin.Order<=candidate.Later.Order && candidate.Origin.Order<=s.Later.Order)) continue;
            used.UnionWith(citations);
            chosen.Add(candidate);
            if (chosen.Count==maximum) break;
        }
        return chosen.OrderBy(s=>s.Origin.Chapter).ThenBy(s=>s.Origin.Order).ToArray();
    }

    internal static IReadOnlyList<AmbitionStudy> Segments(AmbitionStudy study) => study.Segments ?? [study];

    internal static AmbitionStudy Combine(ImportedBook source,IReadOnlyList<AmbitionStudy> parts)
    {
        if (parts.Count==1) return parts[0];
        var plans=parts.SelectMany(s=>s.Plans).OrderBy(p=>p.Chapter).ThenBy(p=>p.Order).ToArray();
        return new(NetworkVersion,source.Sha256,ManuscriptCast.Hash(new
            { Version=NetworkVersion,source.Sha256,segments=parts.Select(s=>s.Fingerprint).ToArray() }),plans)
            { Segments=parts.ToArray() };
    }

    private static int RuleCount(AmbitionStudy study) =>
        study.Plans.Count*RulesPerPlan+(study.Circle==null ? 0 : 1);

    // Link a local pair once. An independent refusal keeps its first
    // encounter and cannot erase the rest of the novel.
    private static async Task<AmbitionStudy> ConnectAsync(ImportedBook source,Site[] sites,List<AmbitionPlan> plans,
        StudioModelCalls writer,StudioModelCalls critic,int budget,CancellationToken token)
    {
        var retained=new List<AmbitionStudy>();
        var pending=plans.ToList();
        while (pending.Count>0 && retained.Count<SegmentLimit && budget>=RulesPerPlan)
        {
            token.ThrowIfCancellationRequested();
            var first=pending[0];
            pending.RemoveAt(0);
            var part=Bind(source,[first]);
            if (budget>=2*RulesPerPlan)
            {
                var partner=pending.FirstOrDefault(p=>CanDevelop(first,p) ||
                    budget>=CircleRules && FindCircle(sites,first,p)!=null);
                partner??=pending.FirstOrDefault(p=>!Overlap(first,p) &&
                    !pending.Any(other=>other!=p && Overlap(p,other)));
                if (partner!=null)
                {
                    pending.Remove(partner);
                    try
                    {
                        if (FindCircle(sites,first,partner) is {} context)
                        {
                            if (await ReviewCircleAsync(context,writer,critic,token) is {} circle)
                                part=Bind(source,[first,partner],circle:circle);
                        }
                        else if (CanDevelop(first,partner))
                        {
                            if (await DevelopAsync(first,partner,sites,writer,critic,token) is {} development)
                                part=Bind(source,[first,partner],development);
                        }
                        else part=Bind(source,[first,partner]);
                    }
                    catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true) ||
                        writer.CacheOnlyMode || critic.CacheOnlyMode) { }
                }
                else if (pending.FirstOrDefault(p=>Overlap(first,p)) is {} unsupported)
                    pending.Remove(unsupported);
            }
            retained.Add(part);
            budget-=RuleCount(part);
        }
        return Combine(source,retained);
    }
}
