namespace Numa.Intelligence;

// Four choices give at most 64 non-empty ordered prefixes. Prefixes include
// stopping early and using none of the remaining budget.
internal static class PrefetchPolicy
{
    internal readonly record struct Option(string Id,double Weight,double Approval,double Reuse,int DurationMs);

    internal static string[] Order(Option[] options,int budget,int window)
    {
        if (options.Length is 0 or >4 || budget<=0 || window<=0 ||
            options.Any(o=>o.DurationMs<=0 || o.Weight<0 || !double.IsFinite(o.Weight))) return [];
        var total=options.Sum(o=>o.Weight);
        if (total<=0) return [];
        // Penalize long residual waits above the expected on-demand wait.
        // A ready bonus alone can starve the most costly, likely branch.
        double meanWait=options.Sum(o=>o.Weight/total*o.DurationMs);
        var lead=new int[options.Length];
        int Tail()
        {
            // Each branch contributes approved and rejected outcomes. A
            // rejected draft saves no time. Use normalized choice mass for
            // the quantile (the reuse hint is not a probability distribution).
            Span<(int Wait,double Probability)> distribution=stackalloc (int,double)[8];
            int n=0;
            for (int i=0;i<options.Length;i++)
            {
                var o=options[i];
                var p=o.Weight/total;
                distribution[n++]=(o.DurationMs-lead[i],p*o.Approval);
                distribution[n++]=(o.DurationMs,p*(1-o.Approval));
            }
            distribution[..n].Sort();
            double cumulative=0;
            for (int i=0;i<n;i++)
                if ((cumulative+=distribution[i].Probability)>=.95-1e-10) return distribution[i].Wait;
            return distribution[n-1].Wait;
        }
        int originalTail=Tail();
        var proposed=new string[options.Length];
        string[] best=[];
        double bestValue=0;
        void Visit(int mask,int depth,int elapsed,double utility)
        {
            double value=utility+.1*(originalTail-Tail());
            if (value>bestValue+.01)
            {
                bestValue=value;
                best=proposed[..depth];
            }
            if (elapsed>=window || depth>=budget) return;
            for (int i=0;i<options.Length;i++)
            {
                if ((mask&(1<<i))!=0) continue;
                var o=options[i];
                var probability=o.Weight/total;
                var run=Math.Min(o.DurationMs,window-elapsed);
                // Reuse is conditional on an approved, ready result. Its score
                // already reflects selection, so blend it with the choice prior.
                double useful=(.75*probability+.25*o.Reuse)*o.Approval;
                double excess=Math.Min(run,Math.Max(0,o.DurationMs-meanWait));
                double saved=useful*(run+.6*excess);
                double waste=(1-useful)*run;
                double ready=run==o.DurationMs ? useful*Math.Min(2000,window*.2) : 0;
                proposed[depth]=o.Id;
                lead[i]=run;
                Visit(mask|(1<<i),depth+1,elapsed+run,utility+saved+ready-.12*waste);
                lead[i]=0;
            }
        }
        Visit(0,0,0,0);
        return best;
    }

    internal static string[] Plan(PrefetchCandidate[] candidates,PredictionEngine predictions,
        PreparationEstimate? forecast,int limit)
    {
        bool learned=false;
        var options=new Option[candidates.Length];
        for (int i=0;i<candidates.Length;i++)
        {
            var c=candidates[i];
            var selection=predictions.Ask(PredictionTask.Choice,c.Choice,c.Baseline);
            // Both models start from the same prior. Using a personalised
            // choice as the context prior would count the preference twice.
            var context=c.Context==null ? default : predictions.Ask(PredictionTask.ContextChoice,c.Context,c.Baseline);
            var weight=!context.Learned ? selection.Score : !selection.Learned ? context.Score
                : .5*(selection.Score+context.Score);
            var reuse=predictions.Ask(PredictionTask.DraftReuse,c.Reuse,weight);
            if (!selection.Learned && !context.Learned && reuse.Learned) weight=reuse.Score;
            int expected=forecast?.ExpectedMs??17000;
            var duration=predictions.Ask(PredictionTask.ChoiceDuration,c.Work,PredictionTime.Normalize(expected));
            var approval=predictions.Ask(PredictionTask.ChoiceApproval,c.Work,forecast?.Execution?.Quality??.9);
            learned|=selection.Learned || context.Learned || reuse.Learned || duration.Learned || approval.Learned;
            int ms=Math.Clamp(PredictionTime.Milliseconds(duration.Score),Math.Max(100,expected/4),expected*4);
            var likely=approval.Score*(1-(forecast?.Execution?.FailureRisk??0));
            options[i]=new(c.Id,weight,likely,reuse.Score,ms);
        }
        // The previous page's projection is only a tie breaker. Current
        // evidence, eligibility, costs and the page budget always take priority.
        string? hint=forecast?.Continuation?.Preferred;
        var stable=candidates.OrderByDescending(c=>c.Baseline).ThenByDescending(c=>c.Id==hint).Select(c=>c.Id).ToArray();
        if (!learned) return stable;
        if (forecast==null)
            return options.OrderByDescending(o=>(.75*o.Weight+.25*o.Reuse)*o.Approval).Select(o=>o.Id).ToArray();
        return Order(hint==null ? options : options.OrderByDescending(o=>o.Id==hint).ToArray(),limit,forecast.UsefulWindowMs);
    }
}
