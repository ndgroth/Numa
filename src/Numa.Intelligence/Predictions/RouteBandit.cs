namespace Numa.Intelligence;

// One small contextual bandit per approved agent, task and concrete model.
// A normal dispatch can supply evidence. The policy never issues a probe.
internal sealed partial class AiExecutor
{
    private readonly record struct RouteContext(bool Foreground,bool Dependent,bool Large)
    {
        internal static RouteContext For(AiRequest request) =>
            new(request.Priority==ReadingPriority.Foreground,request.DependsOn!=null,request.MaxTokens>1200);
    }

    private sealed class Arm
    {
        internal DateTimeOffset Last;
        internal int Completed,Failed,Judged,Approved,Revised;
        internal double TimeMs,CostCents;

        internal void Complete(double duration,int cost)
        {
            TimeMs+=(duration-TimeMs)/Math.Min(++Completed,64);
            CostCents+=(cost-CostCents)/Math.Min(Completed,64);
        }

        internal ArmSnapshot Snapshot()=>new(Completed,Failed,Judged,Approved,Revised,TimeMs,CostCents);
    }

    private readonly record struct ArmSnapshot(int Completed,int Failed,int Judged,int Approved,int Revised,
        double TimeMs,double CostCents)
    {
        internal bool Ready=>Judged>=8 && Completed>=8;
        internal double Acceptance=>Approved/(double)Judged;
        internal double Failure=>Failed/(double)(Failed+Completed);
        internal double Revision=>Revised/(double)Judged;

        // UCB favours the less sampled of otherwise competitive arms. Hard
        // quality, latency, credit and risk gates apply before this comparison.
        internal double Utility(int total) =>
            Acceptance-.6*Failure-.2*Revision-.1*TimeMs/(TimeMs+4000)-.1*CostCents/(CostCents+5) +
            .05*Math.Sqrt(2*Math.Log(total)/Judged);
    }

    // All mutations share the executor's existing admission lock. The context
    // has only eight possible values and expires with its bounded timing key.
    private Arm? Bandit(RequestEstimate estimate,bool create)
    {
        if (estimate.Context is not {} context || !timings.TryGetValue(estimate.Key,out var series)) return null;
        var now=clock.GetUtcNow();
        if (series.Arms.TryGetValue(context,out var arm) && now-arm.Last<=TimeSpan.FromMinutes(30))
            return arm;
        return create ? series.Arms[context]=new() {Last=now} : null;
    }

    private void ObserveRoute(RequestEstimate estimate,AiJobSnapshot job)
    {
        if (estimate.Context==null || job.Model=="Hosted · automatic") return;
        lock (gate)
        {
            if (Bandit(estimate,true) is not {} arm) return;
            arm.Last=clock.GetUtcNow();
            if (job.ProviderFailed) arm.Failed++;
            else if (job is {Status:AiJobStatus.Completed,CostCents:>=0 and int cost})
                arm.Complete((job.FinishedAt!.Value-job.StartedAt!.Value).TotalMilliseconds,cost);
        }
    }

    private void JudgeRoute(RequestEstimate estimate,bool accepted,bool revision)
    {
        if (Bandit(estimate,false) is not {} arm) return;
        arm.Judged++;
        if (accepted) arm.Approved++;
        if (revision) arm.Revised++;
    }

    private bool? PreferAutomatic(AiRequest request,string original,string candidate,bool fast,PredictionEngine engine)
    {
        if (request is not {Model:"Hosted · automatic",Local:false} ||
            !engine.Enabled(PredictionTask.ModelQuality) ||
            original.Equals(candidate,StringComparison.OrdinalIgnoreCase)) return null;
        RequestEstimate baseline,option;
        ArmSnapshot a,b;
        lock (gate)
        {
            baseline=EstimateRequest(request with { Model=original },Occupied,null);
            option=EstimateRequest(request with { Model=candidate },Occupied,null);
            if (Bandit(baseline,false)?.Snapshot() is not {Ready:true} first ||
                Bandit(option,false)?.Snapshot() is not {Ready:true} next) return null;
            a=first;
            b=next;
        }

        var x=baseline.Predict(engine);
        var y=option.Predict(engine);
        // No reduction in observed quality is allowed. Fast may tie if it
        // saves time or cost. Deep still requires a five-point improvement.
        double gain=(y.Quality??b.Acceptance)-(x.Quality??a.Acceptance);
        if (gain<(fast ? 0 : .05) || b.Acceptance<a.Acceptance ||
            b.Failure>a.Failure || b.Revision>a.Revision || b.CostCents>a.CostCents ||
            b.TimeMs>a.TimeMs+50 || (y.FailureRisk??0)>(x.FailureRisk??0) ||
            (y.RevisionRisk??0)>(x.RevisionRisk??0) || (y.DurationMs??0)>(x.DurationMs??0) ||
            option.Signals[PredictionTask.ModelQuality].Prior<baseline.Signals[PredictionTask.ModelQuality].Prior)
            return false;
        int total=a.Judged+b.Judged;
        if (fast && gain==0 && b.CostCents>=a.CostCents && b.TimeMs>=a.TimeMs) return false;
        return b.Utility(total)>a.Utility(total);
    }
}
