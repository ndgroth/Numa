using System.Diagnostics;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Intelligence;

internal enum ReadingPriority { Foreground, Continuity, Committed, Reflection, Speculative }

// Each worker has a bounded queue. A selected turn overtakes pending
// background work and promotions preserve the original request.
internal sealed class ReadingWorkQueue(int capacity, int maxQueued=64)
{
    internal static readonly ReadingWorkQueue Local = new(1,512);
    private readonly Lock gate = new();
    private sealed class Lane(string owner)
    {
        internal string Owner { get; }=owner;
        internal LinkedList<TaskCompletionSource> Items { get; }=new();
    }

    // At each priority, take one request from an owner before rotating it
    // behind the others. Ordering inside each owner's lane stays FIFO.
    private sealed class Rotation
    {
        internal readonly LinkedList<Lane> Order=new();
        internal readonly Dictionary<string,LinkedListNode<Lane>> Owners=new(StringComparer.Ordinal);
        internal Lane LaneFor(string owner)
        {
            if (!Owners.TryGetValue(owner,out var node)) Owners[owner]=node=Order.AddLast(new Lane(owner));
            return node.Value;
        }
        internal void RemoveEmpty(Lane lane)
        {
            if (lane.Items.Count==0 && Owners.Remove(lane.Owner,out var node)) Order.Remove(node);
        }
        internal TaskCompletionSource Next()
        {
            var node=Order.First!;
            var lane=node.Value;
            var source=lane.Items.First!.Value;
            lane.Items.RemoveFirst();
            Order.RemoveFirst();
            if (lane.Items.Count==0) Owners.Remove(lane.Owner);
            else Order.AddLast(node);
            return source;
        }
    }
    private readonly Rotation[] queues = Enum.GetValues<ReadingPriority>().Select(_=>new Rotation()).ToArray();
    private readonly int maximum=capacity;
    private int limit=capacity;
    private int available = capacity;
    private int queued;

    internal int Limit { get { lock (gate) return limit; } }

    // Narrowing the lane never interrupts a running job. Negative availability
    // is repaid by completions before any more waiters are admitted.
    internal void SetLimit(int desired)
    {
        lock (gate)
        {
            int next=Math.Clamp(desired,1,maximum);
            available+=next-limit;
            limit=next;
            Resume();
        }
    }

    private void Resume()
    {
        while (available>0 && queued>0)
        {
            var ready=queues.First(q=>q.Order.Count>0);
            var next=ready.Next();
            available--;
            queued--;
            next.TrySetResult();
        }
    }

    internal async Task<T> RunAsync<T>(ReadingPriority priority, Func<Task<T>> work, CancellationToken token,
        string owner="",DraftPriority? selection=null)
    {
        token.ThrowIfCancellationRequested();
        if (priority!=ReadingPriority.Speculative) selection=null;
        LinkedListNode<TaskCompletionSource>? waiting = null;
        var foreground=queues[(int)ReadingPriority.Foreground];
        var rotation=queues[(int)priority];
        Lane? lane=null;
        // Move the existing waiter to the tail of its owner's foreground
        // lane. Do not duplicate the job, consume capacity twice or cut
        // ahead of an earlier click by the same reader.
        void Promote()
        {
            lock (gate)
            {
                if (waiting?.List==null || rotation==foreground) return;
                waiting.List.Remove(waiting);
                rotation.RemoveEmpty(lane!);
                rotation=foreground;
                lane=rotation.LaneFor(owner);
                lane.Items.AddLast(waiting);
            }
        }
        IDisposable? promotion=null;
        lock (gate)
        {
            if (available > 0) available--;
            else
            {
                if (queued >= maxQueued) throw new TimeoutException("The reading model is busy.");
                if (selection?.Selected==true) rotation=foreground;
                lane=rotation.LaneFor(owner);
                waiting = lane.Items.AddLast(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
                queued++;
                // Register before another slot can hand off to this waiter.
                if (rotation!=foreground) promotion=selection?.Observe(Promote);
            }
        }
        if (waiting != null)
        {
            using var subscription=promotion;
            using var registration = token.Register(() =>
            {
                lock (gate)
                {
                    if (waiting.List == null) return;
                    waiting.List.Remove(waiting);
                    rotation.RemoveEmpty(lane!);
                    queued--;
                    waiting.Value.TrySetCanceled(token);
                }
            });
            await waiting.Value.Task.ConfigureAwait(false);
        }
        try
        {
            token.ThrowIfCancellationRequested();
            return await work().ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
            {
                available++;
                Resume();
            }
        }
    }
}

// Fan out independent assessments over one immutable confirmed head. Workers
// return evidence, never write the reading. The caller merges at most once.
internal sealed record ReadingJob(string Owner, Guid ReadingId, int Revision, string EditionDigest, Guid Operation);

internal sealed class ReadingWork : IDisposable
{
    private static readonly AsyncLocal<ReadingWork?> Flow = new();
    private readonly AiExecutor? executor;
    private readonly string? selectedModel;
    private readonly Lock receiptLock=new();
    private readonly Dictionary<string,AiJobSnapshot> receipts=new(StringComparer.Ordinal);
    private readonly ReadingWork? previous;
    internal ReadingJob Identity { get; }
    internal PredictionEngine Predictions { get; }
    internal PerformanceOptimizer Optimizer { get; }=new();
    internal bool WaitedForDraft { get; set; }
    internal Action<SoundEstimate>? SoundReceipt { private get; init; }
    internal void RecordSoundEstimate(SoundEstimate estimate)=>SoundReceipt?.Invoke(estimate);
    internal void CacheResult(AgentRole agent,bool hit)=>executor?.RecordCache(Identity,agent,hit);
    internal ChapterPlan? Chapters { get; }
    internal static ReadingWork? Current => Flow.Value;
    // Per-operation concurrency. Independent readings never share a draft,
    // cancellation source, or this limit. Provider adapters also apply backpressure.
    internal ReadingWorkQueue HostedReviews { get; } = new(2);

