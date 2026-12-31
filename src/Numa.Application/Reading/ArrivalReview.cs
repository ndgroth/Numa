using Microsoft.Extensions.DependencyInjection;
using Numa.Core;

namespace Numa.Web.Services;

// Issued only by a successful, newly committed turn. Reloads, receipt replays,
// screen changes and attempts to prepare an alternative cannot issue a ticket.
internal sealed class ArrivalReview(string owner, TurnSubmission submission, ArrivalWork work, Reading before,
    int accountVersion)
{
    internal ArrivalWork Work { get; } = work;
    internal bool ProviderFailure { get; set; }
    internal Reading? Before { get; } = (work & (ArrivalWork.Exchange | ArrivalWork.Conduct)) != 0 ? before : null;
    internal int AccountVersion { get; } = accountVersion;
    internal ReviewRequest? Enqueued { get; set; }
    internal bool Skipped { get; set; }
    internal Task<StoredRun?>? Scheduled { get; private set; }
    private int claimed;
    internal bool Matches(string current,TurnSubmission? receipt) =>
        current==owner && receipt==submission && submission.Id!=Guid.Empty;
    internal bool Claim(string current, TurnSubmission? receipt) =>
        Matches(current,receipt) && Interlocked.Exchange(ref claimed,1)==0;

    // A second tab may observe the existing work, but cannot issue a job.
    internal static ArrivalReview Observer(string owner,TurnSubmission receipt,Reading current,Task<StoredRun?> work) =>
        new(owner,receipt,ArrivalWork.None,current,-1) { claimed=1,Scheduled=work };

    internal void Dispatch(ArrivalCoordinator coordinator,ReadingView view)
    {
        if (view.Snapshot is not { } row || row.Save.State.Id!=view.Id || row.Revision!=view.Revision ||
            row.Save.Generation is not { Model:not null } settings || !settings.Valid() ||
            !Claim(owner,row.Save.LastSubmission)) return;
        var job=new ReadingJob(owner,view.Id,row.Revision,row.Save.EditionDigest,submission.Id);
        Scheduled=coordinator.Start(job,this,settings,new(row));
    }
}

