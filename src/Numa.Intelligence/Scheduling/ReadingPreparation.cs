using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;

using Numa.Web.Services;

namespace Numa.Intelligence;

// A selection belongs to a single prepared action. It changes scheduling
// only. The draft's lifetime, model permission and replay checks stay intact.
internal sealed class DraftPriority
{
    private int selected;
    private event Action? changed;
    internal bool Selected => Volatile.Read(ref selected)!=0;

    internal void Promote()
    {
        if (Interlocked.Exchange(ref selected,1)==0) changed?.Invoke();
    }

    // Both subscribers are idempotent. A concurrent click during registration
    // either invokes the callback or is observed by the read after subscribing.
    internal IDisposable Observe(Action promote)
    {
        changed+=promote;
        if (Selected) promote();
        return new Subscription(this,promote);
    }

    private sealed class Subscription(DraftPriority priority,Action promote) : IDisposable
    {
        public void Dispose() => priority.changed-=promote;
    }
}

// A draft is a short transcript of composition and review, not a saved turn.
// Replay is conditional on the exact prompt. The normal resolver, disclosure,
// profile, speech and narrative checks all run again on the current edition.
internal sealed class PreparedNarration
{
    internal DraftPriority Priority { get; }=new();
    internal bool Reused { get; private set; }
    internal bool? Verdict { get; set; }
    internal long LeadMs { get; set; }
    internal NextDecision? Next { get; set; }
    private (AiExecutor Executor,Guid Id)? approved;
    internal bool HasApproval { get { lock (replies) return approved!=null; } }
    private bool discarded;
    internal void Approved(AiExecutor executor,Guid id)
    {
        lock (replies)
        {
            if (discarded) executor.Report(id,DraftOutcome.Discarded);
            else approved=(executor,id);
        }
    }
    internal void Discard()
    {
        lock (replies)
        {
            discarded=true;
            if (approved is {} receipt) receipt.Executor.Report(receipt.Id,DraftOutcome.Discarded);
            approved=null;
        }
    }
    private readonly Dictionary<string,JsonElement> replies = new(StringComparer.Ordinal);
    internal bool Requested { get; private set; }
    // The chosen turn still resolves through the engine if its page is
    // closed mid-draft. Do not start another inference on a departed page.
    private bool Withdrawn { get; init; }
    internal static PreparedNarration Withdraw() => new() { Withdrawn = true };

    internal async Task<JsonElement?> ResolveAsync(StoryTask task, string instruction, object input, int maxTokens,
        Func<Task<JsonElement?>> send, CancellationToken background)
    {
        if (Withdrawn) return null;
        var key = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { task, instruction, input, maxTokens }, JsonSerializerOptions.Web)));
        if (replies.TryGetValue(key, out var answer))
        {
            if (!background.CanBeCanceled && task==StoryTask.Prose)
                lock (replies)
                {
                    Reused=true;
                    if (approved is {} receipt) receipt.Executor.Report(receipt.Id,DraftOutcome.Reused);
                    approved=null;
                }
            return answer;
        }
        if (!background.CanBeCanceled) return await send();
        Requested = true;
        var result = await send();
        background.ThrowIfCancellationRequested();
        if (result is { } json && replies.Count < 4 && json.GetRawText().Length <= 16384)
            replies[key] = json.Clone();
        return result;
    }
}

// One batch per reader circuit, shared by its short-lived progress and snapshot wrappers.
// Only an immediate choice can retain a model transcript. Its second step
// is a local scheduling hint, and never an executable or rendered turn.
internal sealed class ReadingPreparation
{
    // Direct, unscoped callers still use bounded single-device admission.
    private static readonly AiExecutor Unscoped = new();
    private readonly Lock gate = new();
    private Batch? active;
    private Selection? selected;
    private long requestNumber;

    internal sealed record Position(string Owner, Guid Reading, int Revision, string Digest,
        GenerationSettings Settings, string? Model, int? Part, (int Start,int End)? Page);