    internal ReadingWork(ReadingJob identity, ChapterPlan? chapters = null,AiExecutor? executor=null,string? model=null,
        PredictionEngine? predictions=null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identity.Owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(identity.EditionDigest);
        if (identity.ReadingId == Guid.Empty || identity.Operation == Guid.Empty || identity.Revision < 0)
            throw new ArgumentException("Reading work needs a valid reading, revision and operation.");
        Identity = identity;
        Predictions = predictions ?? executor?.Predictions ?? PredictionEngine.Disabled;
        this.executor=executor;
        selectedModel=model;
        if (chapters != null && chapters.ReadingId == identity.ReadingId &&
            chapters.EditionDigest == identity.EditionDigest && chapters.Revision <= identity.Revision)
            Chapters = chapters;
        previous = Flow.Value;
        Flow.Value = this;
    }

    internal AgentBus OpenAgents(CancellationToken token=default) => new(Identity,executor?.Activity,token);

    private Action<int>? observeChain;
    private int finishedJobs;
    internal void CountJob(Action<int> finish)
    {
        Interlocked.CompareExchange(ref observeChain,finish,null);
        Interlocked.Increment(ref finishedJobs);
    }

    public void Dispose()
    {
        Flow.Value=previous;
        Interlocked.Exchange(ref observeChain,null)?.Invoke(finishedJobs);
    }

    internal void RecordDraft(bool approved,PreparedNarration? pending,bool revision=false)
    {
        if (pending!=null) pending.Verdict=approved;
        if (executor==null) return;
        AiJobSnapshot? draft;
        lock (receiptLock) draft=receipts.GetValueOrDefault("Prose writer");
        if (draft==null) return;
        executor.Report(draft.Id,approved ? DraftOutcome.Approved : DraftOutcome.Rejected,revision);
        if (approved && pending!=null) pending.Approved(executor,draft.Id);
    }

    // Capture the exact handler's completed request before a follow-up can
    // replace its receipt. Replays without a fresh inference have no label.
    internal Action<bool>? Quality(AgentRole role,string task)
    {
        if (executor is not {} host || AgentBus.Current is not {} current || current.Role!=role ||
            current.Identity!=Identity || !Predictions.Enabled(PredictionTask.ModelQuality)) return null;
        Guid id;
        lock (receiptLock)
        {
            var receipt=receipts.GetValueOrDefault(AgentNames.Display(role));
            if (receipt==null || receipt.Task!=task || receipt.ExchangeId!=current.Id ||
                receipt.Status!=AiJobStatus.Completed) return null;
            id=receipt.Id;
        }
        return positive=>host.Assess(id,positive);
    }

