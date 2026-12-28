namespace Numa.Core;

// A projection of one person's experiences in the order they happened.
// Corrections retire interpretations, never the events that prompted them.
internal sealed class ExpectationHistory
{
    internal const int Limit = 8;
    private readonly Dictionary<int,string> entries = [];
    private string lastChange = "unseen";

    internal bool Active(int revision) => entries.GetValueOrDefault(revision) is "supports" or "challenges";
    internal bool Revised(int revision) => entries.GetValueOrDefault(revision)=="reconsidered";
    internal bool Settled(int revision) => entries.GetValueOrDefault(revision)=="resolved";
    internal int Supporting => entries.Values.Count(e=>e=="supports");
    internal int Opposing => entries.Values.Count(e=>e=="challenges");

    internal string Phase => (Supporting,Opposing) switch
    {
        (>0,>0) => "conflicted",
        (>0,0) => "hopeful",
        (0,>0) => "wary",
        _ => lastChange
    };

    internal void Apply(int revision,string effect,int? earlierRevision=null,string? newEffect=null)
    {
        if (revision<=0 || entries.ContainsKey(revision) || entries.Count>=Limit) return;
        if (effect is "supports" or "challenges")
        {
            entries.Add(revision,effect);
            return;
        }
        if (effect is not ("resolves" or "reconsiders")) return;
        var prior=entries.Keys.Where(k=>k<revision && (earlierRevision==null || k==earlierRevision) &&
            (Active(k) || effect=="resolves" && Revised(k))).ToArray();
        if (prior.Length==0) return;
        lastChange=effect=="resolves" ? "resolved" : "reconsidered";
        foreach (var key in prior) entries[key]=lastChange;
        entries.Add(revision,newEffect is "supports" or "challenges" ? newEffect : "change");
    }

    internal bool Applied(int revision) => entries.ContainsKey(revision);
}