    internal sealed record Selection(Position Position, string Action, PrefetchCandidate[] Candidates, string[] Approved)
    {
        internal int NotStarted { get; init; }
        internal int Declined { get; init; }
        internal bool RunningSibling { get; init; }
        internal int Failed { get; init; }
        internal long CompletedLeadMs { get; init; }
        internal NextDecision? Next { get; init; }
        internal int? DecisionMs { get; init; }
        internal void Observe(PredictionEngine predictions,bool reused)
        {
            if (predictions.Enabled(PredictionTask.Choice))
                predictions.ObserveBatch(Candidates.Select(c=>new PredictionSample(PredictionTask.Choice,
                    c.Choice,c.Id==Action ? 1 : 0,c.Baseline)).ToArray());
            if (predictions.Enabled(PredictionTask.ContextChoice) && Candidates.All(c=>c.Context!=null))
                predictions.ObserveBatch(Candidates.Select(c=>new PredictionSample(PredictionTask.ContextChoice,
                    c.Context!,c.Id==Action ? 1 : 0,c.Baseline)).ToArray());
            if (!predictions.Enabled(PredictionTask.DraftReuse)) return;
            // Only already approved drafts have an unambiguous reuse outcome.
            // Exclude incomplete work and selected prompts that failed exact replay.
            var ready=Candidates.Where(c=>Approved.Contains(c.Id) && (c.Id!=Action || reused))
                .Select(c=>new PredictionSample(PredictionTask.DraftReuse,c.Reuse,c.Id==Action ? 1 : 0,c.Reuse[2]))
                .ToArray();
            if (ready.Length>0) predictions.ObserveBatch(ready);
        }
    }

    private sealed class Batch(Position position, int limit)
    {
        internal long Started { get; init; }
        internal PreparationWindow? Screen { get; init; }
        internal int? DecisionMs()
        {
            if (Screen is not {MeasureDecision:true} observed || Started<=0) return null;
            double elapsed=observed.ElapsedMs+System.Diagnostics.Stopwatch.GetElapsedTime(Started).TotalMilliseconds;
            // Deliberation is the part of an observed dwell beyond predicted
            // reading time. A quick choice is a real zero-duration observation.
            return elapsed is >0 and <=120000 ? (int)Math.Max(0,elapsed-observed.ScreenMs) : null;
        }
        internal readonly Position Position = position;
        internal PrefetchCandidate[]? Candidates { get; init; }
        internal readonly int Limit = limit;
        internal int Remaining = limit;
        internal readonly CancellationTokenSource Stop = new(TimeSpan.FromMinutes(3));
        internal readonly Dictionary<string,PreparedNarration> Drafts = new(StringComparer.Ordinal);
        internal readonly Queue<string> Waiting = new();
        internal Task Work = Task.CompletedTask;
        internal string? Running;
        internal bool Claimed;
        internal int Failures;
        internal bool Finished(string id) => Running != id && !Waiting.Contains(id);

        internal void Retain(string id, PreparedNarration draft)
        {
            Waiting.Clear();
            foreach (var other in Drafts.Values) if (other!=draft) other.Discard();
            Drafts.Clear();
            Drafts.Add(id,draft);
            if (Running == id) draft.Priority.Promote();
            else Stop.Cancel();
        }
    }

    // Reserving a request before the asynchronous identity lookup keeps a
    // late page callback from replacing a newer batch or a foreground choice.
    internal long? BeginPage(int? part, (int Start, int End)? page)
    {
        lock (gate)
        {
            if (active is { Claimed:true }) return null;
            selected=null;
            if (active is { } batch && (batch.Position.Part != part || batch.Position.Page != page))
                StopActive();
            return ++requestNumber;
        }
    }

    // Selection transfers the draft from the page to the confirmed action.
    // A previous page's token cannot then cancel that action or newer work.
    internal void CancelPage(long request)
    {
        lock (gate)
        {
            if (request == requestNumber) Cancel();
        }
    }

