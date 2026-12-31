using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Intelligence;

// Seven contrasts on voluntary choices and seven broad genre indicators.
// A neutral 0.5 means the alternatives did not distinguish a preference.
internal sealed record ReaderSignal(double[] Values)
{
    internal const int Traits=7,Width=14;
    internal static bool Bounded(double[]? values)=>values is {Length:Width} && values.All(v=>v is >=0 and <=1);
    internal bool Valid=>Bounded(Values);
}

internal sealed record ReaderTaste(int Decisions,double[] History,double[] Recent)
{
    [JsonIgnore] public bool Valid=>Decisions is >0 and <=1000000 &&
        ReaderSignal.Bounded(History) && ReaderSignal.Bounded(Recent);

    internal static ReaderTaste Add(ReaderTaste? prior,ReaderSignal next)
    {
        if (prior==null) return new(1,[..next.Values],[..next.Values]);
        int count=Math.Min(1000000,prior.Decisions+1);
        double[] Update(double[] values,int span)=>values.Select((x,i)=>
            Math.Clamp(x+(next.Values[i]-x)/Math.Min(span,count),0,1)).ToArray();
        return new(count,Update(prior.History,96),Update(prior.Recent,8));
    }

    internal double[] Current()=>Recent.Select((v,i)=>.6*v+.4*History[i]).ToArray();

    // Deterministic k-means groups only this reader's own histories.
    // The most recent context chooses a cluster. Sparse histories pool directly.
    internal static (double[]? Center,int Groups) Match(IEnumerable<ReaderTaste> input)
    {
        var items=input.Take(17).Where(t=>t.Valid).ToArray();
        if (items.Sum(t=>t.Decisions)<ReaderPattern.MinimumDecisions) return (null,0);
        var points=items.Select(t=>t.Current()).ToArray();
        static double Distance(double[] a,double[] b)
        {
            double total=0;
            for (int i=0;i<ReaderSignal.Traits;i++) total+=Math.Pow(a[i]-b[i],2);
            return total;
        }
        var centers=new List<double[]> {points[0]};
        int limit=Math.Min(3,Math.Max(1,points.Length/3));
        while (centers.Count<limit)
        {
            var next=points.MaxBy(p=>centers.Min(c=>Distance(p,c)))!;
            if (centers.Min(c=>Distance(next,c))<.04) break;
            centers.Add(next);
        }
        int Closest(double[] point)=>Enumerable.Range(0,centers.Count).MinBy(i=>Distance(point,centers[i]));
        double[] Mean(int[] indices)
        {
            var sums=new double[ReaderSignal.Width];
            double weight=0;
            foreach (int i in indices)
            {
                double w=Math.Sqrt(Math.Min(items[i].Decisions,64))/(1+.1*i);
                weight+=w;
                for (int j=0;j<sums.Length;j++) sums[j]+=points[i][j]*w;
            }
            return sums.Select(v=>v/weight).ToArray();
        }
        var all=Enumerable.Range(0,points.Length).ToArray();
        for (int pass=0;pass<6;pass++)
        {
            var assignment=points.Select(Closest).ToArray();
            for (int k=0;k<centers.Count;k++)
            {
                var group=all.Where(i=>assignment[i]==k).ToArray();
                if (group.Length>0) centers[k]=Mean(group);
            }
        }
        var recent=centers[Closest(points[0])];
        var whole=Mean(all);
        return (recent.Select((v,i)=>.65*v+.35*whole[i]).ToArray(),centers.Count);
    }
}
