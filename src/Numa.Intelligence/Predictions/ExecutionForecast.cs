using Numa.Web.Services;

namespace Numa.Intelligence;

internal sealed record ExecutorForecast(int? QueueMs,int? StartupMs,double? VramPressure,double? FailureRisk,
    double? RevisionRisk,double? ExpectedJobs,int? Tokens)
{
    internal int? DurationMs { get; init; }
    internal double? Quality { get; init; }
}

internal static class PredictionTime
{
    internal static float Normalize(double ms)=>(float)Math.Clamp(ms/180000,0,1);
    internal static int Milliseconds(double value)=>Math.Clamp((int)Math.Round(value*180000),100,180000);
}

internal sealed partial class AiExecutor
{
    // Bounded timing averages only, partitioned by route and work type.
    // These are updated under the existing job lock. No prompts or model
    // names are written to the offline training examples.
    private readonly record struct TimingKey(string Agent,string Task,string Model);
    private const int TokenScale=32768,ChainLimit=16,HistoryLimit=256;
    private static readonly PredictionTask[] ExecutionTasks=[PredictionTask.RequestDuration,PredictionTask.QueueWait,
        PredictionTask.TokenDemand, PredictionTask.StartupOverhead,PredictionTask.VramPressure,
        PredictionTask.AgentWorkload,PredictionTask.ProviderFailure,PredictionTask.ModelQuality,
        PredictionTask.DraftRevision];
    private static bool TracksExecution(PredictionEngine engine)=>ExecutionTasks.Any(engine.Enabled);
    private readonly Dictionary<TimingKey,Series> timings=[];
    private readonly Dictionary<Guid,(RequestEstimate Estimate,PredictionEngine Engine)> pendingVerdicts=[];
    private sealed class Series
    {
        internal readonly Dictionary<PredictionTask,Trend> Values=[];
        internal readonly Dictionary<RouteContext,Arm> Arms=[];
        internal Trend Get(PredictionTask task,double initial)=>Values.GetValueOrDefault(task,new(initial,initial,0));
        internal void Add(PredictionTask task,double value)
        {
            var old=Get(task,value);
            Values[task]=new(.8*old.Mean+.2*value,.5*old.Fast+.5*value,Math.Min(10000,old.Count+1));
        }
    }
    private readonly record struct Trend(double Mean,double Fast,int Count);
    private sealed record Observation(float[] Inputs,double Prior);
    private sealed record RequestEstimate(TimingKey Key,Dictionary<PredictionTask,Observation> Signals)
    {
        internal TimingKey? Aggregate { get; init; }
        internal RouteContext? Context { get; init; }
        internal double? Score(PredictionEngine engine,PredictionTask task)=>
            Signals.TryGetValue(task,out var input) ? engine.Predict(task,input.Inputs) : null;

        internal ExecutorForecast Predict(PredictionEngine engine)
        {
            double? Value(PredictionTask task)=>Score(engine,task);
            int? Scale(PredictionTask task,int scale)=>Value(task) is {} v ? (int)Math.Round(v*scale) : null;
            return new(Scale(PredictionTask.QueueWait,180000),Scale(PredictionTask.StartupOverhead,180000),
                Value(PredictionTask.VramPressure),Value(PredictionTask.ProviderFailure),
                Value(PredictionTask.DraftRevision),Value(PredictionTask.AgentWorkload)*ChainLimit,
                Scale(PredictionTask.TokenDemand,TokenScale))
            {
                DurationMs=Value(PredictionTask.RequestDuration) is {} d ? PredictionTime.Milliseconds(d) : null,
                Quality=Value(PredictionTask.ModelQuality)
            };
        }
    }

    private PreparationResources? SampleResources(DateTimeOffset now) =>
        sampleResources?.Invoke() is {} sample && sample.Fresh(now) ? sample : null;

