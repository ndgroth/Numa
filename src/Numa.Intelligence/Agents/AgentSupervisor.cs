using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Numa.Intelligence;

public enum AgentState { Healthy, Busy, Degraded, Unresponsive, Recovering, Unavailable }

public sealed record AgentHealth(string Agent,AgentState State,DateTimeOffset Heartbeat,int Active,int Completed,
    int Failed,int Retries,int Recovered,int? MeanRecoveryMs,int? MeanLatencyMs,int TimeoutMs,
    double? FailureProbability,double? RetryProbability,int? ExpectedRecoveryMs,double? MemoryPressure,
    double? CpuPercent,long? WorkingSetBytes,bool Reassign,IReadOnlyList<string> Dependencies)
{
    public int? ExpectedLatencyMs { get; init; }
    public double? TransferRisk { get; init; }
    public double? PressureRisk { get; init; }
    public int Progress { get; init; }
}

internal readonly record struct AgentResources(DateTimeOffset When,double? Cpu,long? WorkingSet,double? Pressure);

internal sealed record AgentEstimate(int TimeoutMs,double? Failure,double? Retry,int? RecoveryMs,
    int? LatencyMs,double? PressureRisk,double? TransferRisk)
{
    internal static AgentEstimate Default(bool isolated)=>new(isolated ? 30000 : 180000,null,null,null,null,null,null);
}

// A ticket belongs to one dispatch, including one possible retry. Only the
// estimate and numeric counters survive delivery, never its execution scope.
internal sealed record AgentTicket(Guid Id,long Sequence,AgentEstimate Estimate,PredictionEngine Engine,
    float[] Inputs,AgentResources Resources,bool AfterFault,bool Sample);

// The operating system reports a process, not a thread or a role. Sample it
// at most once per second across all active readings of this host.
internal sealed class AgentSupervisor(TimeProvider clock)
{
    private readonly Lock gate=new();
    private AgentResources latest;
    private TimeSpan? previousCpu;
    private long timestamp;

    internal AgentResources Resources()
    {
        lock (gate)
        {
            var now=clock.GetUtcNow();
            if (latest.When!=default && now>=latest.When && now-latest.When<TimeSpan.FromSeconds(1)) return latest;
            double? cpu=null;
            long? memory=null;
            double? pressure=null;
            try
            {
                using var process=Process.GetCurrentProcess();
                var total=process.TotalProcessorTime;
                var stamp=clock.GetTimestamp();
                if (previousCpu is {} previous && clock.GetElapsedTime(timestamp,stamp).TotalSeconds is >0 and var wall)
                    cpu=Math.Clamp((total-previous).TotalSeconds/(wall*Environment.ProcessorCount)*100,0,100);
                previousCpu=total;
                timestamp=stamp;
                memory=process.WorkingSet64;
                var info=GC.GetGCMemoryInfo();
                if (info.TotalAvailableMemoryBytes>0)
                    pressure=Math.Clamp(Math.Max(info.MemoryLoadBytes,memory.Value)/(double)info.TotalAvailableMemoryBytes,0,1);
            }
            catch (Exception ex) when (ex is ExternalException or InvalidOperationException or NotSupportedException or IOException)
            {
                // Missing optional instrumentation never makes the recipient unavailable.
            }
            return latest=new(now,cpu,memory,pressure);
        }
    }

    private static double Ms(DateTimeOffset end,DateTimeOffset start)=>Math.Clamp((end-start).TotalMilliseconds,0,180000);
    private static float Scale(double ms)=>(float)(Math.Log(1+ms)/Math.Log(180001));
    private static int Duration(double value)=>(int)Math.Round(Math.Exp(value*Math.Log(180001))-1);
    private static bool Answered(AgentExchange e)=>e.Status is AgentExchangeStatus.Answered or AgentExchangeStatus.Delivered;
    private static bool Outcome(AgentExchange e)=>Answered(e) || e.Status==AgentExchangeStatus.Failed;
    private static int? Average(IEnumerable<double> values)=>values.Cast<double?>().Average() is {} avg ? (int)Math.Round(avg) : null;

