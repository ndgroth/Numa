using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// Supervised nearest-centroid classifier. Refit from this project's approved
// bindings every time, so corrections replace stale evidence and labels
// never cross editions. Only send suggested IDs to the private review file.
internal static partial class GeographyLearner
{
    [GeneratedRegex(@"[\p{L}\p{M}]{3,48}",RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    private static HashSet<string> Terms(Scene scene)
    {
        var excerpt=scene.Passage[..Math.Min(scene.Passage.Length,1200)];
        return Words().Matches(excerpt).Select(m=>m.Value.ToLowerInvariant()).Take(96).ToHashSet(StringComparer.Ordinal);
    }

    internal static IReadOnlyList<GeographyAgent.Suggestion> Suggest(BookEdition book,
        IReadOnlyDictionary<string,string> labels,IReadOnlyDictionary<string,MapScene> mapped,CancellationToken token)
    {
        if (labels.Count<4) return [];
        var examples=labels.Select(pair=>(Site:pair.Value,Scene:book.FindScene(pair.Key)!))
            .DistinctBy(x=>x.Scene.Passage).Take(4096).Select(x=>(x.Site,Terms:Terms(x.Scene))).ToArray();
        var idf=examples.SelectMany(e=>e.Terms).CountBy(t=>t)
            .Where(x=>x.Value>=2 && x.Value<examples.Length)
            .ToDictionary(x=>x.Key,x=>Math.Log((examples.Length+1d)/(x.Value+1)));
        var classes=examples.GroupBy(x=>x.Site).Where(g=>g.Count()>=2).Select(g=>
        {
            var vector=g.SelectMany(e=>e.Terms).Where(idf.ContainsKey).CountBy(t=>t)
                .ToDictionary(x=>x.Key,x=>x.Value*idf[x.Key]);
            return (Site:g.Key,Vector:vector,Norm:Math.Sqrt(vector.Values.Sum(v=>v*v)));
        }).Where(x=>x.Norm>0).ToArray();
        if (classes.Length<2) return [];
        var index=classes.SelectMany(c=>c.Vector.Select(v=>(Word:v.Key,c.Site,Weight:v.Value/c.Norm)))
            .ToLookup(x=>x.Word);
        var proposals=new List<GeographyAgent.Suggestion>();
        foreach (var scene in book.Scenes)
        {
            token.ThrowIfCancellationRequested();
            if (scene.Ending || PovChoices.IsPicker(book,scene) || mapped.ContainsKey(scene.Id)) continue;
            var terms=Terms(scene).Where(idf.ContainsKey).ToArray();
            if (terms.Length<3) continue;
            var norm=Math.Sqrt(terms.Sum(t=>idf[t]*idf[t]));
            var candidates=terms.SelectMany(t=>index[t]).GroupBy(hit=>hit.Site)
                .Where(hits=>hits.Count()>=3)
                .Select(g=>(Id:g.Key,Score:g.Sum(hit=>idf[hit.Word]*hit.Weight)/norm))
                .OrderByDescending(c=>c.Score).ThenBy(c=>c.Id,StringComparer.Ordinal).Take(2).ToArray();
            if (candidates.Length==0 || candidates[0].Score<.55 ||
                candidates.Length>1 && candidates[0].Score-candidates[1].Score<.12) continue;
            proposals.Add(new(scene.Id,scene.Chapter,candidates[0].Id,Math.Round(candidates[0].Score,4)));
        }
        return proposals;
    }
}
