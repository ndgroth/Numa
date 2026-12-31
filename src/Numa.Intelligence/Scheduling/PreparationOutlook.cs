namespace Numa.Intelligence;

// Browser-supplied durations are estimates, never authorizations. No location,
// article text or absolute wall-clock time is needed.
public sealed record PreparationWindow(int? WordsPerMinute,int ScreenMs,int ElapsedMs,
    int? SessionRemainingMs,double? StopProbability,bool Lingering,bool MeasureDecision,int? AudioMs,int Pictures)
{
    internal bool Valid=>WordsPerMinute is null or >=65 and <=600 &&
        ScreenMs is >=0 and <=120000 && ElapsedMs is >=0 and <=120000 &&
        SessionRemainingMs is null or >=0 and <=14400000 && StopProbability is null or >=0 and <=1 &&
        AudioMs is null or >=0 and <=120000 && Pictures is >=0 and <=2;
}

public sealed record PreparationOutlook(int? WordsPerMinute,int? DecisionMs,int? SessionRemainingMs,
    double? StopProbability,bool Anomaly,bool TimeSeries,int NextChoices,int? AudioMs,int Pictures);

public readonly record struct SeriesEstimate(int? NextMs,bool Spike);
public delegate SeriesEstimate ReadingSeriesForecast(float[] milliseconds);

// Only opaque keys and a transition flag survive the simulation. These
// never go into the training window, the UI or a provider request.
internal sealed record NextDecision(string Digest,int Revision,string Scene,string[] Visible,
    string Preferred,bool ChapterChange);

internal sealed partial class PredictiveScheduler
{
    // All access is under the scheduler gate, except for fitting a copy.
    private sealed class Trend
    {
        private readonly Queue<float> samples=new();
        internal long Sequence { get; private set; }
        internal long Fitted { get; set; }
        internal DateTimeOffset Updated { get; private set; }
        internal SeriesEstimate Projection { get; set; }
        internal bool Due(DateTimeOffset now)=>samples.Count>=24 && Sequence-Fitted>=4 &&
            now-Updated<TimeSpan.FromMinutes(30);
        internal SeriesEstimate Recent(DateTimeOffset now)=>Sequence-Fitted<8 &&
            now-Updated<TimeSpan.FromMinutes(10) ? Projection : default;
        internal float[] Snapshot()=>samples.ToArray();

        internal void Add(float ms,DateTimeOffset now)
        {
            if (now-Updated>TimeSpan.FromMinutes(30))
            {
                samples.Clear();
                Projection=default;
            }
            if (samples.Count==64) samples.Dequeue();
            samples.Enqueue(ms);
            Sequence++;
            Updated=now;
        }

        internal int? Typical(DateTimeOffset now)
        {
            if (samples.Count<4 || now-Updated>TimeSpan.FromMinutes(30)) return null;
            var middle=(int)samples.Order().ElementAt((samples.Count-1)/2);
            var expected=Recent(now).NextMs;
            return Math.Clamp(expected==null ? middle : (3*middle+expected.Value)/4,0,20000);
        }
    }

    private readonly Dictionary<(string Owner,Guid Reading),Trend> deliberation=[];
    private readonly Dictionary<(string Owner,Guid Reading),(NextDecision Next,DateTimeOffset At)> forward=[];

    internal void RememberNext(string owner,Guid reading,NextDecision next)
    {
        lock (gate)
            if (decisions.ContainsKey((owner,reading)))
                forward[(owner,reading)]=(next,clock.GetUtcNow());
    }

    internal NextDecision? PlannedNext(string owner,Guid reading,string digest,int revision,string scene,string[] visible)
    {
        lock (gate)
        {
            if (!forward.TryGetValue((owner,reading),out var prior)) return null;
            var next=prior.Next;
            if (next.Digest!=digest || next.Revision!=revision || next.Scene!=scene ||
                clock.GetUtcNow()-prior.At>TimeSpan.FromMinutes(2) || !next.Visible.SequenceEqual(visible)) return null;
            return next;
        }
    }

    internal void Decided(string owner,Guid reading,int ms)
    {
        if (ms is <0 or >120000) return;
        lock (gate)
        {
            var key=(owner,reading);
            if (!decisions.ContainsKey(key)) return;
            if (!deliberation.TryGetValue(key,out var trend)) deliberation.Add(key,trend=new());
            trend.Add(ms,clock.GetUtcNow());
        }
    }

    internal void RefineSeries(ReadingSeriesForecast forecast,CancellationToken token)
    {
        (Trend Source,long Through,float[] History)[] pending;
        lock (gate)
        {
            var now=clock.GetUtcNow();
            pending=models.Values.Select(m=>m.Duration).Concat(deliberation.Values)
                .Where(t=>t.Due(now)).OrderByDescending(t=>t.Sequence-t.Fitted).Take(4)
                .Select(t=>(t,t.Sequence,t.Snapshot())).ToArray();
        }
        foreach (var (source,through,history) in pending)
        {
            token.ThrowIfCancellationRequested();
            var value=forecast(history);
            token.ThrowIfCancellationRequested();
            lock (gate)
            {
                if (through<=source.Fitted) continue;
                source.Projection=value;
                source.Fitted=through;
            }
        }
    }

    internal void NextChoices(string owner,Guid reading,PreparationEstimate original,int count)
    {
        lock (gate)
        {
            var key=(owner,reading);
            if (decisions.TryGetValue(key,out var current) && ReferenceEquals(original,current) &&
                current.Outlook is {} outlook)
                decisions[key]=current with {Outlook=outlook with {NextChoices=count}};
        }
    }
}