// Created once per host. Only a verified job and its pre-turn evidence are
// handed over. The worker resolves its own provider and never retains a Blazor
// circuit, view, request principal or foreground credit authorization.
public sealed class ArrivalCoordinator(IServiceScopeFactory scopes,IInferenceCapacity? capacity=null,
    IReviewLedger? ledger=null,ReviewWorkers? options=null) : IAsyncDisposable
{
    private readonly ReadingReviewQueue<StoredRun> jobs = new(localSlots:capacity?.LocalSlots ?? 1);
    internal bool Durable=>ledger!=null;
    internal bool Atomic(IReadingStore store)=>ledger is IAtomicReviewStore && ReferenceEquals(ledger,store);

    internal Task<StoredRun?>? Find(ReadingJob job) => jobs.Find(job);

    internal Task<StoredRun?> Start(ReadingJob job,ArrivalReview ticket,GenerationSettings settings,
        WeakReference<StoredRun> committed)
    {
        if (ledger!=null && settings.Model==ReadingModelOption.LocalId)
            return SubmitLocalAsync(job,ticket,settings,committed,ledger);
        return jobs.Start(job,settings.Model==ReadingModelOption.LocalId,async token =>
        {
            await using var scope=scopes.CreateAsyncScope();
            var services=scope.ServiceProvider;
            var reviewer=new ArrivalReviewer(services.GetRequiredService<BookCatalog>(),
                services.GetRequiredService<IReadingStore>(),services.GetRequiredService<StoryWriter>(),
                services.GetRequiredService<AiCreditAccess>(),services.GetService<IProfileEditionSource>(),
                services.GetService<ChapterPlanning>());
            // Reuse the validated journal while another reader component
            // already holds it. PostgreSQL still verifies access and revision.
            committed.TryGetTarget(out var known);
            return await reviewer.RunAsync(job,ticket,settings,known,token);
        });
    }

    // Ordinary local turns are already durable. For a notice or alternate
    // presentation, the UI's successful presentation gate is the first point
    // at which the work may be offered. Never wait for in-memory admission
    // before recording that consent.
    private async Task<StoredRun?> SubmitLocalAsync(ReadingJob job,ArrivalReview ticket,
        GenerationSettings settings,WeakReference<StoredRun> committed,IReviewLedger work)
    {
        if (ticket.Enqueued==null)
        {
            await using var scope=scopes.CreateAsyncScope();
            var writer=scope.ServiceProvider.GetRequiredService<StoryWriter>();
            var request=ReviewRecovery.Request(job,ticket,settings,writer.LocalWritingModel);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            if (request==null || !writer.UsesLocalWriting || !await work.OfferAsync(request,timeout.Token))
            {
                ticket.Skipped=true;
                return null;
            }
            ticket.Enqueued=request;
        }
        if (options is {SubmitOnly:false}) options.Signal();
        return await Observe(job,ticket,settings,committed);
    }

    // Only the configured recovery workers claim durable jobs. Their host's
    // parallelism limit applies across newly submitted and recovered requests.
    // Rejoining tabs can watch progress without issuing a second provider call.
    internal Task<StoredRun?> Observe(ReadingJob job,ArrivalReview ticket,GenerationSettings settings,
        WeakReference<StoredRun> committed) =>
        jobs.Start(job,true,async token=>
        {
            if (ledger==null || settings.Model!=ReadingModelOption.LocalId) return null;
            while (await ledger.StatusAsync(job.Owner,job.ReadingId,job.Revision,token)!=null)
                await Task.Delay(TimeSpan.FromSeconds(1),token);
            await using var scope=scopes.CreateAsyncScope();
            committed.TryGetTarget(out var known);
            var row=await scope.ServiceProvider.GetRequiredService<IReadingStore>()
                .GetAsync(job.Owner,job.ReadingId,known,token);
            return row.Revision==job.Revision+1 && row.Save.State.Id==job.ReadingId &&
                row.Save.ReviewedOperation==job.Operation && ticket.Matches(job.Owner,row.Save.LastSubmission) &&
                row.Save.Generation==settings && row.Save.EditionDigest==job.EditionDigest ? row : null;
        },observer:true);

    internal async Task InterruptAsync(string owner,Guid id,int revision)
    {
        // Invalidate every remote writer first. A locally cancelled worker
        // must never requeue work that the reader has just withdrawn.
        if (ledger!=null) await ledger.WithdrawAsync(owner,id,revision,default);
        await jobs.InterruptAsync(owner,id,revision);
    }

    internal Task<string?> StatusAsync(string owner,Guid id,int revision,CancellationToken token) =>
        ledger?.StatusAsync(owner,id,revision,token) ?? Task.FromResult<string?>(null);
    public ValueTask DisposeAsync() => jobs.DisposeAsync();
}

public sealed partial class ReaderLibrary
{
    private ArrivalReview? KnownArrival { get; init; }

    private const string SkippedReview="The turn was saved. Its optional background review could not be queued.";

    private static bool ReadyForReview(ReadingView view) =>
        view.AudienceAge is not >=18 && view.Notices.Count==0 && view.Treatments==null &&
        view.SourceSegments.Count==0 && view.ExplicitPassage==null;

