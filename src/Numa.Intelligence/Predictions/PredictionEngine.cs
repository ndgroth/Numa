using Numa.Web.Services;

namespace Numa.Intelligence;

// The training tool and the runtime share one feature contract. Changing a
// feature's meaning or order requires a schema bump, even at the same width.
internal enum PredictionTask
{
    RequestDuration, DraftDuration, Choice, ResourcePressure, DraftReuse,
    MemoryRelevance, DraftRejection, ContinuityRisk, CharacterResponse,
    QueueWait, TokenDemand, StartupOverhead, VramPressure, AgentWorkload,
    ProviderFailure, DraftRevision, ModelQuality,
    CharacterMotivation, EmotionalResponse, RelationshipChange, ThreadImportance, CallbackTiming,
    ProseRepetition, DialogueRepetition, Pacing, VoiceConsistency, ThreadInterest,
    ChoiceDuration, ChoiceApproval, ContextChoice,
    AgentFailure, AgentLatency, AgentMemoryPressure, AgentRetrySuccess, AgentRecoveryTime, AgentTransferRisk,
    FoleyPreference
}

internal static class PredictionSchema
{
    internal const int Version=2, MinimumTest=20, MaxBatches=8192, MaxBatchBytes=16384, MaxPackageBytes=65536;
    internal const double MinimumConfidence=.35;

    internal static bool Continuous(PredictionTask task) => task is PredictionTask.RequestDuration or
        PredictionTask.DraftDuration or PredictionTask.QueueWait or PredictionTask.TokenDemand or
        PredictionTask.StartupOverhead or PredictionTask.VramPressure or PredictionTask.AgentWorkload or
        PredictionTask.ChoiceDuration or PredictionTask.AgentLatency or PredictionTask.AgentRecoveryTime;
    internal static bool Ranking(PredictionTask task) => task is PredictionTask.Choice or PredictionTask.MemoryRelevance
        or PredictionTask.ContextChoice or PredictionTask.FoleyPreference;

    internal static int Dimensions(PredictionTask task) => task switch
    {
        PredictionTask.RequestDuration => 8,
        PredictionTask.FoleyPreference => 10,
        PredictionTask.ContextChoice => 22,
        >=PredictionTask.AgentFailure and <=PredictionTask.AgentTransferRisk => 12,
        PredictionTask.Choice or PredictionTask.ChoiceDuration or PredictionTask.ChoiceApproval => 10,
        >=PredictionTask.QueueWait and <=PredictionTask.ModelQuality => 10,
        >=PredictionTask.CharacterMotivation and <=PredictionTask.ThreadInterest => 6,
        PredictionTask.DraftReuse => 9,
        PredictionTask.ResourcePressure => 7,
        PredictionTask.DraftDuration or PredictionTask.MemoryRelevance
            or PredictionTask.DraftRejection or PredictionTask.ContinuityRisk or PredictionTask.CharacterResponse => 6,
        _ => throw new InvalidDataException("Unknown prediction task.")
    };

    internal static bool Valid(PredictionTask task,float[]? values) =>
        values!=null && values.Length==Dimensions(task) && values.All(v=>v is >=0 and <=1);

    internal static bool Valid(PredictionBatch batch)
    {
        if (batch.Rows is not {Length:>0 and <=32} rows || !rows.All(r=>r!=null && r.Task==rows[0].Task &&
            r.Label is >=0 and <=1 && r.Baseline is >=0 and <=1 && Valid(r.Task,r.Features))) return false;
        if (Continuous(rows[0].Task)) return rows.Length==1;
        if (rows.Any(r=>r.Label is not (0 or 1))) return false;
        return rows[0].Task switch
        {
            _ when Ranking(rows[0].Task) => rows.Length>=2 && rows.Count(r=>r.Label==1)==1,
            PredictionTask.DraftReuse => rows.Count(r=>r.Label==1)<=1,
            _ => rows.Length==1
        };
    }
}

internal sealed record PredictionSample(PredictionTask Task,float[] Features,double Label,double Baseline);
internal sealed record PredictionBatch(PredictionSample[] Rows);
internal sealed record PredictionPackage(int Version,Guid Id,Guid? ParentId,PredictionModel[] Models);

internal sealed partial record PredictionModel(PredictionTask Task,float[] Weights,float Bias,
    int TestCount,double Error,double BaselineError)
{
    internal bool Valid => Weights!=null && Weights.Length==PredictionSchema.Dimensions(Task) &&
        Weights.All(w=>Math.Abs(w)<=10000) && Math.Abs(Bias)<=10000 && PortfolioValid &&
        TestCount>=PredictionSchema.MinimumTest && Error is >=0 and <=1 &&
        BaselineError is >0 and <=1 && Error<BaselineError;

    internal double Predict(float[] features)
    {
        if (!PredictionSchema.Valid(Task,features)) throw new InvalidDataException("Invalid prediction features.");
        return Math.Clamp(Score(features),0,1);
    }
}

