using Numa.Web.Services;

namespace Numa.Intelligence;

public sealed record PreparationEstimate(int AvailableMs,int ExpectedMs,int QueueDepth,int Choices,
    bool OnBattery,bool RecentlyUsed,string Reason)
{
    public int Reused { get; init; }
    public int Discarded { get; init; }
    public ModelResidency? Residency { get; init; }
    public int StartupMs { get; init; }
    public int UsefulWindowMs { get; init; }
    public int QueueMs { get; init; }
    public double? ForecastJobs { get; init; }
    public int? ForecastTokens { get; init; }
    public PreparationOutlook? Outlook { get; init; }
    internal ExecutorForecast? Execution { get; init; }
    internal NextDecision? Continuation { get; init; }
    internal float[]? DraftFeatures { get; init; }
    internal float[]? PressureFeatures { get; init; }
    internal DateTimeOffset ResourceTime { get; init; }
    internal bool UnderPressure { get; init; }
}

// Model timings contain no reading data. Keep a bounded, per-host moving
// estimate of a whole draft including its review. Never switch models here.
internal sealed partial class PredictiveScheduler(TimeProvider clock)
{
    private sealed record Estimate(double Mean,double Deviation,DateTimeOffset At,Trend Duration);
    private readonly Lock gate=new();
    private readonly Dictionary<string,Estimate> models=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Owner,Guid Reading),PreparationEstimate> decisions=[];
    private string? lastModel;
    private static string Key(string? model)=>string.IsNullOrEmpty(model) ? "local" : model;

    internal void Measured(string? model,double elapsedMs,PreparationEstimate? forecast=null,PredictionEngine? predictions=null)
    {
        if (!double.IsFinite(elapsedMs) || elapsedMs<100 || elapsedMs>180000) return;
        var key=Key(model);
        lock (gate)
        {
            if (models.Count>=32 && !models.ContainsKey(key)) models.Remove(models.MinBy(p=>p.Value.At).Key);
            var prior=models.GetValueOrDefault(key);
            var mean=prior==null ? elapsedMs : .75*prior.Mean+.25*elapsedMs;
            var deviation=prior==null ? 0 : .75*prior.Deviation+.25*Math.Abs(elapsedMs-prior.Mean);
            var trend=prior?.Duration??new();
            var now=clock.GetUtcNow();
            trend.Add((float)elapsedMs,now);
            models[key]=new(mean,deviation,now,trend);
            lastModel=key;
        }
        if (forecast?.DraftFeatures is {} features)
            predictions?.Observe(PredictionTask.DraftDuration,features,PredictionTime.Normalize(elapsedMs),features[0]);
    }

    internal PreparationEstimate Forecast(string owner,Guid reading,string? model,int availableMs,
        int limit,bool battery,int pending,double? cpu,long? ramBytes,int? freeVramMiB,bool likelyTransition,
        DraftUse use=default,ModelResidency? residency=null,PredictionEngine? predictions=null,
        DateTimeOffset? resourceTime=null,ExecutorForecast? execution=null,PreparationWindow? screen=null,
        NextDecision? continuation=null)
    {
        var key=Key(model);
        lock (gate)
        {
            var sample=models.GetValueOrDefault(key);
            var now=clock.GetUtcNow();
            if (residency!=null && (residency.Model!=model || residency.ObservedAt>now ||
                now-residency.ObservedAt>TimeSpan.FromSeconds(30))) residency=null;
            var warm=residency?.Loaded ?? (lastModel==key && sample!=null && now-sample.At<TimeSpan.FromMinutes(5));
            int expected=Math.Clamp((int)Math.Ceiling(sample==null ? 17000 : sample.Mean+sample.Deviation),1000,120000);
            int available=Math.Clamp(availableMs,0,120000);
            int cap=Math.Clamp(limit,0,battery ? 1 : 4);
            if (screen is not {Valid:true}) screen=null;
            var taskTrend=sample?.Duration.Recent(now)??default;
            var decisionsTrend=screen==null ? null : deliberation.GetValueOrDefault((owner,reading));
            var decisionMs=decisionsTrend?.Typical(now);
            var decisionTrend=decisionsTrend?.Recent(now)??default;
            bool anomaly=taskTrend.Spike || decisionTrend.Spike;
            var outlook=new PreparationOutlook(screen?.WordsPerMinute,decisionMs,screen?.SessionRemainingMs,
                screen?.StopProbability,anomaly,taskTrend.NextMs!=null || decisionTrend.NextMs!=null,
                0,screen?.AudioMs,screen?.Pictures??0);
            if (screen is {} seen)
            {
                // Only shorten the time authorized by this page. In particular
                // the idle extension is not a promise of two full minutes.
                if (seen.Lingering && decisionMs is int pause)
                    available=Math.Min(available,Math.Max(0,seen.ScreenMs+pause-seen.ElapsedMs));
                if (seen.SessionRemainingMs is int remaining) available=Math.Min(available,remaining);
            }
            float[]? draft=null;
            if (predictions?.Enabled(PredictionTask.DraftDuration)==true)
            {
                draft=[PredictionTime.Normalize(expected),PredictionTime.Normalize(sample?.Deviation??0),
                    warm?1:0,Math.Clamp(pending,0,8)/8f,battery?1:0,likelyTransition?1:0];
                // Limit the adjustment on unseen hardware. The existing battery,
                // residency and admission checks below always have the last word.
                if (predictions.Predict(PredictionTask.DraftDuration,draft) is {} duration)
                    expected=Math.Clamp(PredictionTime.Milliseconds(duration),Math.Max(1000,expected/2),
                        Math.Min(120000,expected*2));
            }
            if (taskTrend.NextMs is int next)
                expected=Math.Clamp((3*expected+next)/4,Math.Max(1000,expected/2),Math.Min(120000,expected*2));
            // Reserve capacity for a probable transition and any jobs ahead.
            int startup=warm ? 0 : Math.Clamp((residency?.ColdStartMs ?? 3500)-
                (residency?.WarmStartMs ?? 0),0,120000);
            if (!warm && execution?.StartupMs is {} load)
                startup=Math.Clamp(load,Math.Min(500,startup),Math.Min(120000,Math.Max(3500,startup*2)));
            int queued=expected*Math.Clamp(pending,0,8);
            if (execution?.QueueMs is {} delay)
                queued=Math.Clamp(delay,queued/4,Math.Max(queued*2,5000));
            int window=Math.Max(0,available-startup-200-queued);
            int reserve=likelyTransition ? expected/3 : expected/6;
            // A partial draft can still shorten a wait. Don't start a cold
            // model for a page flip or evict a busy model for optional work.
            int minimum=Math.Clamp(expected/6,500,3500);
            int slots=window<minimum ? 0 : Math.Clamp((window-reserve)/expected,1,4);
            // A whole-draft mean cannot rule out fitting two short options.
            if (slots>0 && predictions?.Qualified(PredictionTask.ChoiceDuration)==true)
                slots=Numa.Core.StoryEngine.MaximumSuggestions;
            string reason=warm ? "Recent model timings" : "Allow for model loading";
            if (execution?.VramPressure>=.65 || execution?.FailureRisk>=.5 || execution?.ExpectedJobs>=8)
            {
                cap=Math.Min(cap,1);
                reason="High expected model load";
            }
            if (pending>0) reason="Other requests waiting";
            if (use.Limit<cap)
            {
                cap=use.Limit;
                reason="Few prepared drafts used";
            }
            var resources=new PreparationResources(now,cpu,ramBytes,freeVramMiB);
            float[]? pressure=null;
            var measuredAt=resourceTime??now;
            if (predictions?.Enabled(PredictionTask.ResourcePressure)==true &&
                measuredAt<=now && now-measuredAt<=TimeSpan.FromSeconds(30) &&
                cpu is >=0 and <=100 && ramBytes is >=0)
            {
                // Use a subsequent distinct device observation, never the input
                // reading itself, as ground truth for near-term pressure.
                if (decisions.GetValueOrDefault((owner,reading)) is {PressureFeatures:{} previous} last &&
                    measuredAt>last.ResourceTime && measuredAt-last.ResourceTime<=TimeSpan.FromMinutes(2))
                    predictions.Observe(PredictionTask.ResourcePressure,previous,resources.Limit(warm)?1:0,
                        last.UnderPressure?1:0);
                pressure=resources.PressureFeatures(warm,pending,battery);
                if ((predictions.Predict(PredictionTask.ResourcePressure,pressure) ?? ColdStartPressure.Predict(pressure))>=.65)
                {
                    cap=Math.Min(cap,1);
                    reason="Expected resource pressure";
                }
            }
            if (resources.Limit(warm))
            {
                cap=Math.Min(cap,1);
                reason="Limited device capacity";
            }
            if (battery) reason="Running on battery";
            if (screen?.StopProbability>=.5 || anomaly)
            {
                cap=Math.Min(cap,1);
                reason=anomaly ? "Unusual recent timing" : "Session likely to pause";
            }
            if (screen?.StopProbability>=.8 && !warm)
            {
                cap=0;
                reason="Avoid loading near a likely pause";
            }
            if (slots==0) reason="Too little reading time for useful work";
            if (residency?.Loaded==false && (pending>0 || battery || resources.LowMemory || resources.LowVram))
            {
                cap=0;
                reason="Avoid loading a model under pressure";
            }
            if (available==0 || pending>=8 || resources.Hold)
            {
                cap=0;
                reason="Hold optional work";
            }
            if (decisions.Count>=512 && !decisions.ContainsKey((owner,reading)))
            {
                var evicted=decisions.Keys.First();
                decisions.Remove(evicted);
                deliberation.Remove(evicted);
                forward.Remove(evicted);
            }
            return decisions[(owner,reading)]=new(available,expected,pending,Math.Min(cap,slots),battery,warm,reason)
                { Reused=use.Reused,Discarded=use.Discarded,Residency=residency,
                    StartupMs=startup,UsefulWindowMs=window,DraftFeatures=draft,PressureFeatures=pressure,QueueMs=queued,
                    ForecastJobs=execution?.ExpectedJobs,ForecastTokens=execution?.Tokens,Execution=execution,Outlook=outlook,
                    Continuation=continuation,
                    ResourceTime=measuredAt,UnderPressure=resources.Limit(warm) };
        }
    }

    internal PreparationEstimate? Last(string owner,Guid reading)
    {
        lock (gate) return decisions.GetValueOrDefault((owner,reading));
    }

    internal void Forget(string owner,Guid reading)
    {
        lock (gate)
        {
            decisions.Remove((owner,reading));
            deliberation.Remove((owner,reading));
            forward.Remove((owner,reading));
        }
    }
}
