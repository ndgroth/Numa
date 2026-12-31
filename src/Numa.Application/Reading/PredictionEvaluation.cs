using System.Text.Json;

namespace Numa.Web.Services;

public sealed record LearningChange(DateTimeOffset At,string Action,Guid? Version,int Tasks);
public sealed record LearningTrial(DateTimeOffset At,string Task,string Action,Guid? Candidate,Guid? Parent,
    string Algorithm,int Batches,double? Error,double? Reference)
{
    public Guid? Release { get; init; }
}
public sealed record LearningFeature(string Name,double ErrorIncrease);
public sealed record LearningTask(string Task,string Algorithm,int Samples,int NewSamples,string Status,
    int TestCases,double? Accuracy,double? Confidence,double? Calibration,double? Error,double? Baseline,
    IReadOnlyList<double> ErrorHistory)
{
    public IReadOnlyList<double> AccuracyHistory { get; init; }=[];
    public string? ShadowAlgorithm { get; init; }
    public int Experiments { get; init; }
    public string? Strategy { get; init; }
    public IReadOnlyList<LearningFeature> Features { get; init; }=[];
    public int ShadowSamples { get; init; }
    public bool Inactive { get; init; }
}
public sealed record LearningOverview(Guid? Version,string Status,long Latest,long Evaluated,
    IReadOnlyList<LearningTask> Tasks,IReadOnlyList<LearningChange> Changes,long Dropped)
{
    public LearningHealth? Health { get; init; }
    public IReadOnlyList<LearningTrial> Trials { get; init; }=[];
}

// All positions are database commit positions. Each task sees only observations
// newer than its own last fit or assessment, even when other tasks are very busy.
internal sealed class PredictionEvaluation
{
    internal sealed class Window
    {
        public long FitThrough { get; set; }
        public long MeasuredThrough { get; set; }
        public int Count { get; set; }
        public int Fresh { get; set; }
        public int Alarms { get; set; }
        public long LastObservation { get; set; }
        public PredictionModel? Challenger { get; set; }
        public Guid? Candidate { get; set; }
        public Guid? Parent { get; set; }
        public double[] Errors { get; set; }=[];
        public double[] Accuracies { get; set; }=[];
    }

    public int Version { get; init; }=1;
    public Guid? Active { get; set; }
    public Dictionary<PredictionTask,Window> Windows { get; init; }=[];
    public List<LearningChange> Changes { get; init; }=[];
    public List<LearningTrial> Trials { get; init; }=[];
    private sealed record Observation(long Position,byte[] Bytes,PredictionBatch Batch);
    internal sealed record Decision(byte[] Progress,PredictionPackage? Release,bool Rollback);

    internal static PredictionEvaluation From(StoredPredictions saved,DateTimeOffset now)
    {
        PredictionEvaluation review;
        if (saved.Validation==null) review=new() {Active=saved.Id};
        else
        {
            if (saved.Validation.Length>IPredictionStore.MaxValidationBytes) throw new InvalidDataException("Oversized training state.");
            review=JsonSerializer.Deserialize<PredictionEvaluation>(saved.Validation) ??
                throw new InvalidDataException("Missing training state.");
            if (review.Version!=1 || review.Windows==null || review.Changes==null || review.Changes.Count>16 ||
                review.Trials is not {Count:<=64} || review.Trials.Any(t=>t==null || t.Task is not {Length:>0 and <=64}
                    || t.Algorithm is not {Length:<=96} || t.Action is not {Length:<=120} || t.Batches<0) ||
                review.Windows.Any(t=>!Enum.IsDefined(t.Key) || t.Value==null || t.Value.Errors is not {Length:<=8}
                    || t.Value.Accuracies is not {Length:<=8} || t.Value.Accuracies.Any(e=>e is <0 or >1)
                    || t.Value.Errors.Any(e=>e is <0 or >1) || t.Value.Challenger is {} c && (!c.Valid || c.Task!=t.Key)))
                throw new InvalidDataException("Invalid prediction window.");
        }
        if (review.Active!=saved.Id)
        {
            review.Reset(saved.TrainedThrough);
            review.Note(now,"Manual rollback",saved.Id,0);
        }
        return review;
    }

    private void Reset(long through)
    {
        foreach (var window in Windows.Values)
        {
            window.Challenger=null;
            window.Candidate=window.Parent=null;
            window.FitThrough=window.MeasuredThrough=through;
            window.Fresh=window.Alarms=0;
            window.Errors=[];
            window.Accuracies=[];
        }
    }

    private void Note(DateTimeOffset at,string action,Guid? id,int count)
    {
        Active=id;
        Changes.Insert(0,new(at,action,id,count));
        if (Changes.Count>16) Changes.RemoveAt(Changes.Count-1);
    }