    internal static AgentTicket Plan(Guid id,long sequence,AgentRole recipient,AgentExchange item,bool isolated,
        bool model,int active,bool dependencyFailed,AgentExchange[] history,AgentResources resources,PredictionEngine engine,bool sample)
    {
        var recent=history.Where(e=>Outcome(e) && e.Topic==item.Topic).OrderByDescending(e=>e.StartedAt).Take(16).ToArray();
        var retries=recent.Where(e=>e.Attempts>1).ToArray();
        var latency=Average(recent.Select(e=>Ms(e.FirstFailure??e.FinishedAt!.Value,e.StartedAt)));
        var recovery=Average(retries.Where(e=>Answered(e) && e.FirstFailure!=null)
            .Select(e=>Ms(e.FinishedAt!.Value,e.FirstFailure!.Value)));
        var failures=recent.Count(e=>e.Status==AgentExchangeStatus.Failed || e.Attempts>1);
        double failure=failures/(double)Math.Max(1,recent.Length);
        double retry=(1d+retries.Count(Answered))/(retries.Length+2);
        bool afterFault=recent.FirstOrDefault()?.Status==AgentExchangeStatus.Failed;
        float[] inputs=[Math.Min(1,(int)recipient/64f),model?1:0,item.Kind==AgentExchangeKind.Notification?1:0,
            item.ParentId!=null?1:0,recent.Length/16f,(float)failure,Scale(latency??0),(float)retry,
            Math.Min(active/8f,1),dependencyFailed?1:0,(float)(resources.Cpu??0)/100,(float)(resources.Pressure??0)];
        double? Ask(PredictionTask task)=>engine.Predict(task,inputs);
        int? Time(PredictionTask task,int? baseline)=>Ask(task) is {} score ? Duration(score) : baseline;
        int? expected=Time(PredictionTask.AgentLatency,latency);
        // Only approved read-only probes may use an earlier deadline. Model
        // calls and writers keep the full existing conversation time limit.
        int timeout=isolated && (recent.Length>=4 || engine.Qualified(PredictionTask.AgentLatency)) && expected!=null
            ? Math.Clamp(expected.Value*4+1000,5000,60000) : AgentEstimate.Default(isolated).TimeoutMs;
        var forecast=new AgentEstimate(timeout,Ask(PredictionTask.AgentFailure)??(recent.Length>0?failure:null),
            Ask(PredictionTask.AgentRetrySuccess)??(retries.Length>0?retry:null),
            Time(PredictionTask.AgentRecoveryTime,recovery),expected,
            Ask(PredictionTask.AgentMemoryPressure),Ask(PredictionTask.AgentTransferRisk));
        return new(id,sequence,forecast,engine,inputs,resources,afterFault,sample);
    }

    internal static void Record(AgentTicket ticket,AgentExchange item,AgentResources end)
    {
        if (!Outcome(item) || item.FinishedAt is not {} finished) return;
        var engine=ticket.Engine;
        if (engine==PredictionEngine.Disabled) return;
        var x=ticket.Inputs;
        bool failed=item.Status==AgentExchangeStatus.Failed;
        // Limit frequent telemetry without selecting samples by their outcome.
        if (ticket.Sample)
        {
            engine.Observe(PredictionTask.AgentFailure,x,failed || item.Attempts>1 ? 1:0,x[5]);
            if (!item.TimedOut)
                engine.Observe(PredictionTask.AgentLatency,x,Scale(Ms(item.FirstFailure??finished,item.StartedAt)),x[6]);
            if (ticket.Resources.Pressure.HasValue && end.Pressure is {} pressure && end.When>ticket.Resources.When &&
                end.When-ticket.Resources.When<=TimeSpan.FromMinutes(3))
                engine.Observe(PredictionTask.AgentMemoryPressure,x,pressure>=.9?1:0,x[11]>=.9?1:0);
        }
        // Failure following a failed delivery is evidence for requesting a
        // new worker, never authorization to move data or restart a process.
        if (ticket.AfterFault)
            engine.Observe(PredictionTask.AgentTransferRisk,x,failed?1:0,x[5]);
        if (item.Attempts<=1) return;
        engine.Observe(PredictionTask.AgentRetrySuccess,x,failed?0:1,x[7]);
        if (!failed && item.FirstFailure is {} first)
            engine.Observe(PredictionTask.AgentRecoveryTime,x,Scale(Ms(finished,first)),x[6]);
    }

