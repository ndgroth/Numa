namespace Numa.Intelligence;

public sealed record AgentReuse(string Agent,int Hits,int Misses);
public sealed record PreparationPerformance(int Reused,int Discarded,long OverlappedMs,long UnusedMs,
    int? RemainingMs,string? Recommendation,IReadOnlyList<AgentReuse> Cache)
{
    public static PreparationPerformance Empty { get; }=new(0,0,0,0,null,null,[]);
    public int Decisions { get; init; }
    public int Ready { get; init; }
    public int Partial { get; init; }
    public int Abandoned { get; init; }
    public int Rejected { get; init; }
    public int Unattempted { get; init; }
    public int Failed { get; init; }
    public long EstimatedSavedMs { get; init; }
    public long? WaitP95Ms { get; init; }
}

internal sealed partial class AiExecutor
{
    private readonly Queue<(Audience Scope,DateTimeOffset At,string Agent,bool Hit)> cacheEvents=[];
    private sealed record DecisionSample(Audience Scope,DateTimeOffset At,bool Ready,bool Partial,
        int Abandoned,int Rejected,int Unattempted,int Failed,long Lead,long Wait);
    private readonly Queue<DecisionSample> decisions=[];

    internal void RecordDecision(ReadingPreparation.Selection selection,bool reused,long wait)
    {
        var pos=selection.Position;
        var ready=selection.Approved.Contains(selection.Action);
        lock (gate)
        {
            decisions.Enqueue(new(new(pos.Owner,pos.Reading,pos.Digest),clock.GetUtcNow(),ready && reused,
                !ready && reused,selection.Approved.Length-(ready && reused?1:0)+(selection.RunningSibling?1:0),
                selection.Declined,selection.NotStarted,selection.Failed,ready && reused ? selection.CompletedLeadMs : 0,wait));
            while (decisions.Count>RecentLimit) decisions.Dequeue();
        }
    }

    internal void RecordCache(ReadingJob job,AgentRole agent,bool hit)
    {
        lock (gate)
        {
            cacheEvents.Enqueue((new(job.Owner,job.ReadingId,job.EditionDigest),clock.GetUtcNow(),AgentNames.Display(agent),hit));
            while (cacheEvents.Count>RecentLimit) cacheEvents.Dequeue();
        }
    }

    internal PreparationPerformance Efficiency(string owner,Guid reading,string digest)
    {
        var scope=new Audience(owner,reading,digest);
        var now=clock.GetUtcNow();
        AiJobSnapshot[] jobs;
        AgentReuse[] reuse;
        Dictionary<Guid,DraftOutcome> verdicts;
        DecisionSample[] choices;
        lock (gate)
        {
            choices=decisions.Where(s=>s.Scope==scope && now-s.At<=TimeSpan.FromMinutes(30)).TakeLast(64).ToArray();
            jobs=Snapshot(owner,reading,digest).ToArray();
            verdicts=jobs.ToDictionary(j=>j.Id,j=>outcomes.GetValueOrDefault(j.Id));
            reuse=cacheEvents.Reverse().Where(e=>e.Scope==scope && now-e.At<=TimeSpan.FromMinutes(30))
                .Take(128).GroupBy(e=>e.Agent).Select(g=>new AgentReuse(g.Key,g.Count(e=>e.Hit),g.Count(e=>!e.Hit))).ToArray();
        }
        var finished=jobs.Where(j=>j.StartedAt<j.FinishedAt && j.Status==AiJobStatus.Completed).ToArray();
        var prepared=jobs.Where(j=>j.WasPrepared && j.StartedAt<j.FinishedAt).ToArray();
        var used=prepared.Where(j=>verdicts[j.Id]==DraftOutcome.Reused).ToArray();
        var unused=prepared.Where(j=>verdicts[j.Id] is DraftOutcome.Discarded or DraftOutcome.Rejected ||
            j.Status is AiJobStatus.Cancelled or AiJobStatus.Failed).ToArray();
        static long Milliseconds(AiJobSnapshot job,DateTimeOffset? until=null) =>
            (long)Math.Clamp(((until ?? job.FinishedAt)!.Value-job.StartedAt!.Value).TotalMilliseconds,0,3600000);
        int? remaining=null;
        if (jobs.FirstOrDefault(j=>j.Status==AiJobStatus.Running && j.StartedAt!=null) is { } running)
        {
            var samples=finished.Where(j=>j.Model==running.Model && j.Agent==running.Agent && j.Task==running.Task)
                .Select(j=>Milliseconds(j)).Order().ToArray();
            if (running.PredictedMs is {} expected)
                remaining=(int)Math.Max(0,expected-Milliseconds(running,now));
            else if (samples.Length>=3)
                remaining=(int)Math.Max(0,samples[(int)Math.Ceiling(samples.Length*.75)-1]-Milliseconds(running,now));
        }
        var best=Performance(jobs).SelectMany(m=>m.Tasks.Where(t=>t.Recommended)
            .Select(t=>(m.Model,t.Task))).FirstOrDefault();
        string? guidance=best.Model==null ? null :
            $"Compare {best.Model} first for {best.Task} based on recent approvals, cost and latency.";
        return new(used.Length,unused.Length,
            used.Sum(j=>Milliseconds(j,j.SelectedAt)),unused.Sum(j=>Milliseconds(j)),remaining,guidance,reuse)
        {
            Decisions=choices.Length,Ready=choices.Count(c=>c.Ready),Partial=choices.Count(c=>c.Partial),
            Abandoned=choices.Sum(c=>c.Abandoned),Rejected=choices.Sum(c=>c.Rejected),
            Unattempted=choices.Sum(c=>c.Unattempted),
            Failed=choices.Sum(c=>c.Failed),EstimatedSavedMs=choices.Sum(c=>c.Lead),
            WaitP95Ms=choices.Length==0?null:choices.Select(c=>c.Wait).Order().ElementAt((int)Math.Ceiling(.95*choices.Length)-1)
        };
    }
}