    internal Task StartAsync(Position position, IReadOnlyList<string> actions,
        Func<string,PreparedNarration,CancellationToken,Task> prepare, int limit = StoryEngine.MaximumSuggestions,
        long? request = null,AiExecutor? executor=null,Func<PreparationResources?>? resources=null,
        PrefetchCandidate[]? candidates=null,PreparationWindow? screen=null,long started=0)
    {
        lock (gate)
        {
            if (request != null && request != requestNumber || active is { Claimed:true }) return Task.CompletedTask;
            selected=null;
            if ((actions.Count == 0 || limit <= 0) && candidates==null)
            {
                Cancel();
                return Task.CompletedTask;
            }
            var previous = active?.Position == position ? active : null;
            // An idle-extension forecast can authorize no more work. Keep
            // completed transcripts for this exact menu until click or cancel.
            if ((limit<=0 || actions.Count==0) && previous is {Work.IsCompleted:true,Candidates:{} prior} &&
                candidates!=null && prior.Select(c=>c.Id).SequenceEqual(candidates.Select(c=>c.Id))) return previous.Work;
            if (previous != null && previous.Limit == limit && previous.Drafts.Keys.SequenceEqual(actions) &&
                (!previous.Work.IsCompleted || previous.Remaining==0 || previous.Waiting.Count==0)) return previous.Work;
            var batch = new Batch(position,limit) { Candidates=candidates,Screen=screen,Started=started };
            foreach (var id in actions.Take(StoryEngine.MaximumSuggestions))
            {
                if (previous != null && previous.Finished(id) && previous.Drafts.TryGetValue(id,out var ready) &&
                    (!ready.Requested || batch.Remaining > 0))
                {
                    batch.Drafts[id] = ready;
                    previous.Drafts.Remove(id);
                    if (ready.Requested) batch.Remaining--;
                }
                else if (batch.Drafts.TryAdd(id,new())) batch.Waiting.Enqueue(id);
            }
            StopActive();
            active = batch;
            if (limit<=0 || actions.Count==0)
            {
                batch.Waiting.Clear();
                batch.Drafts.Clear();
                return Task.CompletedTask;
            }
            return batch.Work = RunAsync(batch,prepare,executor ?? Unscoped,resources);
        }
    }

