using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

// Keep measured queue time separate from the hypothetical reading intervals.
// No published editions, provider settings, user accounts or files are read.
internal static class ServiceLoadTrial
{
    private const string Model="fixture-local";
    private const int Capacity=512, Slots=4;
    private static readonly string[] Actions=["first","second","third","fourth"];
    private static readonly GenerationSettings Settings=new(GenerationMode.FullyDynamic,1,1)
        { Model=ReadingModelOption.LocalId,PrepareChoices=true };
    private sealed record Seat(string Owner,Guid Id,string Digest,int Revision=1);
    private sealed record Query(Seat Seat,string Action);

    private sealed class ModelStub(bool hold=false,bool delay=false) : IStoryProvider
    {
        internal readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly ConcurrentQueue<string> Calls=[];
        public bool Enabled => true;
        public bool UsesLocalWriting => true;
        public string LocalWritingModel => Model;
        public async Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            var query=(Query)input;
            var job=ReadingWork.Current?.Identity;
            Check.That(job!=null && job.Owner==query.Seat.Owner && job.ReadingId==query.Seat.Id &&
                job.EditionDigest==query.Seat.Digest && job.Operation!=Guid.Empty && job.Revision==query.Seat.Revision &&
                task==StoryTask.Prose,"A provider call crossed an operation, owner, reading or book.");
            Calls.Enqueue(query.Action);
            Started.TrySetResult();
            if (hold) await Release.Task.WaitAsync(cancellationToken);
            if (delay) await Task.Delay(1,cancellationToken);
            Check.That(ReadingWork.Current?.Identity==job,"The provider lost the reading after an await.");
            return JsonSerializer.SerializeToElement(query);
        }
    }

    private static async Task Request(AiExecutor executor,ModelStub model,Seat seat,string action,ReadingPriority priority,
        CancellationToken token,PreparedNarration? draft=null)
    {
        var job=new ReadingJob(seat.Owner,seat.Id,seat.Revision,seat.Digest,Guid.NewGuid());
        using var work=new ReadingWork(job,executor:executor,model:Model);
        var input=new Query(seat,action);
        Task<JsonElement?> Send() => ReadingWork.InferAsync("Prose writer","Fixture request",true,Model,priority,
            ct=>model.AskAsync(StoryTask.Prose,"fixture",input,32,ct),token,localWriter:true,selection:draft?.Priority);
        var answer=draft==null ? await Send() : await draft.ResolveAsync(StoryTask.Prose,"fixture",input,32,Send,
            priority==ReadingPriority.Speculative ? token : default);
        Check.That(answer?.Deserialize<Query>()==input && ReadingWork.Current?.Identity==job,
            "The selected result belonged to a different person, edition, action or reading.");
        if (priority==ReadingPriority.Speculative) work.RecordDraft(true,draft);
    }

    internal static async Task RunAsync(int readers)
    {
        if (readers is <20 or >1000) throw new ArgumentOutOfRangeException(nameof(readers));
        using var guard=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var seats=Enumerable.Range(0,readers).Select(i=>new Seat($"reader-{i}",Guid.NewGuid(),
            i%2==0 ? "fixture-river" : "fixture-orchard")).ToArray();
        await ProbeAsync(seats[0],seats[1],guard.Token);
        Console.WriteLine($"In-memory executor trial · {readers} readers · two synthetic editions · {Slots} local slots · cap {Capacity}");
        Console.WriteLine("Passed gated priority, per-owner rotation, scope isolation, saturation and cancellation.");
        await BurstAsync(seats,guard.Token);
        Console.WriteLine("Reuse projection per independent reading with an idle queue. Assumed 4 s per draft, 3.5 s cold start, 0.2 s debounce.");
        Console.WriteLine("Only complete drafts that fit the simulated dwell are launched. Calls use the local stub and real preparation cache.");
        Console.WriteLine($"No prefetch · {readers} selected calls · none avoided or discarded · modeled wait cold 7.5 s / warm 4.0 s");
        foreach (bool warm in new[] { false,true })
            foreach (int seconds in new[] { 0,5,15,30 }) await DwellAsync(seats,warm,seconds,guard.Token);
        await AdaptAsync(seats[0],guard.Token);
        Check.That(ReadingWork.Current==null,"The load trial retained a reading context.");
        Console.WriteLine("No model, network, database or payment service used. Real spend 0. Call counts are a work comparison only.");
    }

    private static async Task ProbeAsync(Seat a,Seat b,CancellationToken token)
    {
        var model=new ModelStub(hold:true);
        var executor=new AiExecutor(capacity:8);
        var sibling=a with { Id=Guid.NewGuid() };
        Task Queue(Seat seat,string action,ReadingPriority priority=ReadingPriority.Foreground) =>
            Request(executor,model,seat,action,priority,token);
        var gate=Queue(a,"gate");
        var spare=Queue(a,"optional",ReadingPriority.Speculative);
        var confirmed=Queue(b,"committed",ReadingPriority.Committed);
        var cancel=Queue(b,"cancel",ReadingPriority.Speculative);
        var first=Queue(a,"first");
        var second=Queue(sibling,"second");
        var other=Queue(b,"other");
        var third=Queue(a,"third");
        try
        {
            await Check.ThrowsAsync<TimeoutException>(()=>Queue(a,"overload"),"The admission cap was ignored.");
            var waiting=executor.Snapshot(b.Owner,b.Id,b.Digest).Single(s=>s.Priority=="Preparation");
            Check.That(!await executor.CancelAsync(a.Owner,b.Id,b.Digest,waiting.Id) &&
                !await executor.CancelAsync(b.Owner,b.Id,a.Digest,waiting.Id) &&
                !await executor.CancelAsync(b.Owner,a.Id,b.Digest,waiting.Id) &&
                executor.Snapshot(a.Owner,b.Id,b.Digest).Count==0 &&
                executor.Snapshot(a.Owner,a.Id,b.Digest).Count==0 &&
                executor.Snapshot(a.Owner,sibling.Id,a.Digest).Count==1 &&
                await executor.CancelAsync(b.Owner,b.Id,b.Digest,waiting.Id),
                "A queued job escaped its owner, reading or edition.");
            await Check.ThrowsAsync<OperationCanceledException>(()=>cancel.WaitAsync(token),"A cancelled job survived.");
        }
        finally { model.Release.TrySetResult(); }
        await Task.WhenAll(gate,spare,confirmed,first,second,other,third).WaitAsync(token);
        Check.That(model.Calls.SequenceEqual(["gate","first","other","second","third","committed","optional"]) &&
            executor.ActiveCount==0,"Owner rotation, per-owner FIFO or foreground priority was lost.");
        var paused=new ModelStub(hold:true);
        var running=Request(executor,paused,b,"in flight",ReadingPriority.Speculative,token);
        await paused.Started.Task.WaitAsync(token);
        var current=executor.Snapshot(b.Owner,b.Id,b.Digest).Single(s=>s.Status==AiJobStatus.Running);
        Check.That(await executor.CancelAsync(b.Owner,b.Id,b.Digest,current.Id),"The running draft did not accept cancellation.");
        await Check.ThrowsAsync<OperationCanceledException>(()=>running.WaitAsync(token),"A cancelled response was returned.");
        Check.That(executor.ActiveCount==0,"Cancellation retained a busy worker.");
    }

    private static async Task BurstAsync(Seat[] seats,CancellationToken token)
    {
        var executor=new AiExecutor(capacity:Capacity,localSlots:Slots);
        var warmup=new ModelStub();
        foreach (var seat in seats.Take(8))
            await Request(executor,warmup,seat,"warmup",ReadingPriority.Foreground,token);
        var model=new ModelStub(hold:true,delay:true);
        var started=new long[seats.Length];
        var latencies=new double[seats.Length];
        var retry=new List<int>();
        var collections=Enumerable.Range(0,3).Select(GC.CollectionCount).ToArray();
        long allocated=GC.GetTotalAllocatedBytes(),heap=GC.GetTotalMemory(false);
        var wall=Stopwatch.StartNew();
        async Task Submit(int i,bool replay=false)
        {
            if (!replay) started[i]=Stopwatch.GetTimestamp();
            try { await Request(executor,model,seats[i],"selected",ReadingPriority.Foreground,token); }
            catch (TimeoutException) when (!replay)
            {
                lock (retry) retry.Add(i);
                return;
            }
            latencies[i]=Stopwatch.GetElapsedTime(started[i]).TotalMilliseconds;
        }
        var batch=Enumerable.Range(0,seats.Length).Select(i=>Submit(i)).ToArray();
        // Launch a single reproducible burst. Retry overflow only after the
        // admitted jobs have drained. A reader's timing includes that wait.
        int admitted=executor.ActiveCount;
        model.Release.TrySetResult();
        await Task.WhenAll(batch).WaitAsync(token);
        await Task.WhenAll(retry.Order().Select(i=>Submit(i,true))).WaitAsync(token);
        wall.Stop();
        long used=GC.GetTotalAllocatedBytes()-allocated,change=GC.GetTotalMemory(false)-heap;
        Check.That(admitted==Math.Min(seats.Length,Capacity) && retry.Count==seats.Length-admitted &&
            model.Calls.Count==seats.Length && executor.ActiveCount==0,"The selected burst lost or duplicated work.");
        var gc=string.Join("/",collections.Select((n,i)=>GC.CollectionCount(i)-n));
        Array.Sort(latencies);
        double Percentile(double p) => latencies[(int)Math.Ceiling(latencies.Length*p)-1];
        Console.WriteLine(FormattableString.Invariant(
            $"Measured burst · 1 ms requested stub delay · {retry.Count} overflow retries · wall {wall.Elapsed.TotalSeconds:F3} s · {seats.Length/wall.Elapsed.TotalSeconds:F1} completions/s · p50/p95/p99 {Percentile(.50):F2}/{Percentile(.95):F2}/{Percentile(.99):F2} ms"));
        Console.WriteLine(FormattableString.Invariant(
            $"Process managed memory · {used/1048576d:F2} MiB allocated · heap delta {change/1048576d:F2} MiB · GC gen 0/1/2 {gc}"));
    }

    private static async Task AdaptAsync(Seat seat,CancellationToken token)
    {
        var executor=new AiExecutor(localSlots:Slots);
        executor.Scheduler.Measured(Model,4000);
        var model=new ModelStub();
        int hits=0,prepared=0;
        var limits=new List<int>();
        const int steps=12;
        // First the reader prefers the last suggestion. Later the first
        // suggestion becomes reliable. Use fresh requests at every step.
        for (var revision=1;revision<=steps;revision++)
        {
            var use=executor.RecentUse(seat.Owner,seat.Id,seat.Digest,Model);
            int limit=executor.Scheduler.Forecast(seat.Owner,seat.Id,Model,30000,4,false,0,
                null,null,null,false,use).Choices;
            limits.Add(limit);
            string[] menu=Actions.Select(id=>id+revision).ToArray();
            string chosen=revision<=5 ? menu[^1] : menu[0];
            var current=seat with {Revision=revision};
            var queue=new ReadingPreparation();
            var key=new ReadingPreparation.Position(seat.Owner,seat.Id,revision,seat.Digest,Settings,Model,null,null);
            try
            {
                await queue.StartAsync(key,menu,(id,draft,ct)=>
                    Request(executor,model,current,id,ReadingPriority.Speculative,ct,draft),limit,executor:executor).WaitAsync(token);
                queue.Select(seat.Id,revision,chosen);
                var match=await queue.TakeAsync(key,chosen);
                if (match!=null) hits++;
                prepared+=limit;
                await Request(executor,model,current,chosen,ReadingPriority.Foreground,token,match);
            }
            finally { queue.Cancel(); }
        }
        Check.That(limits.Take(3).SequenceEqual([4,4,2]) && limits.Contains(1) && limits[^1]>1 &&
            model.Calls.Count==prepared+steps-hits && executor.ActiveCount==0,
            "The local scheduler missed a change in actual preparation reuse.");
        Console.WriteLine($"Adaptive 12-turn example · draft limits {string.Join(",",limits)} · {hits} hits · " +
            $"{model.Calls.Count} calls vs {steps*4} at full preparation, {steps} on demand");
        await executor.ForgetAsync(seat.Owner,seat.Id);
    }

    private static async Task DwellAsync(Seat[] seats,bool warm,int seconds,CancellationToken token)
    {
        const int draftMs=4000;
        int startup=warm ? 0 : 3500;
        var executor=new AiExecutor(capacity:Capacity,localSlots:Slots);
        if (warm) executor.Scheduler.Measured(Model,draftMs);
        var model=new ModelStub();
        int avoided=0,prepared=0;
        async Task PlayAsync(Seat seat,int index)
        {
            var forecast=executor.Scheduler.Forecast(seat.Owner,seat.Id,Model,seconds*1000,4,false,0,null,null,null,false);
            int limit=Math.Min(forecast.Choices,Math.Max(0,(seconds*1000-startup-200)/draftMs));
            var queue=new ReadingPreparation();
            var position=new ReadingPreparation.Position(seat.Owner,seat.Id,1,seat.Digest,Settings,Model,null,null);
            var action=Actions[index%Actions.Length];
            try
            {
                if (limit>0)
                    await queue.StartAsync(position,Actions,async (id,draft,ct)=>
                    {
                        await Request(executor,model,seat,id,ReadingPriority.Speculative,ct,draft);
                        Interlocked.Increment(ref prepared);
                    },limit,executor:executor).WaitAsync(token);
                queue.Select(seat.Id,1,action);
                var ready=await queue.TakeAsync(position,action);
                if (ready!=null) Interlocked.Increment(ref avoided);
                Check.That((ready!=null)==(index%Actions.Length<limit),"Prepared drafts escaped the selected menu position.");
                await Request(executor,model,seat,action,ReadingPriority.Foreground,token,ready);
                if (index<Actions.Length)
                {
                    var use=executor.RecentUse(seat.Owner,seat.Id,seat.Digest,Model);
                    Check.That(use.Reused==(ready==null ? 0 : 1) && use.Reused+use.Discarded==limit,
                        "The measured preparation ledger did not match the replayed and discarded drafts.");
                }
            }
            finally { queue.Cancel(); }
        }
        // Bound simultaneous active jobs even when all selections miss.
        foreach (var slice in Enumerable.Range(0,seats.Length).Chunk(256))
            await Task.WhenAll(slice.Select(i=>PlayAsync(seats[i],i))).WaitAsync(token);
        int selected=seats.Length-avoided,discarded=prepared-avoided;
        Check.That(model.Calls.Count==prepared+selected && discarded>=0 && executor.ActiveCount==0,
            "A cache hit started a second inference, or unused work was omitted.");
        double wait=(selected*draftMs+(prepared==0 ? selected*startup : 0))/(1000d*seats.Length);
        Console.WriteLine(FormattableString.Invariant(
            $"{(warm ? "Warm" : "Cold")} {seconds,2}s · {selected} selected + {prepared} prepared · {avoided} avoided, {discarded} discarded · {model.Calls.Count/(double)seats.Length:F2}× calls · mean modeled wait {wait:F2} s"));
    }
}
