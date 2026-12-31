using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Numa.Core;

namespace Numa.Web.Services;

// No request service, account principal, model or credit authorization is
// captured by a worker. Only a bounded projection of a successful save enters
// this queue. A superseding turn replaces the pending input, never the draft.
public sealed class ChapterPlanning : IAsyncDisposable
{
    private const int Capacity = 512;
    private const int IdleCapacity = 32;
    private const int OwnerCapacity = 32;
    private const int OwnerIdleCapacity = 4;
    private readonly record struct Key(string Owner, Guid Id, string Digest);
    private sealed record Work(ReadingJob Job, BookEdition Edition, SavedRun Save, bool Extend=false)
    {
        // A cold start can inspect the existing confirmed head without
        // retaining an entire reading in the waiting or idle queue.
        internal WeakReference<SavedRun>? Journal { get; init; }
    }
    private sealed record PlanReady(ChapterPlan Plan, Guid? Version) : IAgentNotice;
    private sealed class Slot(Key key)
    {
        internal readonly Key Key = key;
        internal Work? Latest;
        internal ChapterPlan? Ready;
        internal Guid? StoredVersion;
        internal ChapterPlan? Carry;
        internal TaskCompletionSource? Drain;
        internal ITimer? Delay;
        internal CancellationTokenSource? Sweep;
        internal bool Continue;
        internal int SkippedSweeps;
        internal int? Deferred;
        internal long Used;
    }

    private readonly IChapterPlanStore store;
    private readonly ILogger<ChapterPlanning>? logger;
    private readonly IChapterWorkStore? pending;
    private readonly bool external;
    private readonly AgentActivity? activity;
    private readonly AiExecutor? executor;
    private readonly InferenceResources? resources;
    private readonly TimeSpan sweepDelay;
    private readonly Lock gate = new();
    private readonly CancellationTokenSource stop = new();
    private readonly Dictionary<Key,Slot> slots = [];
    // One dispatch per owner before rotating it behind the other readers.
    // An updated head keeps its existing place in the owner's lane.
    private readonly Channel<string> queue = Channel.CreateBounded<string>(Capacity);
    private readonly Dictionary<string,Queue<Slot>> lanes = new(StringComparer.Ordinal);
    private int queued;
    private readonly Task[] workers;
    private long clock;

    public ChapterPlanning(IChapterPlanStore store, ILogger<ChapterPlanning>? logger = null,
        IChapterWorkStore? pending = null, AiCreditAccess? credits = null, ChapterExecutionOptions? options=null)
    {
        this.store = store;
        this.logger = logger;
        this.pending = pending;
        external=options is { External:true,Worker:false };
        activity = credits?.Executor.Activity;
        executor = credits?.Executor;
        resources = credits?.Resources;
        sweepDelay=options?.SweepDelay ?? TimeSpan.FromSeconds(15);
        using (ExecutionContext.SuppressFlow())
            workers = external ? [] : [Task.Run(ProcessAsync),Task.Run(ProcessAsync)];
    }

    public static bool Eligible(BookEdition book,SavedRun save) =>
        save.Generation is {ReconcilePassages:true} settings && settings.Valid() &&
        save.State is { Branch:null, Revision: >= 0 } state && state.Id != Guid.Empty && state.BookId == book.Id &&
        state.Edition == book.Edition && ReadingWorld.Position(state) < 0 &&
        book.FindScene(state.SceneId) is { Ending:false } scene && ChapterPlan.Supported(book,scene) &&
        save.Moments.LastOrDefault() is { Detour:null,ReadThrough:null } last &&
        last.SceneId == scene.Id && last.Minute == state.Minute;

    // Publishing can succeed just before the acknowledgement fails. Only an
    // idle, validated version for this exact owner and head can settle redelivery.
    internal bool Completed(string owner,Guid id,string digest,int revision)
    {
        lock (gate) return slots.GetValueOrDefault(new(owner,id,digest)) is
            { Ready: { Expandable:false } ready, Latest:null, Carry:null } && ready.Revision == revision;
    }