    // Frozen at admission. Queue wait, completion, resource consumption and
    // subsequent review results never enter their own predictors.
    private RequestEstimate EstimateRequest(AiRequest request,int occupied,int? vram)
    {
        var key=new TimingKey(request.Agent,request.Task,request.Model);
        var series=timings.GetValueOrDefault(key);
        Trend Prior(PredictionTask task,double fallback)=>series?.Get(task,fallback) ?? new(fallback,fallback,0);
        var signals=new Dictionary<PredictionTask,Observation>();
        var runtime=Prior(PredictionTask.RequestDuration,PredictionTime.Normalize(request.Local?8500:4000));
        float load=Math.Clamp(occupied,0,16)/16f, maximum=Math.Clamp(request.MaxTokens,0,4096)/4096f;
        bool prose=request.Agent=="Prose writer";
        // The last quality feature distinguishes the independent evidence
        // contract. The original draft approval signal retains its value.
        float evidence=(request.Agent,request.Task) switch
        {
            ("Memory","Find connection")=>.25f,
            ("Narrative reviewer","Check consistency")=>.5f,
            ("Reader interpreter","Match action" or "Interpret request")=>.75f,
            ("Prose writer",_)=>1f,
            _=>0f
        };
        signals[PredictionTask.RequestDuration]=new([(float)runtime.Mean,load,request.Local?1:0,
            request.LocalWriter?1:0,(int)request.Priority/4f,prose?1:0,
            request.Agent=="Narrative reviewer"?1:0,maximum],runtime.Mean);
        void Set(PredictionTask task,double baseline)
        {
            var prior=Prior(task,baseline);
            signals[task]=new([(float)prior.Mean,(float)prior.Fast,Math.Min(32,prior.Count)/32f,
                (float)runtime.Mean,load,request.Local?1:0,(int)request.Priority/4f,
                request.DependsOn!=null?1:0,maximum,task==PredictionTask.VramPressure
                    ? Math.Clamp(vram??0,0,32768)/32768f : task==PredictionTask.ModelQuality ? evidence : prose?1:0],prior.Mean);
        }
        Set(PredictionTask.QueueWait,0);
        Set(PredictionTask.ProviderFailure,0);
        Set(PredictionTask.TokenDemand,maximum*4096/TokenScale);
        Set(PredictionTask.AgentWorkload,1d/ChainLimit);
        if (request.LocalWriter) Set(PredictionTask.StartupOverhead,PredictionTime.Normalize(3500));
        if (request.Local && vram>0) Set(PredictionTask.VramPressure,0);
        if (evidence>0) Set(PredictionTask.ModelQuality,.75);
        if (prose) Set(PredictionTask.DraftRevision,.25);
        return new(key,signals) { Context=!request.Local && evidence>0 ? RouteContext.For(request) : null };
    }

    // Choose before dispatch. The ordinary executor receipt trains the selected
    // route, so the same classification never needs a second inference.
    internal bool UseClassifier(string agent,string task,string reader,string candidate,int maxTokens,PredictionEngine engine)
    {
        var sample=SampleResources(clock.GetUtcNow());
        if (sample?.CpuPercent>=85 || sample?.RamAvailableBytes is >=0 and <4_000_000_000L) return false;
        var priority=agent=="Memory" ? ReadingPriority.Continuity : ReadingPriority.Committed;
        RequestEstimate cpu,gpu;
        lock (gate)
        {
            var job=new AiRequest(agent,task,candidate,priority,true) { MaxTokens=maxTokens,Classification=true };
            cpu=EstimateRequest(job,Occupied,null);
            gpu=EstimateRequest(job with {Model=reader,LocalWriter=true,Classification=false},Occupied,sample?.VramFreeMiB);
        }
        var estimate=cpu.Predict(engine);
        if (estimate.FailureRisk>=.5 || estimate.Quality<.5) return false;
        var alternative=gpu.Predict(engine);
        if (estimate.Quality is {} quality && alternative.Quality>quality+.1) return false;
        if (alternative.VramPressure>=.65 || alternative.FailureRisk>=.5 || PreparationDepth>0) return true;
        return estimate.DurationMs is not {} duration || alternative.DurationMs is not {} other ||
            duration+(estimate.QueueMs??0)<=1.25*(other+(alternative.QueueMs??0));
    }

