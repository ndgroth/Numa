using System.Text.RegularExpressions;

namespace Numa.Web.Services;

// Compare compatible takes only. Neither text, book/reader keys nor recording
// IDs enter the prediction log. Playing an inferred take is not an approval.
internal sealed partial class FoleyPreferences(ReadingPredictions? predictions)
{
    private readonly Lock gate=new();
    private readonly HashSet<(string Edition,string Scene,string Key,string Clip)> seen=[];
    private readonly Queue<(string Edition,string Scene,string Key,string Clip)> order=new();
    private const PredictionTask Task=PredictionTask.FoleyPreference;
    private const int Memory=8192;

    [GeneratedRegex(@"[a-z]{3,}",RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    private static float[] Describe(FoleyNeed need,SoundClip clip,int rank,int previous)
    {
        var labels=Words().Matches(clip.Keywords.ToLowerInvariant()).Select(m=>m.Value).ToHashSet(StringComparer.Ordinal);
        var terms=Words().Matches(need.Description.ToLowerInvariant()).Select(m=>m.Value).Distinct().ToArray();
        float Match(string? label)=>label!=null && labels.Contains(label) ? 1:0;
        var level=SoundDirector.ContactLevel(need.Description);
        return [
            1-rank/8f,
            1-Math.Min(1,Math.Abs(need.Seconds-clip.Seconds.GetValueOrDefault())/(float)Math.Max(need.Seconds,1)),
            terms.Count(labels.Contains)/(float)Math.Max(1,terms.Length),
            need.Material!=null ? 1:0,Match(need.Material),
            need.Style!=null ? 1:0,Match(need.Style),
            level switch { "light"=>Math.Max(Match("quiet"),Match("soft")), "strong"=>Math.Max(Match("hard"),Match("loud")), _=>0 },
            need.Style is "slow" or "brisk" ? Match(need.Style) : 0,
            Math.Min(previous,4)/4f
        ];
    }

    private bool First(string edition,FoleyNeed need,string id)
    {
        var key=(edition,need.SceneId,need.Key,id);
        lock (gate)
        {
            if (!seen.Add(key)) return false;
            order.Enqueue(key);
            if (order.Count>Memory) seen.Remove(order.Dequeue());
            return true;
        }
    }

    internal static PredictionBatch Example(FoleyNeed need,IReadOnlyList<SoundClip> candidates,
        IReadOnlyDictionary<string,int> earlier,string? approved)
    {
        var rows=new PredictionSample[candidates.Count];
        for(var i=0;i<candidates.Count;i++)
        {
            var clip=candidates[i];
            var features=Describe(need,clip,i,earlier.GetValueOrDefault(clip.Id));
            var baseline=.45*features[0]+.25*features[1]+.15*features[2]+.1*features[4]+.05*features[6];
            rows[i]=new(Task,features,clip.Id==approved ? 1:0,baseline);
        }
        return new(rows);
    }

    internal SoundClip? Choose(string edition,FoleyNeed need,IReadOnlyList<SoundClip> candidates,
        IReadOnlyDictionary<string,int> earlier,string? approved)
    {
        if (candidates.Count==0) return null;
        if (candidates.Count==1) return candidates[0];
        var engine=predictions?.Current;
        var rows=Example(need,candidates,earlier,approved).Rows;
        var choice=0;
        var best=double.NegativeInfinity;
        for(var i=0;i<rows.Length;i++)
        {
            var baseline=rows[i].Baseline;
            var learned=engine?.Predict(Task,rows[i].Features);
            var prior=earlier.GetValueOrDefault(candidates[i].Id);
            var score=(learned is {} p ? .55*baseline+.45*p : baseline)-.26*Math.Min(3,prior);
            if (score>best) { best=score; choice=i; }
        }
        // Only a matching saved editorial selection supplies a positive
        // example. A corrected choice at the same cue has its own identity.
        if (approved!=null && engine?.Enabled(Task)==true && rows.Count(r=>r.Label==1)==1 &&
            First(edition,need,approved))
            engine.ObserveBatch(rows);
        return candidates[choice];
    }
}
