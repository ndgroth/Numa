using Numa.Core;

namespace Numa.BookStudio;

public sealed record AlternativeTotals(int Decisions,int Evaluated,int ChangedOptions,int ChangedWorld,
    int DifferentRoutes,int DifferentEndings,int Inconclusive)
{
    internal static AlternativeTotals? From(Reading? state)
    {
        if(state==null)return null;
        var comparisons=state.Turns.Select(t=>t.Comparison).OfType<DecisionComparison>().ToArray();
        if(comparisons.Length==0)return null;
        return new(comparisons.Length,comparisons.Sum(c=>c.Alternatives),comparisons.Sum(c=>c.ChangedOptions),
            comparisons.Sum(c=>c.ChangedWorld),comparisons.Sum(c=>c.DifferentRoutes),comparisons.Sum(c=>c.DifferentEndings),
            comparisons.Sum(c=>c.Inconclusive));
    }
}

// Comparisons at mismatched visits are not proof that an opportunity changed.
// Keep direct presentation differences separate from delayed, latent effects.
public sealed record ChoiceImpact(int Matched,int ChangedEligibility,int ChangedExperience,int Latent,
    int PresentationOnly,int Indistinguishable,int Unaligned,int Unreached,bool Rejoined,bool DifferentEndings)
{
    public static ChoiceImpact Compare(IReadOnlyList<BranchCheckpoint> points,bool differentEndings)
    {
        int matched=0,eligibility=0,experience=0,latent=0,wording=0,same=0,unaligned=0,unreached=0;
        bool differed=false,rejoined=false;
        foreach(var horizon in points.GroupBy(p=>p.After).OrderBy(g=>g.Key))
        {
            var point=horizon.FirstOrDefault(p=>p.Alignment is "same visit" or "matched later visit");
            if(point==null)
            {
                if(horizon.Any(p=>p.Alignment=="unreached"))unreached++;
                else unaligned++;
                continue;
            }
            matched++;
            if(point.StateDifferences.Contains("eligible actions"))eligibility++;
            else if(point.VisibleDifferences.Any(v=>v is "inventory" or "arcs" or "tracked concepts" or
                "visible conditions" or "events reported" or "speech" or "commitments" or "personal threads"))experience++;
            else if(point.StateDifferences.Any(v=>v!="time"))latent++;
            else if(point.VisibleDifferences.Length>0 || point.StateDifferences.Length>0)wording++;
            else {same++;rejoined=differed;continue;}
            if(point.StateDifferences.Any(v=>v!="time") || point.VisibleDifferences.Any(v=>
                v is not ("narration" or "surroundings" or "choices")))differed=true;
            rejoined=false;
        }
        return new(matched,eligibility,experience,latent,wording,same,unaligned,unreached,rejoined,differentEndings);
    }

    public string Describe()=> $"{Matched} aligned checks · {ChangedEligibility} with different legal actions · " +
        $"{ChangedExperience} with other visible consequences · {Latent} with a latent effect · " +
        $"{PresentationOnly} with presentation or timing changes · {Indistinguishable} with no recorded difference · " +
        $"{Unaligned} unaligned · {Unreached} unreached"+(Rejoined?" · later reconvergence":"")+
        (DifferentEndings?" · distinct endings":"");
}