// The global snapshot and numeric collector are shared. Each scoped snapshot
// holds only its own personal estimates and optional post-save observations.
internal readonly record struct PredictionAnswer(double Score,double Confidence,bool Learned);

internal sealed class PredictionEngine
{
    internal static readonly PredictionEngine Disabled=new([]);
    private readonly Dictionary<PredictionTask,PredictionModel> models;
    private readonly Action<PredictionBatch>? collect;
    private readonly PersonalModel reader=PersonalModel.Empty,reading=PersonalModel.Empty;
    private readonly Action<PredictionBatch>? observePersonal;

    internal PredictionEngine(PredictionModel[] models,Action<PredictionBatch>? collect=null)
    {
        if (models.Any(m=>m is not { Valid:true })) throw new InvalidDataException("Invalid prediction model.");
        this.models=models.ToDictionary(m=>m.Task,m=>m.Snapshot());
        this.collect=collect;
    }

    private PredictionEngine(PredictionEngine source,PersonalModel reader,PersonalModel reading,
        Action<PredictionBatch>? observe)
    {
        models=source.models;
        collect=source.collect;
        this.reader=reader;
        this.reading=reading;
        observePersonal=observe;
    }

    internal PredictionEngine WithPersonal(PersonalModel reader,PersonalModel reading,Action<PredictionBatch>? observe) =>
        new(this,reader,reading,observe);

    private bool Personalized(PredictionTask task)=>reading.Ready(task) ||
        PersonalModel.Transferable(task) && reader.Ready(task);
    internal bool Enabled(PredictionTask task)=>collect!=null || models.ContainsKey(task) ||
        observePersonal!=null && PersonalModel.Supports(task) || Personalized(task);
    internal bool Qualified(PredictionTask task)=>Personalized(task) || models.TryGetValue(task,out var m) &&
        (m.Assessment==null || m.Confidence>=PredictionSchema.MinimumConfidence);

    internal PredictionAnswer Ask(PredictionTask task,float[] features,double baseline)
    {
        var fallback=double.IsFinite(baseline) ? Math.Clamp(baseline,0,1) : 0;
        if (!models.TryGetValue(task,out var model) && !Personalized(task) || !PredictionSchema.Valid(task,features))
            return new(fallback,0,false);
        var global=model==null ? new PredictionAnswer(fallback,0,false) : Global(model,features,fallback);
        var general=reader.Blend(task,features,global,reading:false);
        return reading.Blend(task,features,general,reading:true);
    }

    private static PredictionAnswer Global(PredictionModel model,float[] features,double fallback,bool record=true)
    {
        var estimate=model.Predict(features);
        if (!double.IsFinite(estimate) || model.Assessment!=null && model.Confidence<PredictionSchema.MinimumConfidence)
            return new(fallback,model.Confidence,false);
        if (record) StoryMetrics.Prediction.Record(estimate,new KeyValuePair<string,object?>("task",model.Task.ToString()));
        return new(estimate,model.Confidence,true);
    }

    // Score the same complete menu three ways on the snapshot that saw the
    // menu, before its outcome can enter any fit or affect a later request.
    internal PersonalTest? Compare(PredictionBatch batch)
    {
        var task=batch.Rows[0].Task;
        if (!Personalized(task)) return null;
        var scores=batch.Rows.Select(row=>
        {
            var global=models.TryGetValue(task,out var model)
                ? Global(model,row.Features,row.Baseline,false) : new PredictionAnswer(row.Baseline,0,false);
            var account=reader.Blend(task,row.Features,global,false);
            var local=reading.Blend(task,row.Features,account,true);
            return (row,global.Score,Reader:account.Score,Reading:local.Score);
        }).ToArray();
        return new(task,1,scores.Average(s=>Math.Pow(s.Score-s.row.Label,2)),
            scores.Average(s=>Math.Pow(s.Reader-s.row.Label,2)),
            scores.Average(s=>Math.Pow(s.Reading-s.row.Label,2)));
    }

    internal double? Predict(PredictionTask task,float[] features)
    {
        var answer=Ask(task,features,0);
        return answer.Learned ? answer.Score : null;
    }

    internal void Observe(PredictionTask task,float[] features,double label,double baseline) =>
        ObserveBatch([new(task,features,label,baseline)]);

    internal void ObserveBatch(PredictionSample[] rows)
    {
        var batch=new PredictionBatch(rows);
        if (!PredictionSchema.Valid(batch)) return;
        foreach (var row in rows)
        {
            if (!models.TryGetValue(row.Task,out var model)) continue;
            var task=new KeyValuePair<string,object?>("task",row.Task.ToString());
            StoryMetrics.PredictionError.Record(Math.Pow(model.Predict(row.Features)-row.Label,2),task,new("source","model"));
            StoryMetrics.PredictionError.Record(Math.Pow(row.Baseline-row.Label,2),task,new("source","baseline"));
        }
        collect?.Invoke(batch);
        if (observePersonal!=null && PersonalModel.Supports(rows[0].Task))
            observePersonal(new(rows.Select(r=>r with {Features=[..r.Features]}).ToArray()));
    }
}