    private async Task<ReadingView> SaveArrivalAsync(string owner,PublishedBook book,SavedRun save,
        int revision,ArrivalReview? ticket)
    {
        if (ticket!=null && arrivals?.Atomic(store)==true && store is IAtomicReviewStore atomic &&
            save.Generation is {Model:ReadingModelOption.LocalId} settings &&
            save.LastSubmission is {} receipt && ticket.Matches(owner,receipt))
        {
            var job=new ReadingJob(owner,save.State.Id,checked(revision+1),book.Digest,receipt.Id);
            // Use the same projection as the displayed view. This is a local
            // presentation check only. No job is claimable until the commit.
            if (ReadyForReview(View(book,new(save,job.Revision,DateTimeOffset.UtcNow))))
            {
                var request=ReviewRecovery.Request(job,ticket,settings,writer.LocalWritingModel);
                if (request==null || !writer.UsesLocalWriting)
                    return (await SaveAsync(owner,book,save,revision)) with {GenerationNotice=SkippedReview};
                Progress?.Invoke(ReadingStage.Saving);
                var (row,accepted)=await atomic.WriteWithReviewAsync(owner,book,save,revision,request);
                chapterPlanning?.Schedule(owner,book,row);
                var view=View(book,row);
                if (!accepted) return view with {GenerationNotice=SkippedReview};
                ticket.Enqueued=request;
                return view with {Arrival=ticket};
            }
        }
        var result=await SaveAsync(owner,book,save,revision);
        return ticket==null ? result : result with {Arrival=ticket};
    }

    private async Task<ReadingView> FollowArrivalAsync(string owner,ReadingView view)
    {
        if (arrivals==null || view.Snapshot is not { Save:{LastSubmission:{} receipt} save } snapshot) return view;
        var job=new ReadingJob(owner,view.Id,view.Revision,save.EditionDigest,receipt.Id);
        if (arrivals.Find(job) is {} active)
            return view with {Arrival=ArrivalReview.Observer(owner,receipt,save.State,active)};
        if (!arrivals.Durable || save.ReviewedOperation!=null ||
            save.Generation is not {Model:ReadingModelOption.LocalId} settings) return view;
        using var limit=new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        try
        {
            if (await arrivals.StatusAsync(owner,view.Id,view.Revision,limit.Token)==null) return view;
            var observer=new ArrivalReview(owner,receipt,ArrivalWork.None,save.State,-1);
            var watch=arrivals.Observe(job,observer,settings,new(snapshot));
            return view with {Arrival=ArrivalReview.Observer(owner,receipt,save.State,watch)};
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or IOException or
            System.Data.Common.DbException) { return view; }
    }

    private void DispatchArrival(ReadingView view)
    {
        // Passages behind a notice, treatment or intervention still need the
        // reader's presentation check. Other saved choices can run immediately.
        if (arrivals != null && ReadyForReview(view))
            view.Arrival?.Dispatch(arrivals,view);
    }

    private async Task<int> BeforeMutationAsync(string owner,Guid id,int revision)
    {
        if (arrivals==null) return revision;
        await arrivals.InterruptAsync(owner,id,revision);
        // A review can finish between presentation and a click. Accept only
        // the one metadata write certified by this exact displayed receipt.
        if (KnownRun is { } known && known.Revision==revision && known.Save.State.Id==id &&
            KnownArrival is { Scheduled.IsCompletedSuccessfully:true } ticket &&
            ticket.Matches(owner,known.Save.LastSubmission) && ticket.Scheduled.Result is { } annotated &&
            annotated.Revision==revision+1 && annotated.Save.State.Id==id &&
            annotated.Save.State.Revision==known.Save.State.Revision &&
            annotated.Save.LastSubmission==known.Save.LastSubmission &&
            annotated.Save.EditionDigest==known.Save.EditionDigest && annotated.Save.Generation==known.Save.Generation)
            return annotated.Revision;
        // A remote worker may have committed between the last poll and the
        // foreground click. Never rebase a bookmark or an unrelated edit.
        if (arrivals.Durable && KnownRun is {Save.Generation.Model:ReadingModelOption.LocalId,
            Save.ReviewedOperation:null,Save.LastSubmission:{} receipt} prior &&
            prior.Revision==revision && prior.Save.State.Id==id)
        {
            var latest=await store.GetAsync(owner,id,prior);
            if (latest.Revision==revision+1 && latest.Save.ReviewedOperation==receipt.Id &&
                latest.Save.State.Id==id && latest.Save.State.Revision==prior.Save.State.Revision &&
                latest.Save.LastSubmission==receipt && latest.Save.EditionDigest==prior.Save.EditionDigest &&
                latest.Save.Generation==prior.Save.Generation) return latest.Revision;
        }
        return revision;
    }