    private void Trial(LearningTrial item)
    {
        Trials.Insert(0,item);
        if (Trials.Count>64) Trials.RemoveAt(Trials.Count-1);
    }

    internal LearningOverview Describe(StoredPredictions saved,IReadOnlyList<PredictionModel> models,string status,long dropped)
    {
        var tasks=new List<LearningTask>();
        foreach (var task in Enum.GetValues<PredictionTask>())
        {
            var w=Windows.GetValueOrDefault(task)??new();
            var model=models.FirstOrDefault(m=>m.Task==task);
            var evaluated=model??w.Challenger;
            var test=evaluated?.Assessment;
            string phase=w.Alarms>0 ? "Drift warning" : w.Challenger!=null ? "Shadow test" :
                model==null ? "Collecting" : model.Assessment!=null && model.Confidence<PredictionSchema.MinimumConfidence ? "Low confidence" : "In use";
            tasks.Add(new(task.ToString(),evaluated?.AlgorithmName??"Built-in",w.Count,w.Fresh,phase,
                test?.Batches??evaluated?.TestCount??0,test==null?null:(double)test.Correct/test.Batches,
                test?.LowerBound,test?.CalibrationError,evaluated?.Error,evaluated?.BaselineError,w.Errors)
                {
                    AccuracyHistory=w.Accuracies,ShadowAlgorithm=w.Challenger?.AlgorithmName,
                    ShadowSamples=w.Challenger==null ? 0 : w.Fresh,
                    Inactive=model!=null && w.LastObservation>0 &&
                        saved.TrainedThrough-w.LastObservation>=IPredictionStore.MaxBatches,
                    Experiments=evaluated?.Experiments??0,Strategy=evaluated?.Strategy,
                    Features=evaluated?.TopFeatures.Select(f=>new LearningFeature(f.Name,f.Increase)).ToArray()??[]
                });
        }
        return new(saved.Id,status,saved.Latest,saved.TrainedThrough,tasks,Changes.ToArray(),dropped)
            { Trials=Trials.ToArray() };
    }

    // Compare the same complete decisions for both policies. A row is never
    // counted as an independent vote when it shares a menu with another row.
    private static double Loss(PredictionModel? model,PredictionBatch batch) =>
        batch.Rows.Average(r=>Math.Pow((model?.Predict(r.Features)??r.Baseline)-r.Label,2));

    private static double Hit(PredictionModel? model,PredictionBatch batch) =>
        model?.Winner(batch)??batch.Rows.OrderByDescending(r=>r.Baseline).First().Label;

    private static bool Beats(PredictionModel trial,PredictionModel? prior,PredictionBatch[] test)
    {
        var differences=test.Select(b=>Loss(prior,b)-Loss(trial,b)).ToArray();
        var gain=differences.Average();
        var se=Math.Sqrt(differences.Sum(d=>Math.Pow(d-gain,2))/(test.Length*(test.Length-1d)));
        if (gain<=Math.Max(.000001,1.645*se)) return false;
        if (!PredictionSchema.Ranking(trial.Task)) return true;
        bool AtLeastAsGood(IEnumerable<PredictionBatch> set)=>set.Sum(b=>Hit(trial,b)-Hit(prior,b))>=0;
        if (!AtLeastAsGood(test)) return false;
        // A broad language or genre with its own usable holdout gets its own veto.
        if (trial.Task==PredictionTask.ContextChoice)
            for (int i=10;i<22;i++)
            {
                var cohort=test.Where(b=>b.Rows[0].Features[i]==1).ToArray();
                if (cohort.Length>=PredictionSchema.MinimumTest && !AtLeastAsGood(cohort)) return false;
            }
        return true;
    }