    private async Task RunAsync(Batch batch, Func<string,PreparedNarration,CancellationToken,Task> prepare,
        AiExecutor executor,Func<PreparationResources?>? resources)
    {
        var token = batch.Stop.Token;
        using var page=executor.Admit(batch.Position,batch.Stop,resources);
        if (page==null) return;
        try
        {
            // Debounce page flips, then leave the UI circuit before doing any analysis.
            await Task.Delay(200,token).ConfigureAwait(false);
            while (true)
            {
                string id;
                PreparedNarration draft;
                lock (gate)
                {
                    if (batch!=active || batch.Waiting.Count==0 || batch.Remaining==0) return;
                    id=batch.Waiting.Peek();
                    draft=batch.Drafts[id];
                }
                // Leave the action queued until a dispatch slot is actually available.
                // A click before that point goes straight to the foreground resolver.
                async Task Start()
                {
                    lock (gate)
                    {
                        if (batch!=active || batch.Waiting.Count==0) return;
                        batch.Running=batch.Waiting.Dequeue();
                    }
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        await prepare(id,draft,token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or IOException or HttpRequestException or
                        InvalidDataException or TimeoutException or JsonException or AiCreditsException or
                        System.Data.Common.DbException or OperationCanceledException)
                    {
                        // Failed or cancelled work can never become a ready transcript.
                        lock (gate)
                        {
                            if (batch.Drafts.Remove(id)) batch.Failures++;
                        }
                        draft.Discard();
                    }
                    finally
                    {
                        lock (gate)
                        {
                            if (draft.Requested) batch.Remaining--;
                            batch.Running = null;
                        }
                    }
                }
                if (!await page.DispatchAsync(draft.Priority,batch.Remaining<batch.Limit,Start).ConfigureAwait(false)) return;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    // Drop every other result at selection, before account, page or storage I/O.
    // A queued choice has no result yet and will run directly in the foreground.
    internal void Select(Guid reading, int revision, string? action)
    {
        lock (gate)
        {
            requestNumber++;
            if (selected is {} prior && (prior.Position.Reading!=reading || prior.Position.Revision!=revision ||
                prior.Action!=action)) selected=null;
            if (active is not { Claimed:false } batch) return;
            // Capture before Retain/Cancel discards siblings. A queued choice still
            // counts as a decision even if it never got a preparation slot.
            if (action!=null && batch.Position.Reading==reading && batch.Position.Revision==revision &&
                batch.Candidates is {} menu && menu.Any(c=>c.Id==action))
                selected??=new(batch.Position,action,menu,
                    batch.Drafts.Where(d=>d.Value.HasApproval).Select(d=>d.Key).ToArray())
                {
                    NotStarted=Math.Max(0,menu.Count(c=>batch.Waiting.Contains(c.Id) || !batch.Drafts.ContainsKey(c.Id))-batch.Failures),
                    Failed=batch.Failures,
                    CompletedLeadMs=batch.Drafts.GetValueOrDefault(action)?.LeadMs??0,
                    DecisionMs=batch.DecisionMs(),
                    Next=batch.Finished(action) ? batch.Drafts.GetValueOrDefault(action)?.Next : null,
                    Declined=batch.Drafts.Count(d=>d.Value.Verdict==false && batch.Finished(d.Key)),
                    RunningSibling=batch.Running!=null && batch.Running!=action
                };
            if (batch.Position.Reading != reading || batch.Position.Revision != revision ||
                action == null || batch.Waiting.Contains(action) || !batch.Drafts.TryGetValue(action,out var draft))
            {
                StopActive();
                return;
            }
            batch.Retain(action,draft);
        }
    }

    internal Selection? TakeSelection(Position position,string action)
    {
        lock (gate)
        {
            if (selected is not {} choice || choice.Position!=position || choice.Action!=action) return null;
            selected=null;
            return choice;
        }
    }

    internal async Task<PreparedNarration?> TakeAsync(Position position, string? action, Action? onWait = null)
    {
        Batch batch;
        PreparedNarration? result;
        lock (gate)
        {
            requestNumber++;
            if (active == null || active.Claimed) return null;
            batch = active;
            if (batch.Position != position || action == null || !batch.Drafts.TryGetValue(action,out result))
            {
                Cancel();
                return null;
            }
            if (batch.Running != action)
            {
                var ready = batch.Finished(action);
                if (ready) batch.Drafts.Remove(action);
                StopActive();
                return ready ? result : null;
            }
            batch.Retain(action,result);
            batch.Claimed = true;
        }
        // Only a selected, already running draft should delay the reader.
        try
        {
            if (!batch.Work.IsCompleted) onWait?.Invoke();
            await batch.Work;
            lock (gate)
            {
                if (active != batch) return PreparedNarration.Withdraw();
                return batch.Stop.IsCancellationRequested || !batch.Drafts.ContainsKey(action) ? null : result;
            }
        }
        finally
        {
            lock (gate)
            {
                if (active == batch) active = null;
                batch.Stop.Dispose();
            }
        }
    }

    internal void Cancel()
    {
        lock (gate)
        {
            requestNumber++;
            selected=null;
            StopActive();
        }
    }

    // Called with gate held. The awaiting turn disposes its own source.
    private void StopActive()
    {
        if (active is not { } batch) return;
        active = null;
        batch.Waiting.Clear();
        foreach (var draft in batch.Drafts.Values) draft.Discard();
        batch.Drafts.Clear();
        batch.Stop.Cancel();
        if (batch.Claimed) return;
        _ = batch.Work.ContinueWith(_ => batch.Stop.Dispose(), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