    public async Task<ReadingView> ReviewArrivalAsync(ReadingView view,CancellationToken token)
    {
        if (view.Arrival is not { } ticket || creditAccess == null || view.Snapshot is not { } snapshot ||
            snapshot.Save.Generation is not { Mode:GenerationMode.FullyDynamic, Model:not null } settings ||
            !(settings.ReviewMemories || settings.ReviewProfiles || settings.CharacterJournal) || !settings.Valid() ||
            snapshot.Save.LastSubmission is not { } receipt) return view;
        token.ThrowIfCancellationRequested();
        var owner=await OwnerAsync();
        var accountVersion=await RequireGenerationAccountAsync(owner);
        if (ticket.Work!=ArrivalWork.None && accountVersion!=ticket.AccountVersion ||
            !ticket.Matches(owner,receipt) || view.Id!=snapshot.Save.State.Id || view.Revision!=snapshot.Revision) return view;
        StoredRun? stored;
        if (arrivals!=null)
        {
            if (ticket.Scheduled==null) ticket.Dispatch(arrivals,view);
            // Cancelling an observer never cancels the reading's worker.
            stored=ticket.Scheduled is { } work ? await work.WaitAsync(token) : null;
        }
        else
        {
            if (!ticket.Claim(owner,receipt)) return view;
            var job=new ReadingJob(owner,view.Id,snapshot.Revision,snapshot.Save.EditionDigest,receipt.Id);
            var reviewer=new ArrivalReviewer(catalog,store,writer,creditAccess,profiles,chapterPlanning);
            stored=await reviewer.RunAsync(job,ticket,settings,snapshot,token);
        }
        if (stored==null) return ticket.Skipped ? view with {Arrival=null,GenerationNotice=SkippedReview} : view;
        return view with { Revision=stored.Revision, Connections=stored.Save.Moments[^1].Connections ?? [],
            Arrival=null, Snapshot=stored };
    }
}

