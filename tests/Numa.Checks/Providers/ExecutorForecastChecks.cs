using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ExecutorForecastChecks
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now=DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Now;
    }

    internal static async Task RunAsync()
    {
        var clock=new Clock();
        int free=4096;
        var rows=new List<PredictionBatch>();
        var engine=new PredictionEngine(Enum.GetValues<PredictionTask>()
            .Where(t=>t is >=PredictionTask.QueueWait and <=PredictionTask.ModelQuality)
            .Select(t=>new PredictionModel(t,new float[PredictionSchema.Dimensions(t)],.25f,40,.01,.4)).ToArray(),rows.Add);
        var executor=new AiExecutor(clock,predictions:engine,
            sampleResources:()=>new(clock.Now,12,8_000_000_000L,free));
        var job=new ReadingJob("reader",Guid.NewGuid(),0,"edition",Guid.NewGuid());
        var request=new AiRequest("Prose writer","Draft prose","Local · test",ReadingPriority.Speculative,true,
            LocalWriter:true) {MaxTokens=512};
        using (var work=new ReadingWork(job,executor:executor))
        {
            AiJobSnapshot? completed=null;
            await executor.ExecuteAsync(work,request,_=>
            {
                clock.Now+=TimeSpan.FromSeconds(2);
                free=3072;
                AiExecutionUsage.Record(132,68,0);
                AiExecutionUsage.Measurement.RecordColdStart(389);
                return Task.FromResult("private");
            },default,r=>completed=r.Job);
            Check.That(completed is {PredictedQueueMs:45000,PredictedTokens:8192,ExpectedJobs:4,QualityScore:.25,
                RevisionRisk:.25,FailureRisk:.25},"New forecasts were missing at admission.");
            executor.Report(completed!.Id,DraftOutcome.Rejected,revision:true);
            executor.Report(completed.Id,DraftOutcome.Discarded);
            await Check.ThrowsAsync<IOException>(()=>executor.ExecuteAsync<int>(work,request,
                _=>throw new IOException(),default,_=>{}),"Provider failure was lost.");
            using var cancel=new CancellationTokenSource();
            cancel.Cancel();
            int count=rows.Count;
            await Check.ThrowsAsync<OperationCanceledException>(()=>executor.ExecuteAsync(work,request,
                _=>Task.FromResult(1),cancel.Token,_=>{}),"A cancelled job ran.");
            Check.That(rows.Count==count,"A cancellation supplied a failure label.");
        }
        var observations=rows.SelectMany(r=>r.Rows).ToLookup(r=>r.Task);
        double Result(PredictionTask task)=>observations[task].Single().Label;
        Check.That(rows.All(PredictionSchema.Valid) &&
            Result(PredictionTask.ModelQuality)==0 && Result(PredictionTask.DraftRevision)==1 &&
            Result(PredictionTask.AgentWorkload)==2d/16 && Result(PredictionTask.TokenDemand)==200d/32768 &&
            Result(PredictionTask.VramPressure)==.25 && Math.Abs(Result(PredictionTask.StartupOverhead)*180000-389)<.01 &&
            observations[PredictionTask.ProviderFailure].Select(r=>r.Label).SequenceEqual([0d,1d]) &&
            observations[PredictionTask.QueueWait].All(r=>r.Label==0),
            "Timing, use, resource or review outcomes were recorded in the wrong units or more than once.");
        var cold=new ModelResidency("fixture","test",false,null,null,null,null,clock.Now,5,500);
        Check.That(executor.PrefetchForecast("test",1,cold,free) is {StartupMs:45000,VramPressure:.25} &&
            executor.PrefetchForecast("other",1,cold,null) is {StartupMs:null,VramPressure:null},
            "A stale or unrelated startup/resource measurement reached the scheduler.");
        await QueueAsync();
        await LocalCapacityAsync();
        await RoutingAsync();
        await EvidenceAsync();
        await InterpretationAsync();
        Console.WriteLine("Passed executor workload, cost, VRAM proxy, startup, quality, repair and automatic route limits.");
    }

    private sealed class Answers(params object?[] responses) : IStoryProvider,ILocalActionInterpreter
    {
        private int index;
        public bool Enabled=>true;
        public bool UsesLocalWriting=>true;
        public Task<int?> SuggestAsync(string request,string passage,IReadOnlyList<string> choices) =>
            Task.FromResult<int?>(choices is ["Open the blue box"] ? 0 : null);
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken token=default)
        {
            var answer=responses[index++];
            return Task.FromResult<JsonElement?>(answer==null ? null : JsonSerializer.SerializeToElement(answer));
        }
    }

    private sealed record Recall : IAgentQuestion<MemoryMatch?>;

    private static async Task EvidenceAsync()
    {
        var observed=new List<PredictionBatch>();
        var host=new AiExecutor(predictions:new([],observed.Add));
        var book=WritingQualityChecks.Edition(12);
        var state=book.StartReading(null);
        ReadingWork Work()=>new(new("reader",state.Id,0,book.Digest,Guid.NewGuid()),executor:host);
        const string passage="At sunset the captain returned the compass.";
        foreach (var review in new object?[]{new {approved=true},new {approved=false},null,new {unrelated=true}})
        {
            using var work=Work();
            using var bus=work.OpenAgents(default);
            var writer=new StoryWriter(new Answers(new {candidate=1,relation="promise-kept",quote=passage},review));
            bus.Handle<Recall,MemoryMatch?>(AgentDirectory.RecallInteraction,
                (_,_,_)=>new(writer.ReviewConnectionAsync(passage,[new(1,"compass","The captain promised to bring it back.",null)])));
            bus.AllowInference<Recall>(2);
            await bus.AskAsync(AgentRole.Journal,new Recall());
        }
        var veto=JsonSerializer.Deserialize<JsonElement>(WritingQualityChecks.Literary.Replace("\"disclosure\":true","\"disclosure\":false"));
        foreach (var review in new object?[]{WritingQualityChecks.Approval,veto,null,new {invalid=true}})
        {
            using var work=Work();
            var writer=new StoryWriter(new Answers(new {passage="The latch rose under my thumb."},review));
            await writer.NarrateAsync(book,state,book.Scene("pier").Actions.Single(),null,"");
        }
        var data=host.Performance(host.Snapshot("reader",state.Id,book.Digest)).Single();
        TaskPerformance TaskStats(string task)=>data.Tasks.Single(t=>t.Task==task);
        var rows=observed.SelectMany(o=>o.Rows).Where(r=>r.Task==PredictionTask.ModelQuality).ToArray();
        Check.That(TaskStats("Find connection") is { Approved:1, Rejected:1, Requests:4 } &&
            TaskStats("Review connection") is {Approved:0,Rejected:0} &&
            TaskStats("Check consistency") is {Approved:2,Rejected:2} &&
            data.ApprovedDrafts==1 && data.RejectedDrafts==3 &&
            rows.Where(r=>r.Features[^1]==.25f).Select(r=>r.Label).SequenceEqual([1d,0d]) &&
            rows.Where(r=>r.Features[^1]==.5f).Select(r=>r.Label).SequenceEqual([1d,1d,0d,0d]),
            "Unverified memory work, reviewer structure or writer approval were conflated.");
    }

    private static async Task InterpretationAsync()
    {
        const string owner="confirmation";
        var catalog=ProviderAccountingChecks.CreateCatalog("""
            {"id":"port","edition":"1.0","title":"The port","author":"Fixture","description":"An inspection.",
             "cover":"cover.png","startScene":"desk","scenes":[
             {"id":"desk","title":"Desk","location":"Quay","passage":"A blue box sits beside the map.",
              "actions":[{"id":"inspect","label":"Examine the map","passage":"The map was creased."},
                         {"id":"open-blue","label":"Open the blue box","passage":"The lid lifted.","to":"exit"}]},
             {"id":"exit","title":"Door","location":"Quay","passage":"The door stood open.","ending":true}]}
            """u8.ToArray());
        var observed=new List<PredictionBatch>();
        var service=new ReadingPredictions(new PredictionEngine([],observed.Add));
        var credit=new AiCreditAccess(new ReadingGenerationChecks.Meter(),predictions:service);
        var store=new MemoryStore();
        var identity=await store.BookOwnerAsync(owner,catalog.Latest.Single().Book.Id);
        var source=new Answers();
        var library=new ReaderLibrary(catalog,store,identity,new(source),new(source,credit),credit,source);
        var before=await library.StartAsync("port");
        Task<ReadingView> Submit(string words)=>library.WithSnapshot(before)
            .CustomAsync(before.Id,before.Revision,words,before.SubmissionId);
        // The deterministic verb correction issues a clarification too. It
        // must never be scored as an interpreter request.
        try
        {
            await Submit("Oepn the blue box");
            throw new InvalidOperationException("Expected a deterministic spelling correction.");
        }
        catch (ClarificationNeeded local)
        {
            Check.That(InterpretationConfirmation.From(local)==null,"A parser correction received a model receipt.");
        }
        InterpretationConfirmation confirmation;
        try
        {
            await Submit("Open the bule box");
            throw new InvalidOperationException("The interpreter should request confirmation.");
        }
        catch (ClarificationNeeded offer)
        {
            confirmation=InterpretationConfirmation.From(offer) ??
                throw new InvalidOperationException("The scoped interpreter job lost its offer.",offer);
        }
        var saved=await Submit("Open the blue box");
        var restored=await library.GetAsync(before.Id);
        int Count()=>observed.SelectMany(r=>r.Rows).Count(r=>r.Task==PredictionTask.ModelQuality);
        confirmation.Confirm(before,restored,"Open the blue box");
        confirmation.Confirm(before,saved,"Examine the map");
        Check.That(Count()==0,"A mere suggestion, reload or different answer confirmed an interpretation.");
        confirmation.Confirm(before,saved,"Open the blue box");
        confirmation.Confirm(before,saved,"Open the blue box");
        Check.That(Count()==1 && (await library.AiActivityAsync(saved)).Models.SelectMany(m=>m.Tasks)
            .Single(t=>t.Task=="Match action") is { Approved:1, Rejected:0 },
            "An interpretation needs an exact committed answer and can be acknowledged once.");
    }

    private static async Task QueueAsync()
    {
        var clock=new Clock();
        var observed=new System.Collections.Concurrent.ConcurrentQueue<PredictionBatch>();
        var executor=new AiExecutor(clock,hostedConcurrency:1,predictions:new([],observed.Enqueue));
        using var first=new ReadingWork(new("a",Guid.NewGuid(),0,"edition",Guid.NewGuid()),executor:executor);
        using var next=new ReadingWork(new("b",Guid.NewGuid(),0,"edition",Guid.NewGuid()),executor:executor);
        var hold=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var request=new AiRequest("Memory","Review connection","provider/example",ReadingPriority.Foreground,false);
        var blocked=executor.ExecuteAsync(first,request,async _=>
        {
            running.TrySetResult();
            await hold.Task;
            return 1;
        },default,_=>{});
        await running.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var queued=executor.ExecuteAsync(next,request,_=>
        {
            clock.Now+=TimeSpan.FromSeconds(1);
            return Task.FromResult(2);
        },default,_=>{});
        clock.Now+=TimeSpan.FromSeconds(3);
        hold.TrySetResult();
        await Task.WhenAll(blocked,queued).WaitAsync(TimeSpan.FromSeconds(5));
        var rows=observed.SelectMany(b=>b.Rows);
        Check.That(rows.Count(r=>r.Task==PredictionTask.QueueWait && Math.Abs(r.Label*180000-3000)<.01)==1 &&
            rows.Count(r=>r.Task==PredictionTask.RequestDuration && Math.Abs(r.Label*180000-1000)<.01)==1,
            "The queued request included wait time in its inference target.");
    }

    private static async Task LocalCapacityAsync()
    {
        var clock=new Clock();
        int free=320;
        var executor=new AiExecutor(clock,localSlots:3,predictions:new([],_=>{}),
            sampleResources:()=>new(clock.Now,15,8_000_000_000L,free));
        var identity=new ReadingJob("reader",Guid.NewGuid(),0,"edition",Guid.NewGuid());
        using var work=new ReadingWork(identity,executor:executor);
        var request=new AiRequest("Prose writer","Draft prose","Local · test",ReadingPriority.Foreground,true,
            LocalWriter:true);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<int> Run(bool hold=false)=>executor.ExecuteAsync(work,request,async token=>
        {
            if (hold)
            {
                Check.That(AiExecutionUsage.Measurement.RequestedRetention==0,"A low memory reader retained its model.");
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
            }
            return 1;
        },default,_=>{});
        var first=Run(true);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(4));
            var second=Run();
            Check.That(executor.Snapshot(identity.Owner,identity.ReadingId,identity.EditionDigest)
                .Count(j=>j.Status==AiJobStatus.Queued)==1,"Resource pressure did not narrow the writer lane.");
            free=8192;
            await Task.WhenAll(second,Run()).WaitAsync(TimeSpan.FromSeconds(4));
        }
        finally { release.TrySetResult(); }
        await first;
        var local=new LocalCapacity();
        for (int i=0;i<8;i++)
        {
            clock.Now+=TimeSpan.FromSeconds(20);
            local.Record(i<4 ? 1 : 2,clock.Now,1000,100,i<4 ? 2000 : 4000,false,0);
        }
        Check.That(local.Plan(3,clock.Now,null,null) is {Slots:1,KeepWarmSeconds:41} &&
            local.Plan(3,clock.Now.AddHours(1),null,null) is {Slots:3,KeepWarmSeconds:null},
            "The local policy ignored measured throughput, demand or expiry.");
        var fresh=new PreparationResources(clock.Now,25,4_000_000_000,8192);
        var forecast=new ExecutorForecast(null,null,.4,null,null,null,null);
        Check.That(new LocalCapacity().Plan(8,clock.Now,fresh,forecast).Slots==2 &&
            new LocalCapacity().Plan(8,clock.Now,fresh with {RamAvailableBytes=512_000_000},forecast)
                is {Slots:1,KeepWarmSeconds:0},"The VRAM or host memory budget was exceeded.");
    }

    private sealed class Credits : IAiCreditStore
    {
        public Task<IAsyncDisposable?> TryLockAiOperationAsync(string owner,Guid operation)=>throw new NotSupportedException();
        public Task<Guid?> ReserveAiCreditsAsync(string owner,Guid operation,int maximum,int reserve,CancellationToken token) =>
            Task.FromResult<Guid?>(reserve<=maximum ? Guid.NewGuid() : null);
        public Task<Guid?> ReserveAiCreditsAsync(AiCreditAccess.Authorization auth,int reserve,CancellationToken token) =>
            ReserveAiCreditsAsync(auth.Owner,auth.Operation,auth.MaximumCents,reserve,token);
        public Task SettleAiCreditsAsync(Guid reservation,int charged,string? generation,decimal? cost)=>Task.CompletedTask;
    }

    private static async Task RoutingAsync()
    {
        const string fast="fixture/fast",deep="fixture/deep",prefix="Numa:Ai:Adaptive:";
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:Enabled"]="true",["Numa:Ai:ApiKey"]="fixture",["Numa:Ai:Endpoint"]="https://numa.invalid/mock",
            [prefix+"Enabled"]="true",[prefix+"TargetMs"]="5000",[prefix+"TargetUsd"]="0.04",
            [prefix+"Prose:Fast:Model"]=fast,[prefix+"Prose:Fast:ExpectedMs"]="800",
            [prefix+"Prose:Fast:InputPerMillion"]="3",[prefix+"Prose:Fast:OutputPerMillion"]="10",
            [prefix+"Prose:Deep:Model"]=deep,[prefix+"Prose:Deep:ExpectedMs"]="800",
            [prefix+"Prose:Deep:InputPerMillion"]="2",[prefix+"Prose:Deep:OutputPerMillion"]="9"
        }).Build();
        var model=new PredictionModel(PredictionTask.ModelQuality,[1,0,0,0,0,0,0,0,0,0],0,40,.01,.4);
        var executor=new AiExecutor(predictions:new([model]));
        var job=new ReadingJob("owner",Guid.NewGuid(),0,"edition",Guid.NewGuid());
        using var provider=new ProviderStub { Usage=new {cost=.0001m,prompt_tokens=100,completion_tokens=50} };
        using var http=new HttpClient(provider);
        var meter=new Credits();
        var access=new AiCreditAccess(meter);
        var models=new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>
        {
            [StoryTask.Prose]=new(fast,"low",null), [StoryTask.Reasoning]=new("fixture/review","low",null),
            [StoryTask.ActionSelection]=new("fixture/menu","low",null)
        });
        var client=new OpenRouterClient(http,config,models,NullLogger<OpenRouterClient>.Instance,
            creditStore:meter,creditAccess:access);
        async Task<string?> Send(string? seed,bool approved,bool pinned=false)
        {
            var operation=job with {Operation=Guid.NewGuid()};
            using var work=new ReadingWork(operation,executor:executor);
            using var grant=pinned
                ? access.AuthorizeReading("owner",operation.Operation,25,operation.ReadingId,50,fast)
                : access.Authorize("owner",operation.Operation,25);
            var request=new AiRequest("Prose writer","Draft prose",pinned ? fast : seed??"Hosted · automatic",
                ReadingPriority.Foreground,false);
            await executor.ExecuteAsync(work,request,async ct=>
            {
                if (seed!=null)
                {
                    AiExecutionUsage.Record(30,40,1);
                    return true;
                }
                return (await client.AskStoryAsync(StoryTask.Prose,"Write.",new { passage="A bell rang." },128,ct))!=null;
            },default,reply=>executor.Report(reply.Job.Id,approved?DraftOutcome.Approved:DraftOutcome.Rejected));
            return provider.LastModel;
        }
        Check.That(await Send(null,false)==fast,"Cold routing promoted an unmeasured model.");
        for(int i=0;i<8;i++){await Send(fast,false);await Send(deep,true);}
        Check.That(await Send(null,true)==deep,"An eligible lower-cost quality improvement was ignored.");
        config[prefix+"Prose:Deep:ExpectedMs"]="5500";
        Check.That(await Send(null,false)==fast,"The promoted tier exceeded the deadline.");
        config[prefix+"Prose:Deep:ExpectedMs"]="800";
        config[prefix+"Prose:Deep:InputPerMillion"]="4";
        Check.That(await Send(null,false)==fast && provider.Calls==4,"A more expensive tier was promoted or retried.");
        var snapshot=executor.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
        var ranking=executor.Performance(snapshot);
        Check.That(snapshot.All(j=>j.Model is fast or deep) && ranking.All(m=>
            m.Tasks is [{Task:"Draft prose",Requests:>=8}]) && ranking.Single(m=>m.Tasks[0].Recommended).Model==deep,
            "Automatic work or task recommendations were attributed to the wrong model.");
        config[prefix+"Prose:Deep:InputPerMillion"]="2";
        Check.That(await Send(null,false,pinned:true)==fast && provider.Calls==5,
            "A reader-selected route was overridden by a learned recommendation.");

        // A different agent can use a smaller configured model on large but
        // non-sensitive inputs, provided both arms have matching evidence.
        config[prefix+"TargetUsd"]="0.20";
        config[prefix+"Reasoning:Fast:Model"]=fast;
        config[prefix+"Reasoning:Fast:ExpectedMs"]="800";
        config[prefix+"Reasoning:Fast:InputPerMillion"]="0.5";
        config[prefix+"Reasoning:Fast:OutputPerMillion"]="1";
        config[prefix+"Reasoning:Deep:Model"]=deep;
        config[prefix+"Reasoning:Deep:ExpectedMs"]="3000";
        config[prefix+"Reasoning:Deep:InputPerMillion"]="4";
        config[prefix+"Reasoning:Deep:OutputPerMillion"]="12";
        var clock=new Clock();
        var host=new AiExecutor(clock,predictions:new([model]));
        async Task<string?> Recall(string? seed=null,bool sensitive=false,int tokens=512)
        {
            var operation=job with {Operation=Guid.NewGuid()};
            using var work=new ReadingWork(operation,executor:host);
            using var grant=access.Authorize("owner",operation.Operation,25);
            var request=new AiRequest("Memory","Find connection",seed??"Hosted · automatic",
                ReadingPriority.Continuity,false) {MaxTokens=tokens};
            await host.ExecuteAsync(work,request,async ct=>
            {
                clock.Now+=TimeSpan.FromMilliseconds(seed==deep ? 3000 : 800);
                if (seed!=null)
                {
                    AiExecutionUsage.Record(30,40,seed==deep ? 3 : 1);
                    return true;
                }
                return (await client.AskStoryAsync(StoryTask.Reasoning,"Check.",
                    new { passage="A bell rang.",situations=new int[6],candidatePassage=sensitive?"Sensitive":null },tokens,ct))!=null;
            },default,r=>host.Assess(r.Job.Id,true));
            return provider.LastModel;
        }
        for (int i=0;i<8;i++){await Recall(fast);await Recall(deep);}
        Check.That(await Recall()==fast && await Recall(sensitive:true)==deep && await Recall(tokens:1800)==deep &&
            provider.Calls==8,"The contextual route did not protect sensitive or unfamiliar work.");
        var measured=host.Performance(host.Snapshot(job.Owner,job.ReadingId,job.EditionDigest))
            .Single(m=>m.Model==fast).Tasks.Single();
        Check.That(measured is {ComparedRoutes:1,ChangedRoutes:1,EstimatedSavingsCents:>0,
            EstimatedAvoidedUsd:.0009m,QualityAccuracy:1},
            "Strategy measurement confused an automatic switch with a probe or lost its judgment.");
        clock.Now+=TimeSpan.FromMinutes(31);
        Check.That(await Recall()==deep && provider.Calls==9,"Expired route evidence affected a later call.");
    }
}