    internal string Coverage(string owner,Guid id,string digest,int revision,ChapterPlan? fallback=null)
    {
        lock (gate)
        {
            var slot=slots.GetValueOrDefault(new(owner,id,digest));
            if (slot?.Deferred==revision) return "Deferred";
            var plan=slot?.Ready ?? (external ? fallback : null);
            if (plan?.ReadingId==id && plan.EditionDigest==digest && plan.Revision==revision)
                return plan.Expandable ? "Partial" : plan.Capped ? "At capacity" : "Complete";
            if (slot?.Latest==null && (queued>=Capacity || OwnerFull(owner))) return "Deferred";
            return "Waiting";
        }
    }

    internal ChapterPlan? Current(ReadingJob job, BookEdition book, SavedRun save)
    {
        if (job.EditionDigest != save.EditionDigest || !Eligible(book,save)) return null;
        ChapterPlan? plan;
        lock (gate) plan = slots.GetValueOrDefault(new(job.Owner,job.ReadingId,job.EditionDigest))?.Ready;
        return plan?.Compatible(book,save.State,job) == true ? plan : null;
    }

    // A worker on another host may have finished since the last page opened.
    // The target reading remains playable even if that worker is unavailable.
    internal async ValueTask<ChapterPlan?> ForTurnAsync(ReadingJob job,BookEdition book,SavedRun save,
        CancellationToken token=default)
    {
        var local=Current(job,book,save);
        if (!external || local?.Revision==job.Revision || job.ReadingId!=save.State.Id ||
            job.EditionDigest!=save.EditionDigest || !Eligible(book,save)) return local;
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMilliseconds(500));
        try
        {
            var value=await store.LoadChapterPlanAsync(job.Owner,job.ReadingId,job.EditionDigest,limit.Token);
            token.ThrowIfCancellationRequested();
            if (value is not { Data.Length:>0 and <=StoredChapterPlan.MaximumBytes } ||
                value.Revision>job.Revision) return local;
            var restored=JsonSerializer.Deserialize<ChapterPlan>(value.Data,JsonSerializerOptions.Web);
            if (restored==null || restored.Revision!=value.Revision || !restored.Compatible(book,save.State,job))
                return local;
            return restored;
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is System.Data.Common.DbException or
            JsonException or IOException or TimeoutException or OperationCanceledException or KeyNotFoundException)
        {
            return local;
        }
    }

    internal void Forget(string owner,Guid id)
    {
        lock (gate)
            foreach (var key in slots.Keys.Where(k => k.Owner == owner && k.Id == id).ToArray())
                Remove(key);
    }

    private static void CancelSweep(Slot slot)
    {
        slot.Delay?.Dispose();
        slot.Delay=null;
        slot.Continue=false;
        if (slot.Sweep is { } running) _=running.CancelAsync();
    }

    private void Remove(Key key)
    {
        if (!slots.Remove(key,out var slot)) return;
        CancelSweep(slot);
        Finish(slot);
    }

    private bool OwnerFull(string owner) =>
        slots.Values.Count(s=>s.Key.Owner==owner && s.Drain!=null)>=OwnerCapacity;

    private bool Enqueue(Slot slot)
    {
        if (queued>=Capacity || stop.IsCancellationRequested) return false;
        var owner=slot.Key.Owner;
        if (!lanes.TryGetValue(owner,out var lane))
        {
            if (!queue.Writer.TryWrite(owner)) return false;
            lanes.Add(owner,lane=new());
        }
        lane.Enqueue(slot);
        queued++;
        return true;
    }

    private Slot Dequeue(string owner)
    {
        var lane=lanes[owner];
        var slot=lane.Dequeue();
        queued--;
        if (lane.Count==0) lanes.Remove(owner);
        else queue.Writer.TryWrite(owner);
        return slot;
    }

    internal void Schedule(string owner,PublishedBook book,StoredRun row)
    {
        if (external) return;
        var save = row.Save;
        var state = save.State;
        if (book.Digest != save.EditionDigest || string.IsNullOrWhiteSpace(owner)) return;
        var key = new Key(owner,state.Id,book.Digest);
        var eligible = Eligible(book.Book,save);
        lock (gate)
        {
            if (stop.IsCancellationRequested) return;
            slots.TryGetValue(key,out var slot);
            var resume=slot is { Latest:null,Ready:{ Expandable:true } plan } && plan.Revision==row.Revision;
            if (slot?.Latest?.Job.Revision>=row.Revision || slot?.Carry?.Revision>row.Revision ||
                !resume && slot?.Ready?.Revision>=row.Revision) return;
            if (!eligible)
            {
                if (slot != null) Remove(key);
                return;
            }
            if (slot?.Drain==null && OwnerFull(owner)) return;
            if (slot == null)
            {
                if (slots.Count >= Capacity)
                {
                    if (slots.Values.Where(s => s.Drain == null).MinBy(s => s.Used) is not { } idle) return;
                    Remove(idle.Key);
                }
                slots[key] = slot = new(key);
            }
            slot.Used = ++clock;
            bool asleep=slot.Delay!=null;
            CancelSweep(slot);
            slot.Deferred=null;
            if (!resume) slot.SkippedSweeps=0;
            slot.Latest = new(new(owner,state.Id,row.Revision,book.Digest,Guid.NewGuid()),book.Book,Window(save),resume)
            {
                Journal=save.Moments.Count>JournalWindow.Limit && save.Moments.Count==state.Revision+1 ? new(save) : null
            };
            if (slot.Drain != null && !asleep) return;
            slot.Drain ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!Enqueue(slot)) Defer(slot);
        }
    }

    private static SavedRun Window(SavedRun save)
    {
        var state = save.State;
        var turns = Math.Min(state.Turns.Count,JournalWindow.Limit);
        var count = Math.Min(save.Moments.Count,JournalWindow.Limit);
        return new(new Reading
        {
            Id = state.Id, BookId = state.BookId, Edition = state.Edition, SceneId = state.SceneId,
            ScenarioId=state.ScenarioId,
            Minute = state.Minute, Revision = state.Revision, Environment = state.Environment,
            Facts = state.Facts, PersonalItems = state.PersonalItems, SituationHistory = state.SituationHistory,
            CharacterMemories=state.CharacterMemories.TakeLast(JournalWindow.Limit)
                .Where(m=>!m.Confidential && m.ItemId!=null && m.CharacterId==save.Moments[^1].ViewpointId &&
                    m.Revision<=state.Revision).ToList(),
            Progress=state.Progress,
            Turns = state.Turns.GetRange(state.Turns.Count-turns,turns)
        },save.EditionDigest,save.Moments.GetRange(save.Moments.Count-count,count),[]);
    }

    internal Task WhenIdleAsync(string owner,Guid id,string digest)
    {
        lock (gate) return slots.GetValueOrDefault(new(owner,id,digest))?.Drain?.Task ?? Task.CompletedTask;
    }

    internal (int Active,int Pending) Load()
    {
        lock (gate)
        {
            int sleeping=slots.Values.Count(s=>s.Delay!=null);
            return (Math.Clamp(slots.Values.Count(s=>s.Drain!=null)-queued-sleeping,0,workers.Length),
                queued+sleeping);
        }
    }

    private static void Finish(Slot slot)
    {
        slot.Latest = null;
        slot.Drain?.TrySetResult();
        slot.Drain = null;
    }

    // Release the bounded input window. The confirmed recipe and recovery
    // marker remain available to the same head, here or on another host.
    private static void Defer(Slot slot)
    {
        slot.SkippedSweeps=Math.Min(2,slot.SkippedSweeps+1);
        slot.Deferred=slot.Latest?.Job.Revision;
        Finish(slot);
    }

    // At most 32 bounded reading windows wait for optional sweeps. No worker
    // or provider slot is held while a reader is deciding what to do next.
    private void Pause(Slot slot,Work next,int deferrals=0)
    {
        slot.Latest=next;
        slot.Continue=false;
        slot.Delay=TimeProvider.System.CreateTimer(_=>
        {
            lock (gate)
            {
                if (stop.IsCancellationRequested || !Active(slot) || !ReferenceEquals(slot.Latest,next)) return;
                slot.Delay?.Dispose();
                slot.Delay=null;
                if (UnderPressure(ignoreBusy:slot.SkippedSweeps>=2))
                {
                    slot.Deferred=next.Job.Revision;
                    if (deferrals<2) Pause(slot,next,deferrals+1);
                    else Defer(slot);
                }
                else if (!Enqueue(slot)) Defer(slot);
                else slot.Deferred=null;
            }
        },null,sweepDelay,Timeout.InfiniteTimeSpan);
    }

    private bool UnderPressure(bool includeQueue=true,bool ignoreBusy=false)
    {
        if (!ignoreBusy && (includeQueue && queued>0 || executor?.ActiveCount>0)) return true;
        var sample=resources?.Current;
        return sample!=null && DateTimeOffset.UtcNow-sample.MeasuredAt<TimeSpan.FromSeconds(30) &&
            (sample.CpuPercent>=85 || sample.RamAvailableBytes is >=0 and <1_500_000_000L);
    }

    // Keep hot openings in memory for incremental string edits. Beyond this
    // per-reading limit or after a restart the anchored patches restore the
    // exact prior wording. Neither version of the prose is written to storage.
    private static ChapterPlan Retain(ChapterPlan plan)
    {
        var remaining = 64 * 1024;
        var scenes = new List<WovenScene>(plan.Scenes.Count);
        foreach (var scene in plan.Scenes)
        {
            var text = scene.WorkingText;
            if (text?.Length > remaining) text = null;
            remaining -= text?.Length ?? 0;
            scenes.Add(scene with { Passage="",WorkingText=text });
        }
        return plan with { Scenes=scenes };
    }

    private static (ChapterPlan Plan, byte[] Data)? Fit(ChapterPlan plan, CancellationToken token)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(plan,JsonSerializerOptions.Web);
        if (data.Length <= StoredChapterPlan.MaximumBytes) return (plan,data);
        if (plan.Dependencies.Count>0)
        {
            // Ordinary reverse links can be reconstructed from the edition.
            // Retain links to older approved decisions before dropping hints.
            plan=plan with { Dependencies=plan.Dependencies.Where(d=>d.LinkIndex!=null).ToArray(),Capped=true };
            data=JsonSerializer.SerializeToUtf8Bytes(plan,JsonSerializerOptions.Web);
            if (data.Length<=StoredChapterPlan.MaximumBytes) return (plan,data);
        }

        // Keep complete deterministic edits before optional sentence hints.
        // Both collections follow horizon priority. A prefix search bounds
        // serialization attempts and never truncates an individual receipt.
        (ChapterPlan Plan, byte[] Data)? best = null;
        // A clipped plan cannot claim to have retained all inspected sites.
        // Do not resume from it and skip an edit that was actually dropped.
        plan=plan with { Capped=true,Expandable=false,Scanned=null };
        int low = 0, high = plan.Scenes.Count + plan.Focus.Count;
        while (low <= high)
        {
            token.ThrowIfCancellationRequested();
            int keep = low + (high - low) / 2;
            var candidate = plan with
            {
                Scenes = keep >= plan.Scenes.Count ? plan.Scenes : plan.Scenes.Take(keep).ToArray(),
                Focus = keep <= plan.Scenes.Count ? [] : plan.Focus.Take(keep - plan.Scenes.Count).ToArray()
            };
            data = JsonSerializer.SerializeToUtf8Bytes(candidate,JsonSerializerOptions.Web);
            if (data.Length <= StoredChapterPlan.MaximumBytes)
            {
                best = (candidate,data);
                low = keep + 1;
            }
            else high = keep - 1;
        }
        return best;
    }

    private async Task ProcessAsync()
    {
        await foreach (var owner in queue.Reader.ReadAllAsync())
        {
            Slot slot;
            Work? work;
            CancellationTokenSource? sweep=null;
            lock (gate)
            {
                slot=Dequeue(owner);
                work = slot.Latest;
                if (work?.Extend==true)
                    slot.Sweep=sweep=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            }
            var token=sweep?.Token ?? stop.Token;
            try
            {
                if (work != null && !token.IsCancellationRequested && Active(slot))
                    await ReviseAsync(slot,work,token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // Optional work must not disable later readings or leak prose in logs.
                logger?.LogWarning("Chapter preparation failed ({ErrorType}).",error.GetType().Name);
            }
            finally
            {
                lock (gate)
                {
                    slot.Sweep=null;
                    sweep?.Dispose();
                    if (work!=null && slot.Continue && ReferenceEquals(work,slot.Latest) && Active(slot) &&
                        !stop.IsCancellationRequested)
                        Pause(slot,work with { Job=work.Job with {Operation=Guid.NewGuid()},Extend=true });
                    else if (ReferenceEquals(work,slot.Latest) || !Active(slot))
                        Finish(slot);
                    else if (!Enqueue(slot)) Defer(slot);
                }
            }
        }
    }

    private bool Active(Slot slot)
    {
        lock (gate) return slots.GetValueOrDefault(slot.Key) == slot;
    }

    private async Task ReviseAsync(Slot slot,Work work,CancellationToken token)
    {
        var job = work.Job;
        // A second host may have edited this same reading. The store verifies
        // both the reading head and the previous draft version atomically.
        var stored = slot.StoredVersion.HasValue ? null :
            await store.LoadChapterPlanAsync(job.Owner,job.ReadingId,job.EditionDigest,token);
        if (stored?.Revision > job.Revision || !Active(slot)) return;
        var version = slot.StoredVersion ?? stored?.Version;
        var basis = slot.Carry ?? slot.Ready;
        if (await PublishAsync(slot,work,basis,stored,version,token)) return;

        // A competing host may have published a newer base without advancing
        // this head. Rebase once now, even if the reader pauses indefinitely.
        // A different reading revision must be supplied by its own Schedule.
        var winner = await store.LoadChapterPlanAsync(job.Owner,job.ReadingId,job.EditionDigest,token);
        if (winner == null || winner.Version == version || winner.Revision > job.Revision) return;
        lock (gate) if (!Active(slot) || !ReferenceEquals(slot.Latest,work)) return;
        await PublishAsync(slot,work,basis,winner,winner.Version,token);
    }

    // False means a compare-and-swap lost on the still-current local job.
    // This pass only computes private deterministic plans, never model work.
    private async Task<bool> PublishAsync(Slot slot,Work work,ChapterPlan? previous,StoredChapterPlan? stored,
        Guid? version,CancellationToken token)
    {
        var (job,edition,save,_) = work;
        var state = save.State;
        bool confirmed=previous!=null && ReferenceEquals(previous,slot.Ready) && version!=null;
        if (stored is { Data.Length: > 0 and <= StoredChapterPlan.MaximumBytes } &&
            (previous == null || stored.Revision >= previous.Revision))
        {
            try
            {
                var restored = JsonSerializer.Deserialize<ChapterPlan>(stored.Data,JsonSerializerOptions.Web);
                if (restored?.Revision == stored.Revision)
                {
                    previous = restored;
                    confirmed=true;
                }
            }
            catch (JsonException) { previous = null; }
        }
        if (previous?.Compatible(edition,state,job) != true) previous = null;
        using var bus = new AgentBus(job,activity,token);
        bus.Subscribe<PlanReady>(AgentDirectory.PlanReady, AcceptAsync);
        var sameHead=confirmed && previous?.Revision==job.Revision && previous.StoryRevision==state.Revision &&
            previous.OriginId==state.SceneId;
        if (sameHead)
        {
            bool pause;
            // After two deferrals, admit one bounded deterministic pass to
            // the fair owner queue. Device pressure still takes precedence.
            lock (gate) pause=UnderPressure(includeQueue:false,ignoreBusy:slot.SkippedSweeps>=2);
            if (!previous!.Expandable || pause)
            {
                // Another worker may have finished, or the head may need
                // to wait again. Neither case warrants repeating a scan.
                await bus.PublishAsync(AgentRole.Continuity,new PlanReady(Retain(previous!),version),token);
                return true;
            }
        }
        lock (gate) slot.SkippedSweeps=0;
        SavedRun? history=null;
        if (!sameHead && (previous==null || previous.StoryRevision<state.Revision-save.Moments.Count+1))
            work.Journal?.TryGetTarget(out history);
        var revised = await ChapterAgents.PrepareAsync(bus,edition,save,previous,token,sameHead,history);
        if (!revised.Compatible(edition,state,job) || Fit(revised,token) is not { } fitted) return true;
        var (plan,data) = fitted;
        // An optional sweep may never evict a previously retained patch or
        // journal citation to fit the same storage ceiling.
        if (sameHead &&
            (plan.Scenes.Count<revised.Scenes.Count || plan.Focus.Count<revised.Focus.Count))
        {
            var terminal=previous! with {Expandable=false,Scanned=null,Capped=true};
            if (Fit(terminal,token) is not {} bounded) return true;
            (plan,data)=bounded;
        }
        var compact = Retain(plan);
        lock (gate)
        {
            if (!Active(slot)) return true;
            if (!ReferenceEquals(slot.Latest,work))
            {
                slot.Carry = compact;
                return true;
            }
        }
        var updated = new StoredChapterPlan(Guid.NewGuid(),job.Revision,data);
        var unchanged = version == null && !plan.Expandable && !plan.Capped &&
            plan.Scenes.Count == 0 && plan.Focus.Count == 0 && plan.Dependencies.Count==0 && plan.CauseMap==null ||
            stored?.Revision == job.Revision && stored.Data.AsSpan().SequenceEqual(data);
        if (unchanged || await store.SaveChapterPlanAsync(job.Owner,job.ReadingId,job.EditionDigest,
            job.Revision,version,updated,token))
        {
            await bus.PublishAsync(AgentRole.Continuity,new PlanReady(compact,unchanged ? version : updated.Version),token);
            return true;
        }
        else
        {
            // A new turn can win the reading lock before its Schedule call.
            // Keep the result as private input until that call arrives. The
            // next pass reloads any newer version written by another host.
            lock (gate)
            {
                if (!Active(slot)) return true;
                slot.StoredVersion = null;
                slot.Carry = compact;
                return !ReferenceEquals(slot.Latest,work);
            }
        }

        // Only a confirmed version may become visible or retire a recovery
        // marker. A newer turn can still supersede it during the write.
        async ValueTask AcceptAsync(AgentContext context,PlanReady ready,CancellationToken ct)
        {
            lock (gate)
            {
                if (!Active(slot)) return;
                slot.StoredVersion = ready.Version;
                if (!ReferenceEquals(slot.Latest,work))
                {
                    slot.Carry = ready.Plan;
                    return;
                }
                slot.Carry = null;
                slot.Ready = ready.Plan;
                slot.Deferred=null;
                if (ready.Plan.Expandable)
                {
                    // Keep the durable marker until the final sweep. Recovery
                    // can restore the compact recipe after a process restart.
                    if (slots.Values.Count(s=>s.Delay!=null || s.Continue)<IdleCapacity &&
                        slots.Values.Count(s=>s.Key.Owner==job.Owner && (s.Delay!=null || s.Continue))<OwnerIdleCapacity)
                        slot.Continue=true;
                    else slot.Deferred=job.Revision;
                    return;
                }
            }
            if (pending != null)
                await pending.CompleteChapterWorkAsync(context.Identity.ReadingId,context.Identity.Revision,ct);
        }
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        queue.Writer.TryComplete();
        await Task.WhenAll(workers);
        lock (gate)
        {
            foreach (var key in slots.Keys.ToArray()) Remove(key);
            lanes.Clear();
            queued=0;
        }
        stop.Dispose();
    }
}