internal sealed class ArrivalReviewer(BookCatalog catalog,IReadingStore store,StoryWriter writer,
    AiCreditAccess creditAccess,IProfileEditionSource? profiles,ChapterPlanning? chapterPlanning)
{
    internal async Task<StoredRun?> RunAsync(ReadingJob job,ArrivalReview ticket,GenerationSettings settings,
        StoredRun? known,CancellationToken token,ReviewLease? fence=null,IAgentDeliveryStore? deliveries=null)
    {
        var owner=job.Owner;
        var id=job.ReadingId;
        if (!await store.IsAccountActiveAsync(owner,ticket.AccountVersion,token)) return null;
        // A durable local worker already holds an exclusive review lease.
        // Foreground submissions can revoke it without waiting for a model.
        // Hosted and in-process work retain the ordinary credit lock.
        if (fence!=null && settings.Model!=ReadingModelOption.LocalId) return null;
        await using var lease=fence==null ? await creditAccess.TryLockAsync(owner,id) : null;
        if (fence==null && lease==null) return null;
        var row=await store.GetAsync(owner,id,known,token);
        var save=row.Save;
        if (row.Revision!=job.Revision || !ticket.Matches(owner,save.LastSubmission) ||
            save.LastSubmission?.Id!=job.Operation || save.Generation!=settings ||
            !settings.Valid() || settings.Mode!=GenerationMode.FullyDynamic || settings.Model==null ||
            save.State.Id!=id || save.EditionDigest!=job.EditionDigest) return null;
        var book=catalog.For(save);
        if (profiles!=null) book=await profiles.ForReadingAsync(book,token);
        if (book.Digest!=job.EditionDigest) return null;
        var personal=creditAccess.Learning is {} learning ? await learning.BeginTurnAsync(job,save.State,token) : null;
        using var workScope=new ReadingWork(job,executor:creditAccess.Executor,model:settings.Model,predictions:personal?.Engine);
        using var approval=creditAccess.AuthorizeReading(owner,job.Operation,settings.TurnLimitCents,
            id,settings.ReadingLimitCents,settings.Model);
        if (!writer.Enabled || writer.UsesLocalWriting != (settings.Model==ReadingModelOption.LocalId)) return null;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(2));
        token = lifetime.Token;
        var reviewer = writer.ForPreparation(null,token);
        async Task<Reading> Assess()
        {
            if (settings.ReviewProfiles && ticket.Before is { } before &&
                before.Id == id && before.Revision + 1 == save.State.Revision)
            {
                var reader = new CommittedProfileReader(reviewer);
                var assessed = ticket.Work.HasFlag(ArrivalWork.Exchange)
                    ? await ExchangeAnalysis.ObserveAsync(book.Book,save.State,reader,token)
                    : await ExchangeAnalysis.ConductAsync(book.Book,save.State,save.Moments[^1].Text,reader,token);
                token.ThrowIfCancellationRequested();
                assessed = ProfileTimeline.RecordImpressions(book.Book,before,assessed);
                var updated = ProfileTimeline.WithCommittedObservation(book.Book,save.State,assessed);
                return updated;
            }
            return save.State;
        }
        async Task<SavedRun> Recall()
        {
            if (settings.ReviewMemories && ticket.Work.HasFlag(ArrivalWork.Memory) &&
                save.Moments[^1].Connections == null)
            {
                var scene = book.Scene(save.State.SceneId).At(save.State);
                var candidates = LiteraryArrival.ForReview(book,save,scene);
                if (candidates.Count > 0)
                    return await LiteraryArrival.ReviewAsync(book,save,scene,reviewer,candidates);
            }
            return save;
        }
        using var attempt=fence==null ? null : new AiExecutionUsage.Outcome();
        var recovery=fence!=null && deliveries!=null ? new ReviewConversation(deliveries,fence,job,book,save) : null;
        Task<CharacterEntry?> Reflect(SavedRun confirmed)
        {
            Task<CharacterEntry?> Write()=>reviewer.ReflectAsync(book,save,
                ReferenceEquals(confirmed,save) ? null : confirmed.Moments[^1].Connections?.SingleOrDefault());
            return recovery==null ? Write() : recovery.ReflectAsync(Write);
        }
        var (state,reviewed,reflection) = await ReadingOrchestrator.ReviewAsync(settings,ticket.Work,save.State,save,
            ()=>recovery==null ? Assess() : recovery.AssessAsync(Assess),
            ()=>recovery==null ? Recall() : recovery.RecallAsync(Recall),Reflect,
            reviewer.AgentAsync,bus=>StoryWriter.RegisterEvidence(bus,book,save),save.Moments[^1].Chapter,token,
            durable:recovery!=null);
        if (!ReferenceEquals(state,save.State)) reviewed = reviewed with { State=state };
        if (reflection is { } entry)
            reviewed = reviewed with { Moments=[.. reviewed.Moments.SkipLast(1),reviewed.Moments[^1] with {Reflection=entry}] };
        token.ThrowIfCancellationRequested();
        if (attempt?.Transient==true)
        {
            ticket.ProviderFailure=true;
            if (fence is {Attempt:<3}) throw new IOException("A local review provider is temporarily unavailable.");
        }
        if (ReferenceEquals(save,reviewed)) return null;
        // Once accepted the atomic write must finish even on a disconnect.
        var stored=await store.WriteAsync(owner,book,reviewed with
            {ReviewFence=fence,ReviewedOperation=fence?.Request.Key.Operation},row.Revision);
        personal?.Committed();
        chapterPlanning?.Schedule(owner,book,stored);
        return stored;
    }
}
