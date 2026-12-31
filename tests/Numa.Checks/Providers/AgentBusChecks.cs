using System.Text.Json;
using Numa.Intelligence;

namespace Numa.Checks;

internal static class AgentBusChecks
{
    private const string Private = "private-test-payload";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static ReadingJob Job() => new("participant", Guid.NewGuid(), 31, "edition", Guid.NewGuid());
    private sealed record Request(string Text) : IAgentQuestion<int>;
    private sealed record Consult(int Number) : IAgentQuestion<Answer>;
    private sealed record Answer(int Number, string Detail);
    private sealed record Announcement(string Text) : IAgentNotice;
    private sealed record Step<T> : IAgentQuestion<int>;
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal static async Task RunAsync()
    {
        await ConsultationAsync();
        await NotificationsAsync();
        await SubscriberPermissionsAsync();
        await CancellationAsync();
        await PermissionsAsync();
        await BoundariesAsync();
        await RecoveryAsync();
        await DeadlinesAsync();
        await StableIdsAsync();
        Check.That(AgentBus.Current == null && ReadingWork.Current == null, "A consultation escaped the operation.");
        Console.WriteLine("Passed typed consultations, broadcasts, budgets, cancellation, private traces and cleanup.");
    }

    private static async Task SubscriberPermissionsAsync()
    {
        var executor = new AiExecutor();
        using var work = new ReadingWork(Job(),executor:executor);
        using var bus = work.OpenAgents();
        int calls = 0;
        Task<int> Model() => ReadingWork.InferAsync("Prose writer","Draft",false,"fixture/reader",
            ReadingPriority.Foreground,token =>
            {
                Check.That(!token.CanBeCanceled, "An uncancellable foreground call changed its provider contract.");
                return Task.FromResult(Interlocked.Increment(ref calls));
            },default);
        bus.Subscribe<Announcement>(AgentRole.Prose, "New material", async (_,_,_) =>
        {
            Check.That(await Model() == 1, "The allowed subscriber lost its model slot.");
        },AgentRole.Orchestrator);
        bus.Subscribe<Announcement>(AgentRole.Memory, "New material",async (_,_,_) =>
        {
            await Check.ThrowsAsync<AgentDeclinedException>(() => Model(),
                "Another notification recipient inherited the writer's allowance.");
        },AgentRole.Orchestrator);
        Check.Throws<ArgumentException>(() => bus.AllowInference<Announcement>(1),
            "A blanket grant was allowed for a message with multiple recipients.");
        bus.AllowInference<Announcement>(AgentRole.Prose,1);
        await bus.PublishAsync(AgentRole.Orchestrator, new Announcement(Private));
        Check.That(calls == 1, "A notice triggered more than one permitted model request.");
    }