    internal static async Task<T> InferAsync<T>(string agent,string task,bool local,string? model,
        ReadingPriority priority,Func<CancellationToken,Task<T>> invoke,CancellationToken token,bool localWriter=false,
        DraftPriority? selection=null,int maxTokens=0,bool classification=false)
    {
        var caller=AgentBus.Current;
        caller?.TakeModelCall();
        using var linked=caller!=null && token.CanBeCanceled && token!=caller.Token
            ? CancellationTokenSource.CreateLinkedTokenSource(token,caller.Token) : null;
        if (linked!=null) token=linked.Token;
        else if (caller!=null && (caller.HasCallerCancellation || priority!=ReadingPriority.Foreground)) token=caller.Token;
        else if (caller!=null && token==caller.Token) token=default;
        if (priority==ReadingPriority.Speculative && !local)
            throw new InvalidOperationException("Speculative model work must be local.");
        if (Current is not { executor:{ } executor } issuer)
            return local ? await ReadingWorkQueue.Local.RunAsync(priority,()=>invoke(token),token,selection:selection) : await invoke(token);
        // A nested specialist owns its execution and cancellation. Direct
        // requests outside a consultation keep their supplied service name.
        if (caller!=null) agent=AgentNames.Display(caller.Role);
        if (priority==ReadingPriority.Committed)
        {
            // A review finishes its requester's work in the same lane.
            var lane=caller is {Role:AgentRole.Reviewer} ? AgentNames.Display(caller.Sender) : agent;
            priority=lane switch
            {
                "Memory" or "Continuity editor"=>ReadingPriority.Continuity,
                "Character journal" or "Literary director"=>ReadingPriority.Reflection,
                _=>priority
            };
        }
        var route=local ? LocalLabel(model) : model ?? issuer.selectedModel ?? "Hosted · automatic";
        string? dependency=null;
        lock (issuer.receiptLock)
        {
            var previous=issuer.receipts.GetValueOrDefault(agent);
            if (previous?.ExchangeId!=caller?.Id) previous=null;
            if (previous!=null)
            {
                if (previous.Status==AiJobStatus.Cancelled) throw new OperationCanceledException();
                if (previous.Status==AiJobStatus.Completed) dependency=previous.Task;
            }
            else if (caller?.Parent is { } parent &&
                issuer.receipts.TryGetValue(AgentNames.Display(parent.Role),out var request) &&
                request.ExchangeId==parent.Id && request.Status==AiJobStatus.Completed) dependency=request.Task;
            else if (agent=="Character journal" && issuer.receipts.TryGetValue("Memory",out var memory) &&
                memory.Status==AiJobStatus.Completed) dependency="Memory review";
            else if (caller==null && agent=="Narrative reviewer" && issuer.receipts.TryGetValue("Prose writer",out var prose) &&
                prose.Status==AiJobStatus.Completed) dependency=prose.Task;
            task=agent switch
            {
                "Memory"=>previous==null ? "Find connection" : "Review connection",
                "Character journal"=>previous==null ? "Write reflection" : "Review reflection",
                "Literary director"=>previous==null ? "Guide the passage" : "Review direction",
                "Narrative reviewer" when caller?.Sender==AgentRole.Journal=>"Review reflection",
                "Narrative reviewer" when caller?.Sender==AgentRole.Director=>"Review direction",
                "Narrative reviewer" when caller?.Sender==AgentRole.Continuity=>"Review correction",
                _=>task
            };
        }
        void Receive(AiCompletion<T> reply)
        {
            caller?.Progress();
            if (reply.Job.Status==AiJobStatus.Cancelled) caller?.Withdraw();
            // Only keep the receipt within the issuing operation. The return
            // value goes directly back to the agent's typed await continuation.
            lock (issuer.receiptLock) issuer.receipts[agent]=reply.Job;
        }
        return await executor.ExecuteAsync(issuer,new(agent,task,route,priority,local,dependency,localWriter)
            { Selection=selection,MaxTokens=maxTokens,Classification=classification },invoke,token,Receive);
    }

    internal bool UseClassifier(AgentRole agent,string reader,string candidate,int maxTokens) =>
        executor!=null && LocalLabel(reader)!=LocalLabel(candidate) &&
        executor.UseClassifier(AgentNames.Display(AgentBus.Current?.Role ?? agent),
            agent==AgentRole.Memory ? "Find connection" : "Assess interaction",
            LocalLabel(reader),LocalLabel(candidate),maxTokens,Predictions);

    internal static string LocalLabel(string? model) =>
        string.IsNullOrWhiteSpace(model) || model.Contains("://",StringComparison.Ordinal)
            ? "Local" : "Local · "+Path.GetFileName(model);

    internal static async Task<T> OptionalAsync<T>(string role, Func<Task<T>> work, T fallback, CancellationToken token)
    {
        using var activity = StoryMetrics.Start("reading-review")?.SetTag("role",role)
            ?.SetTag("reading",Current?.Identity.ReadingId)?.SetTag("revision",Current?.Identity.Revision);
        try
        {
            token.ThrowIfCancellationRequested();
            return await work().ConfigureAwait(false);
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is
            AiCreditsException or AgentDeclinedException or HttpRequestException or IOException or InvalidDataException or TimeoutException
            or System.Text.Json.JsonException or OperationCanceledException)
        {
            if (ex is HttpRequestException or TimeoutException or IOException)
                AiExecutionUsage.Unavailable();
            activity?.SetStatus(ActivityStatusCode.Error);
            return fallback;
        }
    }
}