    internal async Task<Decision> EvaluateAsync(StoredPredictions saved,IReadOnlyList<RecordedPrediction> input,
        TrainPredictions train,Action<string> report,DateTimeOffset now,CancellationToken token)
    {
        var current=saved.Package==null ? [] : PredictionFiles.DecodePackage(saved.Package).Models;
        var models=current.ToDictionary(m=>m.Task);
        var accepted=new List<PredictionModel>();
        var ready=new List<(PredictionTask Task,Observation[] Rows)>();
        bool revert=false;
        var byTask=input.Select(r=>new Observation(r.Position,r.Payload,PredictionFiles.DecodeBatch(r.Payload)))
            .GroupBy(r=>r.Batch.Rows[0].Task);
        foreach (var group in byTask)
        {
            token.ThrowIfCancellationRequested();
            var task=group.Key;
            var rows=group.ToArray();
            if (!Windows.TryGetValue(task,out var w))
                Windows.Add(task,w=new() { MeasuredThrough=saved.TrainedThrough });
            w.Count=rows.Length;
            w.LastObservation=rows[^1].Position;
            w.Fresh=rows.Count(r=>r.Position>w.FitThrough);
            var existing=models.GetValueOrDefault(task);
            var recent=rows.Where(r=>r.Position>w.MeasuredThrough).Select(r=>r.Batch).ToArray();
            if (existing!=null && recent.Length>=PredictionSchema.MinimumTest)
            {
                double error=recent.Average(b=>Loss(existing,b)),reference=recent.Average(b=>Loss(null,b));
                w.Errors=[..w.Errors.TakeLast(7),error];
                w.Accuracies=[..w.Accuracies.TakeLast(7),recent.Count(existing.Correct)/(double)recent.Length];
                w.Alarms=error>reference*1.1+.001 && error>existing.Error*1.5 ? w.Alarms+1 : 0;
                revert|=w.Alarms>=2;
                w.MeasuredThrough=rows[^1].Position;
            }

            if (w.Challenger is {} trial)
            {
                var test=rows.Where(r=>r.Position>w.FitThrough).Select(r=>r.Batch).ToArray();
                if (test.Length<PredictionSchema.MinimumTest ||
                    test.SelectMany(b=>b.Rows).Select(r=>r.Label).Distinct().Take(2).Count()<2) continue;
                bool won=Beats(trial,null,test) && (existing==null || Beats(trial,existing,test));
                Trial(new(now,task.ToString(),won ? "Passed shadow test" : "Rejected after shadow test",
                    w.Candidate,w.Parent,trial.AlgorithmName,test.Length,test.Average(b=>Loss(trial,b)),
                    test.Average(b=>Loss(existing,b))));
                if (won) accepted.Add(trial);
                else report($"Discarded {task} after prospective comparison.");
                w.Challenger=null;
                w.Candidate=w.Parent=null;
                w.FitThrough=rows[^1].Position;
                w.Fresh=0;
            }
            else if (w.Count>=5*PredictionSchema.MinimumTest && w.Fresh>=64)
                ready.Add((task,rows));
        }

        PredictionPackage? release=null;
        if (revert)
        {
            Reset(saved.Latest);
            Note(now,"Automatic rollback",saved.Previous,0);
        }
        else if (accepted.Count>0)
        {
            foreach (var m in accepted)
            {
                models[m.Task]=m;
                var w=Windows[m.Task];
                w.MeasuredThrough=saved.Latest;
                w.Alarms=0;
                w.Errors=[];
                w.Accuracies=[];
            }
            release=new(PredictionSchema.Version,Guid.NewGuid(),saved.Id,models.Values.OrderBy(m=>m.Task).ToArray());
            foreach (var m in accepted)
            {
                int index=Trials.FindIndex(t=>t.Task==m.Task.ToString() && t.At==now && t.Action=="Passed shadow test");
                if (index>=0) Trials[index]=Trials[index] with {Release=release.Id};
            }
            Note(now,"Promoted",release.Id,accepted.Count);
        }
        else if (ready.Count>0)
        {
            // Oldest waiting task first. Limit work per cycle, and do not
            // re-fit a task merely because an unrelated task has more samples.
            var fit=ready.OrderBy(g=>Windows[g.Task].FitThrough).Take(4).ToArray();
            var bytes=await train(fit.SelectMany(g=>g.Rows.Select(r=>r.Bytes)).ToArray(),saved.Package,report,token);
            var package=bytes==null ? null : PredictionFiles.DecodePackage(bytes);
            if (package!=null && package.ParentId!=saved.Id) throw new InvalidDataException("Stale training parent.");
            foreach (var (task,rows) in fit)
            {
                var w=Windows[task];
                w.FitThrough=rows[^1].Position;
                w.Fresh=0;
                if (package?.Models.FirstOrDefault(m=>m.Task==task) is {} next &&
                    (next.Assessment==null || next.Confidence>=PredictionSchema.MinimumConfidence) &&
                    (!models.TryGetValue(task,out var old) || !Same(next,old)))
                {
                    w.Challenger=next;
                    w.Candidate=package.Id;
                    w.Parent=saved.Id;
                    Trial(new(now,task.ToString(),"Entered shadow test",package.Id,saved.Id,
                        next.AlgorithmName,rows.Length,next.Error,next.BaselineError));
                }
                else Trial(new(now,task.ToString(),"No qualifying improvement",null,saved.Id,
                    models.GetValueOrDefault(task)?.AlgorithmName??"Built-in",rows.Length,null,null));
            }
        }
        var progress=JsonSerializer.SerializeToUtf8Bytes(this);
        if (progress.Length>IPredictionStore.MaxValidationBytes) throw new InvalidDataException("Training state is too large.");
        return new(progress,release,revert);
    }

    private static bool Same(PredictionModel a,PredictionModel b)=>
        JsonSerializer.SerializeToUtf8Bytes(a).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(b));
}