    private static async Task ConsultationAsync()
    {
        var job = Job();
        var clock = new Clock();
        var executor = new AiExecutor(clock);
        using var work = new ReadingWork(job, executor:executor);
        using var bus = work.OpenAgents();
        IReadOnlyList<AgentExchange> Trace() => executor.Activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
        var release = Signal();
        Task<Answer>? escaped = null;
        int calls = 0;
        bus.Handle<Request,int>(AgentRole.Director, "Plan the chapter", async (ctx, request, token) =>
        {
            Check.That(ctx.CanAsk(new Consult(7)) && !ctx.CanAsk(request),
                "The director must discover its scoped memory contact and reject a cycle.");
            Check.That(request.Text == Private && ctx.Identity == job && ctx.Sender == AgentRole.Orchestrator &&
                ctx.Role == AgentRole.Director && ctx.Parent == null && ctx.Chapter == 40, "Incorrect directing scope.");
            await Check.ThrowsAsync<AgentDeclinedException>(() =>
                bus.AskAsync(AgentRole.Orchestrator, new Request(Private)).AsTask(), "An agent impersonated its sender.");
            escaped = Task.Run(async () =>
            {
                await release.Task.WaitAsync(Limit);
                return await ctx.AskAsync(new Consult(0));
            });
            var answer = await ctx.AskAsync(new Consult(7));
            Check.That(answer.Detail == Private && AgentBus.Current == ctx, "The caller lost its answer or identity.");
            return answer.Number + 1;
        }, AgentRole.Orchestrator);
        bus.Handle<Consult,Answer>(AgentRole.Memory, "Consult memory", async (ctx, question, token) =>
        {
            Check.That(ctx.Parent?.Role == AgentRole.Director && ctx.Sender == AgentRole.Director &&
                ctx.Chapter == 40 && ctx.Identity == job, "The nested request changed chapter or scope.");
            Task<int> Model() => ReadingWork.InferAsync("Memory","Check citation",false,"fixture/reader",
                ReadingPriority.Committed, _ => { calls++; return Task.FromResult(question.Number * 2); }, token);
            int value = await Model();
            await Check.ThrowsAsync<AgentDeclinedException>(() => Model(), "The specialist exceeded its model allowance.");
            return new Answer(value, Private);
        }, AgentRole.Director);
        Check.Throws<ArgumentException>(() => bus.AllowInference<Consult>(9), "Unbounded inference allowance.");
        bus.AllowInference<Consult>(1);
        await Check.ThrowsAsync<AgentDeclinedException>(() => bus.AskAsync(AgentRole.Prose, new Request(Private)).AsTask(),
            "An unauthorized sender reached the director.");
        Check.Throws<InvalidOperationException>(() => bus.AllowInference<Request>(1), "Routes changed during delivery.");
        using (new ReadingWork(job with { Operation = Guid.NewGuid() }, executor:executor))
            await Check.ThrowsAsync<AgentDeclinedException>(() =>
                bus.AskAsync(AgentRole.Orchestrator, new Request(Private)).AsTask(), "A different operation reused a bus.");
        try
        {
            int result = await bus.AskAsync(AgentRole.Orchestrator, new Request(Private), chapter:40);
            Check.That(result == 15 && calls == 1 && AgentBus.Current == null, "The typed result did not reach its caller.");
        }
        finally { release.TrySetResult(); }
        await Check.ThrowsAsync<AgentDeclinedException>(() => escaped!.WaitAsync(Limit),
            "A continuation reused an agent context after return.");
        var trace = Trace();
        var parent = trace.Single(e => e.ParentId == null);
        var child = trace.Single(e => e.ParentId == parent.Id);
        var jobs = executor.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
        var health=executor.Activity.Health(job.Owner,job.ReadingId,job.EditionDigest);
        Check.That(health.Single(h=>h.Agent==parent.Recipient).Dependencies.Contains($"{child.Recipient} · Answered") &&
            health.Single(h=>h.Agent==child.Recipient).Progress>=2 &&
            executor.Activity.Health("stranger",job.ReadingId,job.EditionDigest).Count==0,
            "The supervisor missed a handoff, model progress or owner boundary.");
        Check.That(trace.Count == 2 && parent.Recipient == child.Sender && trace.All(e =>
            e.Kind == AgentExchangeKind.Question && e.Status == AgentExchangeStatus.Answered &&
            e.Revision == job.Revision && e.Chapter == 40 && e.FinishedAt >= e.StartedAt) &&
            jobs is [{ Status:AiJobStatus.Completed } task] && task.ExchangeId == child.Id &&
            !JsonSerializer.Serialize(new { trace, jobs }).Contains(Private),
            "Trace exposed content or lost the dependency between a model call and the requesting agent.");
        Check.That(executor.Activity.Snapshot("stranger",job.ReadingId,job.EditionDigest).Count == 0 &&
            executor.Activity.Snapshot(job.Owner,Guid.NewGuid(),job.EditionDigest).Count == 0 &&
            executor.Activity.Snapshot(job.Owner,job.ReadingId,"other").Count == 0,
            "Conversation metadata crossed a reading, owner or edition boundary.");
        await executor.ForgetAsync("stranger",job.ReadingId);
        Check.That(Trace().Count == 2, "Another owner erased the conversation.");
        await executor.ForgetAsync(job.Owner,job.ReadingId);
        Check.That(Trace().Count == 0 && executor.Snapshot(job.Owner,job.ReadingId,job.EditionDigest).Count == 0,
            "A forgotten reading left job or exchange history.");
    }