    internal ExecutorForecast PrefetchForecast(string? model,int pending,ModelResidency? residency,int? freeVramMiB)
    {
        var engine=Predictions;
        if (!TracksExecution(engine)) return new(null,null,null,null,null,null,null);
        var request=new AiRequest("Prose writer","Draft prose",ReadingWork.LocalLabel(model),
            ReadingPriority.Speculative,true,LocalWriter:true);
        RequestEstimate estimate;
        lock (gate) estimate=EstimateRequest(request,pending,freeVramMiB);
        var result=estimate.Predict(engine);
        var now=clock.GetUtcNow();
        return residency is {Loaded:false} && residency.Model==model && residency.ObservedAt<=now &&
            now-residency.ObservedAt<=TimeSpan.FromSeconds(30) ? result : result with { StartupMs=null };
    }

    private void Learn(RequestEstimate estimate,PredictionEngine engine,PredictionTask task,double value)
    {
        if (!estimate.Signals.TryGetValue(task,out var obs) || value is not (>=0 and <=1)) return;
        lock (gate)
        {
            void Update(TimingKey key)
            {
                if (!timings.TryGetValue(key,out var series))
                {
                    if (timings.Count>=HistoryLimit) timings.Remove(timings.Keys.First());
                    timings[key]=series=new();
                }
                series.Add(task,value);
            }
            Update(estimate.Key);
            // Future queue admissions know only that routing is automatic.
            // Keep their baseline too, without duplicating any training row.
            if (estimate.Aggregate is {} aggregate) Update(aggregate);
        }
        if (engine.Enabled(task)) engine.Observe(task,obs.Inputs,value,obs.Prior);
    }

    private void RecordRequest(ReadingWork issuer,RequestEstimate original,AiJobSnapshot job,
        AiExecutionUsage.Measurement? usage,RequestEstimate? route)
    {
        var estimate=original.Key.Model==job.Model ? original :
            original with { Key=original.Key with { Model=job.Model },Aggregate=original.Key };
        var engine=issuer.Predictions;
        void Add(PredictionTask task,double value)=>Learn(estimate,engine,task,value);
        var start=job.StartedAt!.Value;
        Add(PredictionTask.QueueWait,PredictionTime.Normalize((start-job.QueuedAt).TotalMilliseconds));
        issuer.CountJob(count=>Add(PredictionTask.AgentWorkload,Math.Min(count,ChainLimit)/(double)ChainLimit));
        if (job.ProviderFailed || job.Status==AiJobStatus.Completed)
        {
            Add(PredictionTask.ProviderFailure,job.ProviderFailed?1:0);
            ObserveRoute(estimate,job);
        }
        if (job.Status==AiJobStatus.Completed && estimate.Signals.ContainsKey(PredictionTask.ModelQuality) &&
            (!job.ProviderFailed || job.Agent=="Narrative reviewer"))
        {
            var review=route==null ? estimate : route with {Aggregate=estimate.Aggregate};
            lock (gate) if (outcomes.ContainsKey(job.Id) || assessments.ContainsKey(job.Id))
                pendingVerdicts[job.Id]=(review,engine);
        }
        if (job.Status!=AiJobStatus.Completed || job.ProviderFailed) return;
        double elapsed=(job.FinishedAt!.Value-start).TotalMilliseconds;
        if (elapsed is >0 and <=180000) Add(PredictionTask.RequestDuration,PredictionTime.Normalize(elapsed));
        if (job.InputTokens is >=0 and {} input && job.OutputTokens is >=0 and {} output)
            Add(PredictionTask.TokenDemand,Math.Min(1,((double)input+output)/TokenScale));
        if (usage?.StartupMs is {} startup) Add(PredictionTask.StartupOverhead,PredictionTime.Normalize(startup));
        // Host-wide free VRAM change is a pressure proxy. Never impute peak
        // allocation or zero usage from stale or missing device samples.
        if (job.VramPressure is {} pressure) Add(PredictionTask.VramPressure,pressure);
    }

    private void RemoveOutcome(Guid id)
    {
        outcomes.Remove(id);
        assessments.Remove(id);
        revisions.Remove(id);
        pendingVerdicts.Remove(id);
    }
}
