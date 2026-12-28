using System.Diagnostics;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    internal static async Task CheckThemeRankingAsync()
    {
        var all=await BlindPairsAsync(true);
        var areas=LiterarySpecialists.ThemeAreas;
        var examples=areas.Index().SelectMany(t=>Enumerable.Range(0,2).Select(_=>
            (t.Item.Id,Enumerable.Range(0,areas.Count).Select(i=>i==t.Index ? 1f : 0f).ToArray()))).ToArray();
        var index=new LiterarySpecialists.ThemeRanker(examples);
        foreach (var (id,v) in examples)
            Check.That(index.Rank(v) is [{Area:var selected}] && id==selected,
                "isolated specialist references preserve their own direction");
        Check.That(index.Rank(Enumerable.Repeat(1f/areas.Count,areas.Count).ToArray()).Length==0,
            "an exact mean supplies no known direction");
        var row=all.Last();
        var baseline=LiterarySpecialists.ThemeTargets(row.Source,[],[row.Area],default);
        var candidates=new List<LiterarySpecialists.ThemeTarget>();
        var second=LiterarySpecialists.ThemeTargets(row.Source,[],[row.Area],default,candidates);
        Check.That(candidates is [{Pair.SemanticMatch:true}] && baseline.SequenceEqual(second),
            "semantic nomination leaves ordinary discovery available");
        Console.WriteLine($"Verified {all.Length} distinct pairs, source markers, reference alignment and abstention without model calls.");
    }

    internal static async Task ThemeRankingAsync(string model,bool wide)
    {
        var pairs=await BlindPairsAsync(wide);
        var labels=LiterarySpecialists.ThemeAreas.Select(a=>a.Id).ToArray();
        Console.WriteLine($"Verified {pairs.Length} independent pairs · proposed labels without author approval");
        using var http=LiterarySpecialists.LocalThemeClient();
        using var stop=new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var installed=await OllamaStoryEmbeddings.InstalledAsync(http,model,stop.Token);
        var timer=Stopwatch.StartNew();
        var vectors=await LiterarySpecialists.EncodeAsync(http,installed.Name,
            pairs.Select(p=>LiterarySpecialists.PairText(p.Target.Pair)).ToArray(),stop.Token);
        Console.WriteLine($"{installed.Name} · {installed.Digest} · {vectors.Length} embeddings · " +
            $"{(pairs.Length+31)/32} batches · {timer.Elapsed.TotalSeconds:F1}s");
        var development=Enumerable.Range(0,500).OrderBy(i=>pairs[i].Source.Sha256,StringComparer.Ordinal).ToArray();
        var folds=development.Index().GroupBy(t=>t.Index%5).Select(g=>g.Select(t=>t.Item).ToArray()).ToArray();
        var found=new List<(string Area,int Rank,int Count,bool Query,bool Retrieved)>();
        void Score(int[] train,int[] test)
        {
            Check.That(!train.Intersect(test).Any(),"test cases cannot be reference vectors");
            var index=new LiterarySpecialists.ThemeRanker(train.Select(i=>(pairs[i].Area,vectors[i])).ToArray());
            foreach (var i in test)
            {
                var pair=pairs[i];
                var candidates=new List<LiterarySpecialists.ThemeTarget>();
                var lexical=LiterarySpecialists.ThemeTargets(pair.Source,[],labels,stop.Token,candidates);
                bool selected=candidates.Any(t=>t.Pair.Earlier==pair.Target.Pair.Earlier && t.Pair.Later==pair.Target.Pair.Later);
                var ranking=selected ? index.Rank(vectors[i]) : [];
                var original=lexical.Any(t=>t.Area==pair.Area);
                var rank=Array.FindIndex(ranking,t=>t.Area==pair.Area)+1;
                found.Add((pair.Area,rank,ranking.Length,original,selected));
            }
        }
        void Report(string label)
        {
            Console.WriteLine($"{label} · text search {found.Count(x=>x.Query)}/{found.Count} · paired {found.Count(x=>x.Retrieved)}");
            foreach (int k in new[]{1,2,3})
                Console.WriteLine($"Top {k} · {found.Count(x=>x.Rank>0 && x.Rank<=k)}/{found.Count} · " +
                    $"proposals {found.Sum(x=>Math.Min(k,x.Count))}");
            Console.WriteLine($"Combined {found.Count(x=>x.Query || x.Rank>0)}/{found.Count} · {timer.Elapsed.TotalSeconds:F1}s");
            foreach (var topic in found.GroupBy(x=>x.Area).OrderBy(g=>g.Key))
                Console.WriteLine($"{topic.Key} · {topic.Count(x=>x.Rank==1)} / {topic.Count(x=>x.Rank>0)} / {topic.Count()}");
            found.Clear();
        }
        foreach (var test in folds) Score(development.Except(test).ToArray(),test);
        Report("Five-fold cross-validation");
        if (!wide) return;
        Score(development,Enumerable.Range(500,pairs.Length-500).ToArray());
        Report("Separate genre holdout");
    }
}
