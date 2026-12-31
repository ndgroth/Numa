using Microsoft.Extensions.Logging.Abstractions;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PredictionChecks
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; }=DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Now;
    }

    private static PredictionModel Constant(PredictionTask task,float value) =>
        new(task,new float[PredictionSchema.Dimensions(task)],value,40,.01,.2);

    internal static async Task RunAsync()
    {
        await ExecutorAsync();
        Scheduling();
        await ReleasesAsync();
        await FreshEvidenceAsync();
        LearningEvolutionChecks.Run();
        Console.WriteLine("Passed inference estimates, pressure and draft forecasts, private sampling, reload and rollback.");
    }

    private static async Task ExecutorAsync()
    {
        var clock=new Clock();
        var rows=new List<PredictionBatch>();
        var prediction=new PredictionEngine([Constant(PredictionTask.RequestDuration,.1f)],rows.Add);
        var executor=new AiExecutor(clock,predictions:prediction);
        var job=new ReadingJob("fixture",Guid.NewGuid(),0,"edition",Guid.NewGuid());
        using var work=new ReadingWork(job,executor:executor);
        var request=new AiRequest("Prose writer","Draft","local-example",ReadingPriority.Foreground,true,LocalWriter:true)
            {MaxTokens=512};
        var result=await executor.ExecuteAsync(work,request,_=>
        {
            clock.Now+=TimeSpan.FromSeconds(3);
            var view=executor.Efficiency(job.Owner,job.ReadingId,job.EditionDigest);
            Check.That(view.RemainingMs==15000 && rows.All(b=>b.Rows[0].Task!=PredictionTask.RequestDuration),
                "A live job used the wrong estimate or labeled its own input.");
            return Task.FromResult("private");
        },default,_=>{});
        await Check.ThrowsAsync<IOException>(()=>executor.ExecuteAsync<string>(work,request,
            _=>throw new IOException(),default,_=>{}),"Provider failure was swallowed.");
        Check.That(result=="private" && rows.Where(b=>b.Rows[0].Task==PredictionTask.RequestDuration).ToArray()
            is [{Rows:[{ Task:PredictionTask.RequestDuration } row]}] &&
            Math.Abs(row.Label-3000d/180000)<.00001 && row.Features[^1]==.125f,
            "An unfinished request was labeled or a duration used post-outcome features.");
    }

    private static void Scheduling()
    {
        var clock=new Clock();
        var scheduler=new PredictiveScheduler(clock);
        var reading=Guid.NewGuid();
        var rows=new List<PredictionBatch>();
        var draft=Constant(PredictionTask.DraftDuration,.05f);
        var engine=new PredictionEngine([draft,Constant(PredictionTask.ResourcePressure,.95f)],rows.Add);
        PreparationEstimate Plan(PredictionEngine predictions,long ram=8_000_000_000,int depth=0)=>
            scheduler.Forecast("one",reading,"local",60000,4,false,depth,40,ram,4096,false,
                predictions:predictions,resourceTime:clock.Now);
        var defaultPlan=Plan(PredictionEngine.Disabled);
        var fast=Plan(new([draft]));
        var constrained=Plan(engine);
        Check.That(defaultPlan.ExpectedMs==17000 && fast.ExpectedMs==9000 &&
            fast.Choices>defaultPlan.Choices && constrained.Choices==1 && rows.Count==0,
            "A forecast changed the fallback or exceeded a pressure cap.");
        scheduler.Measured("local",10500,constrained,engine);
        clock.Now+=TimeSpan.FromSeconds(11);
        Check.That(Plan(engine,100_000_000).Choices==0 && Plan(engine,depth:8).Choices==0 &&
            rows is [{Rows:[{Task:PredictionTask.DraftDuration}]},
                {Rows:[{Task:PredictionTask.ResourcePressure,Label:1,Baseline:0}]}] &&
            rows.All(PredictionSchema.Valid),"Unsafe speculative work or mislabeled device observations.");
        scheduler.Forget("one",reading);
        clock.Now+=TimeSpan.FromSeconds(11);
        Plan(engine);
        Check.That(rows.Count==2,"A forgotten reading retained training state.");
    }

    // The SQL fixture covers transactional concurrency. This double drives
    // the real background pump without a connection or a wall-clock delay.
    private sealed class Database : IPredictionStore
    {
        internal readonly List<byte[]> Data=[];
        internal StoredPredictions State=new(null,null,null,0,0);
        internal bool Unavailable,Reject;
        internal int Trainings;
        public Task<StoredPredictions> PredictionsAsync(CancellationToken token)=>Task.FromResult(State);
        public Task AppendPredictionsAsync(IReadOnlyList<byte[]> batches,CancellationToken token)
        {
            if (Unavailable) throw new IOException("Fixture unavailable");
            Data.AddRange(batches);
            State=State with { Latest=Data.Count };
            return Task.CompletedTask;
        }
        public Task<bool> ClaimPredictionsAsync(Guid lease,long through,CancellationToken token)
        {
            Trainings++;
            return Task.FromResult(true);
        }
        public Task<IReadOnlyList<RecordedPrediction>> PredictionWindowAsync(long through,CancellationToken token) =>
            Task.FromResult<IReadOnlyList<RecordedPrediction>>(Data.Select((row,i)=>new RecordedPrediction(i+1,row)).ToArray());
        public Task<bool> FinishPredictionsAsync(Guid lease,long through,Guid? expected,Guid? id,byte[]? package,
            CancellationToken token,byte[]? validation=null,bool rollback=false)
        {
            if (Reject || State.Id!=expected) return Task.FromResult(false);
            State=rollback ? new(null,null,null,through,State.Latest) :
                id==null ? State with {TrainedThrough=through} : new(id,expected,package,through,State.Latest);
            State=State with {Validation=validation};
            return Task.FromResult(true);
        }
        public Task<bool> RollbackPredictionsAsync(Guid expected,CancellationToken token)=>throw new NotSupportedException();
    }

    private static async Task FreshEvidenceAsync()
    {
        const PredictionTask task=PredictionTask.ContextChoice;
        var weights=new float[PredictionSchema.Dimensions(task)];
        weights[0]=1;
        var challenger=Constant(task,0) with {Weights=weights};
        var package=PredictionFiles.EncodePackage(new(PredictionSchema.Version,Guid.NewGuid(),null,[challenger]));
        var rows=new List<RecordedPrediction>();
        void Menu(int cohort,bool reverse)
        {
            PredictionSample Option(int n)
            {
                var vector=new float[22];
                vector[0]=n;
                vector[cohort]=1;
                return new(task,vector,reverse?1-n:n,1-n);
            }
            rows.Add(new(rows.Count+1,PredictionFiles.EncodeBatch(new([Option(0),Option(1)]))));
        }
        for (int i=0;i<100;i++) Menu(10,false);
        var state=new StoredPredictions(null,null,null,0,100);
        var first=await PredictionEvaluation.From(state,DateTimeOffset.UtcNow).EvaluateAsync(state,rows,
            (_,_,_,_)=>Task.FromResult<byte[]?>(package),_=>{},DateTimeOffset.UtcNow,default);
        Check.That(first.Release==null,"The training set approved its own shadow candidate.");
        state=state with {Validation=first.Progress,TrainedThrough=100};
        async Task<PredictionEvaluation.Decision> More()
        {
            state=state with {Latest=rows.Count};
            return await PredictionEvaluation.From(state,DateTimeOffset.UtcNow).EvaluateAsync(state,rows,
                (_,_,_,_)=>throw new InvalidOperationException("Re-fitted an unchanged or pending task."),
                _=>{},DateTimeOffset.UtcNow,default);
        }
        for (int i=0;i<80;i++) Menu(10,false);
        for (int i=0;i<20;i++) Menu(11,true);
        var regression=await More();
        Check.That(regression.Release==null,"A global gain hid a language regression.");
        state=state with {Validation=regression.Progress,TrainedThrough=rows.Count};
        for (int i=0;i<65;i++)
            rows.Add(new(rows.Count+1,PredictionFiles.EncodeBatch(new([new(PredictionTask.DraftDuration,new float[6],.2,.3)]))));
        Check.That((await More()).Release==null,"A busy task triggered retraining on old evidence.");
    }

    private static async Task ReleasesAsync()
    {
        const PredictionTask task=PredictionTask.DraftDuration;
        var features=new float[PredictionSchema.Dimensions(task)];
        var host=new ReadingPredictions();
        var original=host.Current;
        var db=new Database();
        var first=new PredictionPackage(PredictionSchema.Version,Guid.NewGuid(),null,[Constant(task,.25f)]);
        var encoded=PredictionFiles.EncodePackage(first);
        var credit=new AiCreditAccess(new ReadingGenerationChecks.Meter(),predictions:host);
        using var worker=new PredictionRefinement(host,db,(_,current,_,_)=>Task.FromResult<byte[]?>(
            current==null ? encoded : null),credit,TimeProvider.System,NullLogger<PredictionRefinement>.Instance);
        var job=new ReadingJob("private-owner",Guid.NewGuid(),1,"private-edition",Guid.NewGuid());
        using var reading=new ReadingWork(job,executor:credit.Executor);
        Check.That(Enum.GetValues<PredictionTask>().All(reading.Predictions.Enabled) &&
            original.Predict(task,features)==null,"Learning did not start with the built-in rules.");
        for (int i=0;i<100;i++) reading.Predictions.Observe(task,features,i/100d,.2);
        original.Observe(task,[float.NaN],.1,.2);
        var duplicate=new PredictionSample(PredictionTask.Choice,new float[PredictionSchema.Dimensions(PredictionTask.Choice)],1,.5);
        original.ObserveBatch([duplicate,duplicate]);
        original.Observe(PredictionTask.ResourcePressure,new float[7],.5,.4);
        db.Unavailable=true;
        await Check.ThrowsAsync<IOException>(()=>worker.FlushAsync(default),"A failed write appeared successful.");
        db.Unavailable=false;
        await worker.FlushAsync(default);
        Check.That(db.Data.Count==100 && db.Data.All(payload=>
            PredictionFiles.DecodeBatch(payload).Rows is [{Task:task}] &&
            !System.Text.Encoding.UTF8.GetString(payload).Contains("private-",StringComparison.Ordinal)),
            "A record leaked an identity, split a decision or contained invalid features.");
        db.Reject=true;
        await worker.RefreshOnceAsync(default);
        Check.That(host.Version==null,"An uncommitted prediction became active.");
        db.Reject=false;
        await worker.RefreshOnceAsync(default);
        Check.That(host.Version==null && host.Overview?.Tasks.Any(t=>t.Status=="Shadow test")==true,
            "A challenger took effect without an independent window.");
        for (int i=0;i<20;i++) host.Current.Observe(task,features,i%2==0?.24:.26,.5);
        await worker.FlushAsync(default);
        await worker.RefreshOnceAsync(default);
        var version=host.Version;
        var restored=new ReadingPredictions();
        restored.Restore(db.State);
        Check.That(host.Overview?.Trials is [{Action:"Passed shadow test",Batches:20}, {Action:"Entered shadow test"}] &&
            host.Overview.Trials.All(t=>t.Candidate==first.Id && t.Parent==null) && host.Overview.Trials[0].Release==version,
            "Experiment lineage lost the tested candidate or shadow window.");
        Check.That(version!=null && credit.Executor.Predictions.Predict(task,features)==.25 &&
            restored.Current.Predict(task,features)==.25 && reading.Predictions.Predict(task,features)==null &&
            host.Current.Predict(task,[])==null,"Deployment or restart changed an in-flight forecast.");
        for (int i=0;i<64;i++) host.Current.Observe(task,features,i/100d,.5);
        await worker.FlushAsync(default);
        await worker.RefreshOnceAsync(default);
        await worker.RefreshOnceAsync(default);
        Check.That(db.Trainings==4 && db.State.TrainedThrough==184 && host.Version==version,
            "The same window ran twice or a failed challenger displaced its parent.");
        var intact=db.State;
        db.State=db.State with {Id=Guid.NewGuid(),Package="{"u8.ToArray()};
        await Check.ThrowsAsync<InvalidDataException>(()=>worker.RefreshOnceAsync(default),"Accepted a corrupt deployment.");
        Check.That(host.Version==version,"A corrupt update evicted a working package.");
        db.State=intact;
        for (int pass=0;pass<2;pass++)
        {
            for (int i=0;i<20;i++) host.Current.Observe(task,features,.95,.94);
            await worker.FlushAsync(default);
            await worker.RefreshOnceAsync(default);
            if (pass==0) Check.That(host.Version==version,"One poor window rolled back an active model.");
        }
        Check.That(host.Version==null && host.Current.Enabled(task) && host.Current.Predict(task,features)==null,
            "A rollback disabled collection or kept old weights.");

        var folder=Directory.CreateTempSubdirectory("numa-predictions-");
        try
        {
            var models=folder.FullName;
            PredictionFiles.Deploy(models,first);
            var next=new PredictionPackage(PredictionSchema.Version,Guid.NewGuid(),first.Id,[Constant(task,.75f)]);
            foreach (var invalid in new[]{next with {ParentId=null}, next with {Version=3},
                next with {Models=[Constant(task,.4f) with {Weights=[42]}]},
                next with {Models=[Constant(task,.2f) with {Error=.3}]},
                next with {Models=[Constant(task,.4f),Constant(task,.7f)]}})
                Check.Throws<InvalidDataException>(()=>PredictionFiles.Deploy(models,invalid),
                    "An invalid or stale release was installed.");
            PredictionFiles.Deploy(models,next);
            Check.That(PredictionFiles.Rollback(models)==first.Id && PredictionFiles.Rollback(models)==null &&
                PredictionFiles.Active(models)==null,"Offline rollback to built-in forecasts failed.");
        }
        finally { folder.Delete(recursive:true); }
    }
}
