namespace Numa.Web.Services;

internal static class OperationalHealth
{
    internal static IReadOnlyList<OperationalAlert> Alerts(IReadOnlyList<CapabilityHealth> health,string coverage,
        ReadingAiActivity activity,HostedReconciliation? ledger,ReadingStorage? storage,DateTimeOffset now)
    {
        var result=new List<OperationalAlert>();
        if (ledger is {Expired:>0})
            result.Add(new("Review","Provider settlement","Expired credit holds need reconciliation before retrying."));
        if (activity.Jobs.Any(j=>j.Status is AiJobStatus.Queued or AiJobStatus.Running &&
            j.QueuedAt<=now.AddMinutes(-2)))
            result.Add(new("Review","Inference","A request has waited or run for more than two minutes."));
        if (activity.Jobs.Count(j=>!j.Distributed && j.Status==AiJobStatus.Failed)>=3)
            result.Add(new("Review","Provider","At least three requests failed in the retained window."));
        if (coverage=="Deferred")
            result.Add(new("Waiting","Chapter preparation","Expansion is deferred. The saved plan remains usable."));
        if (coverage=="At capacity" || storage?.PlanBytes>=StoredChapterPlan.MaximumBytes*9/10)
            result.Add(new("Notice","Working edition","The plan has reached a preparation limit or is near its storage ceiling."));
        if (activity.Forecast is {Reused:var hit,Discarded:var wasted} && hit+wasted>=8 && wasted>=4*hit)
            result.Add(new("Notice","Preparation","Few speculative drafts were used. The scheduler is limiting new work."));
        foreach (var gate in health.Where(g=>g.ReaderEnabled && g.Supported && g.AuthorAllowed &&
            (g.Status=="Degraded" || g.Status=="Unavailable" && g.Name!="Durable local reviews")))
            result.Add(new("Review",gate.Name,gate.Detail));
        return result.Take(16).ToArray();
    }
}