    private static async Task NotificationsAsync()
    {
        var job = Job();
        var clock = new Clock();
        var activity = new AgentActivity(clock);
        using var work = new ReadingWork(job);
        using var bus = new AgentBus(job,activity);
        IReadOnlyList<AgentExchange> Trace() => activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
        var both = Signal();
        var release = Signal();
        int entered = 0;
        async ValueTask Receive(AgentContext context, Announcement message, CancellationToken token)
        {
            Check.That(context.Sender == AgentRole.Orchestrator && context.Chapter == 41 && message.Text == Private,
                "The notification changed its sender, intended chapter or payload.");
            if (Interlocked.Increment(ref entered) == 2) both.TrySetResult();
            await release.Task.WaitAsync(Limit,token);
            Check.That(AgentBus.Current == context, "Concurrent notifications shared their handler context.");
        }
        bus.Subscribe<Announcement>(AgentRole.Prose,"Plan ready",Receive,AgentRole.Orchestrator);
        bus.Subscribe<Announcement>(AgentRole.Director,"Plan ready",Receive,AgentRole.Orchestrator);
        Check.Throws<InvalidOperationException>(() =>
            bus.Subscribe<Announcement>(AgentRole.Director,"Again",Receive,AgentRole.Orchestrator), "Duplicate subscriber.");
        await Check.ThrowsAsync<AgentDeclinedException>(() =>
            bus.PublishAsync(AgentRole.Memory,new Announcement(Private)).AsTask(), "An unapproved broadcast was delivered.");
        var sending = bus.PublishAsync(AgentRole.Orchestrator,new Announcement(Private),chapter:41).AsTask();
        try
        {
            await both.Task.WaitAsync(Limit);
            Check.That(!sending.IsCompleted && Trace().Count(e => e is
                { Kind:AgentExchangeKind.Notification, Status:AgentExchangeStatus.Waiting, FinishedAt:null }) == 2,
                "Independent subscribers must be running together before either one returns.");
        }
        finally { release.TrySetResult(); }
        await sending.WaitAsync(Limit);
        var trace = Trace();
        Check.That(entered == 2 && trace.Select(e => e.Recipient).Distinct().Count() == 2 &&
            trace.All(e => e.Status == AgentExchangeStatus.Delivered) && !JsonSerializer.Serialize(trace).Contains(Private),
            "An update was lost, repeated, or exposed its payload.");
        clock.Now = clock.Now.AddMinutes(31);
        Check.That(Trace().Count == 0, "Expired exchange metadata survived.");
    }