    internal static IReadOnlyList<AgentHealth> Describe(IReadOnlyList<AgentExchange> exchanges,
        AgentResources resources,DateTimeOffset now)
    {
        var children=exchanges.Where(e=>e.ParentId.HasValue).ToLookup(e=>e.ParentId!.Value);
        AgentHealth Health(IGrouping<string,AgentExchange> group)
        {
            var rows=group.OrderByDescending(e=>e.Heartbeat).ToArray();
            var active=rows.Where(e=>e.Status==AgentExchangeStatus.Waiting).ToArray();
            var finished=rows.Where(Outcome).ToArray();
            var last=active.FirstOrDefault()??finished.FirstOrDefault()??rows[0];
            var forecast=last.Estimate;
            var recovered=finished.Where(e=>e.Attempts>1 && Answered(e)).ToArray();
            int consecutive=finished.TakeWhile(e=>e.Status==AgentExchangeStatus.Failed).Count();
            bool unresponsive=active.Any(e=>now-e.Heartbeat>=TimeSpan.FromMilliseconds(e.Estimate.TimeoutMs));
            bool delayed=active.Any(e=>now-e.Heartbeat>=TimeSpan.FromMilliseconds(e.Estimate.TimeoutMs*.75));
            var state=unresponsive ? AgentState.Unresponsive :
                active.Any(e=>e.Attempts>1) ? AgentState.Recovering :
                active.Length>0 ? (delayed ? AgentState.Degraded : AgentState.Busy) :
                consecutive>=3 ? AgentState.Unavailable :
                consecutive>0 || forecast.Failure>=.65 || forecast.PressureRisk>=.8 ? AgentState.Degraded : AgentState.Healthy;
            var dependencies=rows.SelectMany(e=>children[e.Id]).OrderByDescending(e=>e.Heartbeat)
                .DistinctBy(e=>e.Recipient).Take(8).Select(e=>$"{e.Recipient} · {e.Status}").ToArray();
            return new(group.Key,state,rows[0].Heartbeat,active.Length,finished.Count(Answered),
                finished.Count(e=>e.Status==AgentExchangeStatus.Failed),rows.Sum(e=>e.Attempts-1),recovered.Length,
                Average(recovered.Where(e=>e.FirstFailure!=null).Select(e=>Ms(e.FinishedAt!.Value,e.FirstFailure!.Value))),
                Average(finished.Select(e=>Ms(e.FinishedAt!.Value,e.StartedAt))),
                forecast.TimeoutMs,forecast.Failure,forecast.Retry,forecast.RecoveryMs,resources.Pressure,
                resources.Cpu,resources.WorkingSet,consecutive>=2 || consecutive>0 && forecast.TransferRisk>=.7,dependencies)
            {
                Progress=last.Progress,ExpectedLatencyMs=forecast.LatencyMs,TransferRisk=forecast.TransferRisk,
                PressureRisk=forecast.PressureRisk
            };
        }
        return exchanges.GroupBy(e=>e.Recipient,StringComparer.Ordinal).Select(Health)
            .OrderByDescending(h=>h.State).ThenByDescending(h=>h.Heartbeat).ToArray();
    }
}