    private static async Task CancellationAsync()
    {
        var job = Job();
        var executor = new AiExecutor();
        using var work = new ReadingWork(job,executor:executor);
        using var bus = work.OpenAgents();
        var started = Signal();
        var release = Signal();
        bus.Handle<Request,int>(AgentRole.Director,"Consult a specialist",async (ctx,_,_) =>
            (await ctx.AskAsync(new Consult(1))).Number,AgentRole.Orchestrator);
        bus.Handle<Consult,Answer>(AgentRole.Memory,"Check a reference",async (_,_,_) =>
        {
            var result = await ReadingWork.InferAsync("Memory","Review evidence",false,"fixture/model",
                ReadingPriority.Committed,async token =>
                {
                    started.SetResult();
                    await release.Task.WaitAsync(token);
                    return 1;
                },default);
            return new Answer(result,Private);
        },AgentRole.Director);
        bus.AllowInference<Consult>(1);
        using var stop = new CancellationTokenSource();
        Task<int> Ask(CancellationToken token) => bus.AskAsync(AgentRole.Orchestrator,new Request(Private),token).AsTask();
        await Check.ThrowsAsync<OperationCanceledException>(() => Ask(new CancellationToken(true)),
            "A withdrawn request was admitted.");
        Check.That(!started.Task.IsCompleted && executor.Activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest).Count == 0,
            "Pre-cancellation contacted the provider or published an active consultation.");
        var running = Ask(stop.Token);
        try
        {
            await started.Task.WaitAsync(Limit);
            stop.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(() => running.WaitAsync(Limit),
                "The parent cancellation did not reach a nested model call with a default token.");
        }
        finally { release.TrySetResult(); }
        var trace = executor.Activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
        Check.That(trace.Count == 2 && trace.All(e => e.Status == AgentExchangeStatus.Cancelled) &&
            executor.Snapshot(job.Owner,job.ReadingId,job.EditionDigest) is [{ Status:AiJobStatus.Cancelled }],
            "Cancelled descendants remained active.");
    }

    private static async Task PermissionsAsync()
    {
        int invocations = 0;
        Task<int> Infer() => ReadingWork.InferAsync("Memory","Read",false,"fixture/model",ReadingPriority.Committed,
            _ => Task.FromResult(++invocations),default);
        var job = Job();
        using (var unowned = new AgentBus(job))
        {
            unowned.Handle<Request,int>(AgentRole.Memory,"Check",async (_,_,_) => await Infer(),AgentRole.Orchestrator);
            unowned.AllowInference<Request>(1);
            await Check.ThrowsAsync<AgentDeclinedException>(() =>
                unowned.AskAsync(AgentRole.Orchestrator,new Request(Private)).AsTask(), "Inference escaped the reading scope.");
        }
        using var work = new ReadingWork(job);
        var activity = new AgentActivity();
        using var bus = new AgentBus(job,activity);
        bus.Handle<Request,int>(AgentRole.Memory,"Check",async (_,_,_) => await Infer(),AgentRole.Orchestrator);
        bus.Handle<Consult,Answer>(AgentRole.Continuity,"Inspect",(_,_,_) => throw new IOException(Private),AgentRole.Orchestrator);
        await Check.ThrowsAsync<AgentDeclinedException>(() => bus.AskAsync(AgentRole.Orchestrator,new Request(Private)).AsTask(),
            "A deterministic handler obtained inference permission.");
        await Check.ThrowsAsync<IOException>(() => bus.AskAsync(AgentRole.Orchestrator,new Consult(0)).AsTask(),
            "The issuing handler did not receive its own failure.");
        var trace = activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
        Check.That(invocations == 0 && trace.Any(e => e.Status == AgentExchangeStatus.Declined) &&
            trace.Any(e => e.Status == AgentExchangeStatus.Failed) && !JsonSerializer.Serialize(trace).Contains(Private),
            "Denied inference ran or a failed exchange exposed the exception.");
    }

    private static async Task RecoveryAsync()
    {
        var job=Job();
        var clock=new Clock();
        var samples=new List<PredictionBatch>();
        var prediction=new PredictionEngine([new(PredictionTask.AgentLatency,new float[12],.25f,40,.1,.2)],
            samples.Add);
        var activity=new AgentActivity(clock,()=>prediction);
        var id=Guid.NewGuid();
        using var bus=new AgentBus(job,activity);
        var seen=new List<AgentContext>();
        var again=Signal();
        var finish=Signal();
        bus.Handle<Request,int>(AgentDirectory.EarlierExperience,async (ctx,_,ct)=>
        {
            seen.Add(ctx);
            if (seen.Count==1) throw new IOException(Private);
            again.TrySetResult();
            await finish.Task.WaitAsync(ct);
            return 29;
        });
        bus.BindMessage<Request>(AgentRole.Memory,id);
        Check.Throws<ArgumentException>(()=>bus.BindMessage<Consult>(AgentRole.Director,id),
            "The same message ID was bound twice.");
        AgentHealth Health()=>activity.Health(job.Owner,job.ReadingId,job.EditionDigest).Single();
        var response=bus.AskAsync(AgentRole.Prose,new Request(Private)).AsTask();
        try
        {
            await again.Task.WaitAsync(Limit);
            Check.That(Health() is {State:AgentState.Recovering,TimeoutMs:5000,Retries:1} &&
                seen.Count==2 && !ReferenceEquals(seen[0],seen[1]) && seen.All(c=>c.Id==id),
                "A safe retry lost the message ID, reused a context or ignored the learned deadline.");
            clock.Now+=TimeSpan.FromSeconds(2);
        }
        finally { finish.TrySetResult(); }
        Check.That(await response.WaitAsync(Limit)==29 && Health() is
            {State:AgentState.Healthy,Completed:1,Failed:0,Recovered:1,MeanRecoveryMs:2000} &&
            samples.Single(s=>s.Rows[0].Task==PredictionTask.AgentRetrySuccess).Rows[0].Label==1 &&
            samples.Single(s=>s.Rows[0].Task==PredictionTask.AgentFailure).Rows[0].Label==1 &&
            !JsonSerializer.Serialize(new{samples,health=Health()}).Contains(Private),
            "Recovery mislabeled a failure, lost timing or retained request data.");
        await Check.ThrowsAsync<AgentDeclinedException>(()=>bus.AskAsync(AgentRole.Prose,new Request(Private)).AsTask(),
            "A second send reused a bound delivery.");

        using var work=new ReadingWork(job,executor:new());
        using var billed=work.OpenAgents();
        int calls=0;
        billed.Handle<Request,int>(AgentDirectory.EarlierExperience,async (_,_,ct)=>
        {
            await ReadingWork.InferAsync("Memory","Review",false,"fixture/reader",ReadingPriority.Committed,
                _=>Task.FromResult(++calls),ct);
            throw new IOException(Private);
        });
        billed.AllowInference<Request>(1);
        await Check.ThrowsAsync<IOException>(()=>billed.AskAsync(AgentRole.Prose,new Request(Private)).AsTask(),
            "An uncertain paid response did not reach the caller.");
        Check.That(calls==1,"A model-capable handler repeated a paid call.");

        using var denied=new AgentBus(job,activity);
        denied.Handle<Request,int>(AgentDirectory.EarlierExperience,
            (_,_,_)=>throw new UnauthorizedAccessException(Private));
        await Check.ThrowsAsync<UnauthorizedAccessException>(()=>denied.AskAsync(AgentRole.Prose,new Request(Private)).AsTask(),
            "A refusal was silently ignored.");
        Check.That(Health().Failed==0 && activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest)
            .Any(s=>s.Status==AgentExchangeStatus.Declined && s.Attempts==1),
            "An access refusal was treated as an agent failure or retried.");

        using var effect=new AgentBus(job,activity);
        int notices=0;
        effect.Subscribe<Announcement>(AgentRole.Journal,"Notify",(_,_,_)=>
        {
            notices++;
            throw new IOException(Private);
        },AgentRole.Orchestrator);
        for (int i=0;i<3;i++)
            await Check.ThrowsAsync<IOException>(()=>effect.PublishAsync(AgentRole.Orchestrator,new Announcement(Private)).AsTask(),
                "The failed notice was silently accepted.");
        Check.That(notices==3 && activity.Health(job.Owner,job.ReadingId,job.EditionDigest)
            .Single(h=>h.Agent==AgentNames.Display(AgentRole.Journal)) is
            {State:AgentState.Unavailable,Failed:3,Retries:0,Reassign:true},
            "A notification repeated effects or consecutive failures did not signal reassignment.");
    }

    private sealed class DeadlineClock : TimeProvider
    {
        private sealed class Timer : ITimer
        {
            public bool Change(TimeSpan dueTime,TimeSpan period)=>throw new NotSupportedException();
            public void Dispose() { }
            public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
        }
        internal Action? Expire;
        internal DateTimeOffset Now=DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Now;
        public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)
        {
            Expire=()=>callback(state);
            return new Timer();
        }
    }

    private static async Task DeadlinesAsync()
    {
        var clock=new DeadlineClock();
        var job=Job();
        var activity=new AgentActivity(clock);
        using var bus=new AgentBus(job,activity);
        int calls=0;
        var started=Signal();
        var release=Signal();
        var late=Signal();
        bus.Handle<Request,int>(AgentDirectory.EarlierExperience,async (ctx,_,_)=>
        {
            calls++;
            started.TrySetResult();
            await release.Task;
            try { ctx.Check(); }
            catch (OperationCanceledException) { late.TrySetResult(); }
            return 7;
        });
        var result=bus.AskAsync(AgentRole.Prose,new Request(Private)).AsTask();
        AgentHealth Health()=>activity.Health(job.Owner,job.ReadingId,job.EditionDigest).Single();
        try
        {
            await started.Task.WaitAsync(Limit);
            Check.That(Health().State==AgentState.Busy,"A running handler was reported offline.");
            clock.Now+=TimeSpan.FromSeconds(31);
            Check.That(Health().State==AgentState.Unresponsive,"A handler missed its deadline without detection.");
            clock.Expire!();
            await Check.ThrowsAsync<TimeoutException>(()=>result.WaitAsync(Limit),"A late answer was accepted.");
        }
        finally { release.TrySetResult(); }
        await late.Task.WaitAsync(Limit);
        Check.That(result.IsFaulted && calls==1 && Health() is {Active:0,Failed:1,Retries:0} &&
            activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest) is [{TimedOut:true}],
            "An uncooperative handler overlapped a retry or rewrote the timeout.");
    }

    private static async Task StableIdsAsync()
    {
        var job=Job();
        var activity=new AgentActivity();
        using var oldBus=new AgentBus(job,activity);
        using var newBus=new AgentBus(job,activity);
        var id=Guid.NewGuid();
        var resume=Signal();
        oldBus.Handle<Request,int>(AgentRole.Memory,"Lookup",async (_,_,ct)=>
        {
            await resume.Task.WaitAsync(ct);
            return 1;
        },AgentRole.Journal);
        newBus.Handle<Request,int>(AgentRole.Memory,"Lookup",(_,_,_)=>ValueTask.FromResult(2),AgentRole.Journal);
        oldBus.BindMessage<Request>(AgentRole.Memory,id);
        newBus.BindMessage<Request>(AgentRole.Memory,id);
        var old=oldBus.AskAsync(AgentRole.Journal,new Request(Private)).AsTask();
        try
        {
            Check.That(await newBus.AskAsync(AgentRole.Journal,new Request(Private))==2,
                "A replacement scope lost its delivery.");
        }
        finally { resume.TrySetResult(); }
        await Check.ThrowsAsync<AgentDeclinedException>(()=>old.WaitAsync(Limit),"A superseded handler returned stale data.");
        Check.That(activity.Snapshot(job.Owner,job.ReadingId,job.EditionDigest) is
            [{Id:var stable,Status:AgentExchangeStatus.Answered,Attempts:2}] && stable==id,
            "An old completion overwrote the replacement's answer.");
    }

    private static async Task BoundariesAsync()
    {
        using var cycle = AgentBus.Offline();
        cycle.Handle<Request,int>(AgentRole.Director,"Direct",async (ctx,_,_) =>
            (await ctx.AskAsync(new Consult(0))).Number,AgentRole.Orchestrator,AgentRole.Memory);
        cycle.Handle<Consult,Answer>(AgentRole.Memory,"Recall",async (ctx,_,_) =>
            new Answer(await ctx.AskAsync(new Request(Private)),Private),AgentRole.Director);
        await Check.ThrowsAsync<AgentDeclinedException>(() => cycle.AskAsync(AgentRole.Orchestrator,new Request(Private)).AsTask(),
            "Recursive questions were allowed to loop.");
        using var deep = AgentBus.Offline();
        void Link<T,U>(AgentRole from,AgentRole to) => deep.Handle<Step<T>,int>(to,"Consult",
            (ctx,_,_) => ctx.AskAsync(new Step<U>()),from);
        Link<int,long>(AgentRole.Orchestrator,AgentRole.Director);
        Link<long,byte>(AgentRole.Director,AgentRole.Prose);
        Link<byte,bool>(AgentRole.Prose,AgentRole.Memory);
        Link<bool,double>(AgentRole.Memory,AgentRole.Social);
        Link<double,string>(AgentRole.Social,AgentRole.Continuity);
        Link<string,char>(AgentRole.Continuity,AgentRole.Characters);
        deep.Handle<Step<char>,int>(AgentRole.World,"End",(_,_,_)=>ValueTask.FromResult(1),AgentRole.Characters);
        Check.That(await deep.AskAsync(AgentRole.Director,new Step<long>()) == 1, "The sixth level was rejected.");
        await Check.ThrowsAsync<AgentDeclinedException>(() => deep.AskAsync(AgentRole.Orchestrator,new Step<int>()).AsTask(),
            "A seventh nested consultation bypassed the depth limit.");
        using var limited = AgentBus.Offline();
        int calls = 0;
        limited.Handle<Request,int>(AgentRole.Memory,"Recall",(_,_,_) => ValueTask.FromResult(++calls),AgentRole.Orchestrator);
        for (int i = 0; i < 64; i++) await limited.AskAsync(AgentRole.Orchestrator,new Request(Private));
        await Check.ThrowsAsync<AgentDeclinedException>(() =>
            limited.AskAsync(AgentRole.Orchestrator,new Request(Private)).AsTask(), "One sender exhausted the entire operation.");
        Check.That(calls == 64, "The over-budget call reached a handler.");
        using var total = AgentBus.Offline();
        total.Handle<Request,int>(AgentRole.Memory,"Recall",(ctx,_,_)=>ctx.AskAsync(new Step<int>()),AgentRole.Orchestrator);
        total.Handle<Step<int>,int>(AgentRole.Director,"Check",(_,_,_)=>ValueTask.FromResult(2),AgentRole.Memory);
        for (int i = 0; i < 48; i++) await total.AskAsync(AgentRole.Orchestrator,new Request(Private));
        await Check.ThrowsAsync<AgentDeclinedException>(() =>
            total.AskAsync(AgentRole.Orchestrator,new Request(Private)).AsTask(), "Nested senders bypassed the exchange cap.");
        using var billed = AgentBus.Offline();
        int dispatched=0;
        billed.Handle<Request,int>(AgentRole.Reviewer,"Review",async (_,_,_) =>
            await ReadingWork.InferAsync("Reviewer","Assess",false,"fixture/test",ReadingPriority.Foreground,
                _=>Task.FromResult(++dispatched),default),AgentRole.Prose);
        billed.AllowInference<Request>(1);
        for (int i=0;i<8;i++) await billed.AskAsync(AgentRole.Prose,new Request(Private));
        await Check.ThrowsAsync<AgentDeclinedException>(() =>
            billed.AskAsync(AgentRole.Prose,new Request(Private)).AsTask(), "A repeated request bypassed the model limit.");
        Check.That(dispatched==8,"The ninth model request reached a provider.");
    }
}
