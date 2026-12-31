using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ParallelArrivalChecks
{
    internal const string Repair = "Sol fixes the winch with a pin from the broken compass.";
    private const string Reflection = "I used the broken compass after all. Its pin fixed the winch.";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    internal enum Failure { None, Profile, JournalReview }

    internal sealed class TestLedger(string loseAcknowledgement="Character journal") : IReviewLedger,IAgentDeliveryStore
    {
        private ReviewLease? pending;
        private ReviewLease? issued;
        private readonly Dictionary<Guid,AgentDelivery> deliveries=[];
        internal int Resumed;
        public Task<AgentDelivery?> BeginDeliveryAsync(ReviewLease lease,AgentEnvelope message,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var key=lease.Request.Key;
            lock (deliveries)
            {
                if (lease!=issued || key.Operation!=message.ConversationId) return Task.FromResult<AgentDelivery?>(null);
                if (deliveries.TryGetValue(message.Id,out var prior))
                {
                    Check.That(prior.Message==message && prior.Completed!=null && prior.Attempt<lease.Attempt,
                        "A delivery changed identity or ran twice within one lease.");
                    Resumed++;
                    return Task.FromResult<AgentDelivery?>(prior);
                }
                var now=DateTimeOffset.UtcNow;
                var item=new AgentDelivery(message,key.Revision,key.Operation,"Pending",lease.Attempt,now,null,
                    now.AddMinutes(10),null);
                deliveries.Add(message.Id,item);
                return Task.FromResult<AgentDelivery?>(item);
            }
        }

        public Task<bool> CompleteDeliveryAsync(ReviewLease lease,AgentEnvelope message,byte[] checkpoint,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            lock (deliveries)
            {
                Check.That(lease==issued && deliveries[message.Id].Completed==null,
                    "A stale delivery overwrote an accepted checkpoint.");
                deliveries[message.Id]=deliveries[message.Id] with
                    { Status="Completed",Completed=DateTimeOffset.UtcNow,Checkpoint=checkpoint };
                if (message.Recipient==loseAcknowledgement && lease.Attempt==1)
                    throw new IOException("Synthetic worker loss after persistence and before acknowledgement.");
                return Task.FromResult(true);
            }
        }

        public Task<IReadOnlyList<AgentDelivery>> DeliveriesAsync(string owner,Guid readingId,string digest,
            CancellationToken token)=>throw new NotSupportedException();
        internal bool Finished;
        public Task<bool> OfferAsync(ReviewRequest request,CancellationToken token)
        {
            pending=new(request,Guid.NewGuid(),1);
            return Task.FromResult(true);
        }
        public Task<ReviewLease?> ClaimAsync(string model,ReviewKey? key,CancellationToken token)
        {
            if (pending==null || model!=pending.Request.Model || key!=null && key!=pending.Request.Key)
                return Task.FromResult<ReviewLease?>(null);
            issued=pending;
            pending=null;
            return Task.FromResult<ReviewLease?>(issued);
        }
        public Task<bool> ActiveAsync(ReviewLease lease,CancellationToken token)=>Task.FromResult(issued==lease);
        public Task FinishAsync(ReviewLease lease,bool retry,CancellationToken token)
        {
            Finished=lease==issued && !retry;
            if (retry && issued==lease) pending=new(lease.Request,Guid.NewGuid(),lease.Attempt+1);
            issued=null;
            return Task.CompletedTask;
        }
        public Task WithdrawAsync(string owner,Guid id,int revision,CancellationToken token)
        {
            issued=pending=null;
            return Task.CompletedTask;
        }
        public Task<string?> StatusAsync(string owner,Guid id,int revision,CancellationToken token)=>
            Task.FromResult<string?>(issued==null ? null : "Running");
    }

    // Hold each independent request at the provider boundary. The hosted
    // test cannot release the first one until the second really enters.
    internal sealed class Model(AiCreditAccess credit, bool local, Failure failure) : IStoryProvider
    {
        private int running;
        internal int Calls;
        internal bool Overlap;
        internal readonly TaskCompletionSource ProfileStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource JournalStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string Id => local ? ReadingModelOption.LocalId : "fixture/parallel";
        public bool Enabled => credit.Current?.Model == Id;
        public bool UsesLocalWriting => local;
        public string? LocalWritingModel => local ? "serial-fixture" : null;
        internal Guid Reading, Submission;

        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new(Id, "Fixture", local)]);

        public async Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            var data = (JsonElement)input;
            // Decline the foreground rewrite so the delivered action remains
            // exactly the approved text and qualifies for conduct analysis.
            if (task == StoryTask.Prose && data.TryGetProperty("approvedOutcome", out _)) return null;
            Check.That(credit.Current is { MaximumCents: 25, ReadingLimitCents: 80 } auth && auth.Model == Id &&
                auth.ReadingId == Reading && auth.Operation == Submission && cancellationToken.CanBeCanceled,
                "A background role lost the selected reading's authority or cancellation.");
            Interlocked.Increment(ref Calls);
            if (Interlocked.Increment(ref running) > 1) Overlap = true;
            try
            {
                if (data.TryGetProperty("deliveredConduct", out var conduct))
                {
                    Check.That(task == StoryTask.Reasoning && conduct.GetProperty("passage").GetProperty("1").GetString() == Repair,
                        "The profile review did not use the committed action.");
                    ProfileStarted.SetResult();
                    await Release.Task.WaitAsync(Limit, cancellationToken);
                    if (failure == Failure.Profile) throw new IOException("Synthetic profile failure.");
                    return JsonSerializer.SerializeToElement(new
                    {
                        scores = new[] { new { performer = "Sol", line = 1, trait = "resourcefulness", value = 90, confidence = 92 } }
                    });
                }
                if (data.TryGetProperty("characterJournal", out var material))
                {
                    Check.That(task == StoryTask.Prose && material.GetProperty("outcome").GetString() == Repair &&
                        material.GetProperty("earlier").GetArrayLength() == 0 &&
                        !data.GetRawText().Contains("resourcefulness"), "Journal work used a provisional profile result.");
                    JournalStarted.SetResult();
                    await Release.Task.WaitAsync(Limit, cancellationToken);
                    return JsonSerializer.SerializeToElement(new { evidence = "pin from the broken compass", entry = Reflection });
                }
                Check.That(task == StoryTask.Reasoning && data.TryGetProperty("journalCheck", out _) &&
                    JournalStarted.Task.IsCompletedSuccessfully, "The journal assessment preceded its own draft.");
                if (failure == Failure.JournalReview) throw new HttpRequestException("Synthetic journal failure.");
                return JsonSerializer.SerializeToElement(new
                {
                    firstPerson = true, faithful = true, @private = true, voice = true, noNewFacts = true, noPrediction = true
                });
            }
            finally { Interlocked.Decrement(ref running); }
        }
    }

    internal static async Task RunAsync()
    {
        var harbour = ProfileMemoryChecks.Room();
        harbour.Scenes[0].Actions[0] = new() { Id = "repair", Label = "Repair the winch", Passage = Repair, Minutes = 1 };
        var source = JsonSerializer.SerializeToNode(harbour, JsonSerializerOptions.Web)!;
        source["cover"] = "cover.png";
        var catalog = ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(source));
        await ExerciseAsync(catalog, false, Failure.None);
        await ExerciseAsync(catalog, true, Failure.None);
        await ExerciseAsync(catalog,true,Failure.None,recover:true);
        await ExerciseAsync(catalog, false, Failure.Profile);
        await ExerciseAsync(catalog, false, Failure.JournalReview);
        await DetachedAsync(catalog,false);
        await DetachedAsync(catalog,true);
        await QueueAsync();
        Console.WriteLine("Passed server-triggered reviews, tab disconnect, rejoin, interruption and committed job isolation.");
    }

    private static async Task DetachedAsync(BookCatalog catalog,bool interrupt)
    {
        var book=catalog.Latest.Single().Book;
        var store=new MemoryStore();
        var meter=new ReadingGenerationChecks.Meter();
        var credit=new AiCreditAccess(meter);
        var model=new Model(credit,false,Failure.None);
        const string owner="detached-reader";
        var account=await store.BookOwnerAsync(owner,book.Id);
        var resolved=0;
        await using var services=new ServiceCollection().AddSingleton(catalog).AddSingleton<IReadingStore>(store)
            .AddSingleton(credit).AddScoped(_ =>
            {
                Interlocked.Increment(ref resolved);
                Check.That(credit.Current==null && ReadingWork.Current==null,"The background scope inherited a model lease.");
                return new StoryWriter(model);
            }).AddSingleton<ArrivalCoordinator>().BuildServiceProvider(validateScopes:true);
        var arrivals=services.GetRequiredService<ArrivalCoordinator>();
        ReaderLibrary Library()=>new(catalog,store,account,new(model),new(model,credit),credit,arrivals:arrivals);
        var reader=Library();
        var opening=await reader.StartAsync(book.Id);
        var ready=await reader.SetGenerationAsync(opening.Id,opening.Revision,
            new(GenerationMode.FullyDynamic,25,80) { Model=model.Id,ReviewProfiles=true,CharacterJournal=true });
        model.Reading=ready.Id;
        model.Submission=ready.SubmissionId;
        var current=await reader.WithProgress(_=>{}).WithSnapshot(ready)
            .ChooseAsync(ready.Id,ready.Revision,"repair",ready.SubmissionId);
        try
        {
            // Neither the page nor a browser timer has requested a review.
            await Task.WhenAll(model.ProfileStarted.Task,model.JournalStarted.Task).WaitAsync(Limit);
            Check.That(current.Arrival?.Scheduled!=null && resolved==1 && model.Calls==2 &&
                (await store.GetAsync(owner,ready.Id)).Revision==current.Revision,
                "The server did not dispatch exactly one scoped review after the turn committed.");
            using var observer=new CancellationTokenSource();
            var watching=reader.ReviewArrivalAsync(current,observer.Token);
            observer.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(()=>watching,"A detached page kept waiting.");
            var second=Library();
            var rejoined=await second.OpenAsync(current.Id);
            meter.Busy=true;
            var replay=await second.WithSnapshot(ready).ChooseAsync(ready.Id,ready.Revision,"repair",ready.SubmissionId);
            meter.Busy=false;
            Check.That(ReferenceEquals(rejoined.Arrival?.Scheduled,current.Arrival!.Scheduled) &&
                ReferenceEquals(replay.Arrival?.Scheduled,current.Arrival.Scheduled) && model.Calls==2,
                "A reconnect or retried receipt restarted or bypassed committed work.");
            if (interrupt)
            {
                var disabled=await second.WithSnapshot(rejoined).SetGenerationAsync(current.Id,current.Revision,
                    GenerationSettings.Authored).WaitAsync(Limit);
                Check.That(disabled.Revision==current.Revision+1 && ReaderLibrary.Reflections(disabled).Count==0 &&
                    model.Calls==2 && await current.Arrival.Scheduled! == null,
                    "A settings change failed to interrupt the original review or saved a partial result.");
                return;
            }
            model.Release.TrySetResult();
            var saved=await current.Arrival.Scheduled!.WaitAsync(Limit);
            var review=await second.ReviewArrivalAsync(rejoined,default);
            Check.That(saved?.Revision==current.Revision+1 && review.Revision==saved.Revision &&
                ReaderLibrary.Reflections(review) is [{ Text:Reflection }] && model.Calls==3,
                "The review was lost after a disconnect or delivered twice.");
            // The original tab has not yet rendered the background merge.
            var marked=await reader.WithSnapshot(current).BookmarkAsync(current.Id,current.Revision);
            Check.That(marked.Revision==current.Revision+2 && marked.Bookmarks.Count==1 &&
                ReaderLibrary.Reflections(marked).Count==1 && model.Calls==3,
                "A confirmed review conflicted with the next foreground save.");
            await Check.ThrowsAsync<InvalidOperationException>(async () =>
                await reader.WithSnapshot(current).SetGenerationAsync(current.Id,current.Revision,GenerationSettings.Authored),
                "A stale tab silently accepted an unrelated bookmark as an annotation.");
        }
        finally { model.Release.TrySetResult(); }
    }

    private static async Task QueueAsync()
    {
        await using var queue=new ReadingReviewQueue<string>(capacity:2,hostedConcurrency:1);
        var job=new ReadingJob("reader-a",Guid.NewGuid(),3,"digest",Guid.NewGuid());
        var other=job with { Owner="reader-b",ReadingId=Guid.NewGuid() };
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string?> Unexpected(CancellationToken _) => throw new InvalidOperationException("Unexpected dispatch");
        var running=queue.Start(job,false,async token=>
        {
            started.TrySetResult();
            await finish.Task.WaitAsync(token);
            return "finished";
        });
        await started.Task.WaitAsync(Limit);
        var queued=queue.Start(other,false,Unexpected);
        Check.That(ReferenceEquals(running,queue.Start(job,false,Unexpected)) &&
            await queue.Start(job with { ReadingId=Guid.NewGuid() },true,Unexpected)==null &&
            queue.Find(job with { Owner="reader-b" })==null,"Duplicate work, overflow or cross-account lookup.");
        await queue.InterruptAsync(other.Owner,other.ReadingId,other.Revision).WaitAsync(Limit);
        await queue.InterruptAsync(job.Owner,job.ReadingId,job.Revision-1);
        Check.That(await queued==null && !running.IsCompleted,"Cancelling a queued reading interrupted its sibling.");
        finish.TrySetResult();
        Check.That(await running.WaitAsync(Limit)=="finished" && queue.Find(job)==null,"A finished job leaked.");
    }

    private static async Task ExerciseAsync(BookCatalog catalog, bool local, Failure failure,bool recover=false)
    {
        var book = catalog.Latest.Single().Book;
        var store = new MemoryStore();
        var credit = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var model = new Model(credit, local, failure);
        const string owner = "parallel-reader";
        var account = await store.BookOwnerAsync(owner, book.Id);
        var library = new ReaderLibrary(catalog, store, account, new(model), new(model, credit), credit);
        var opening = await library.StartAsync(book.Id);
        var ready = await library.SetGenerationAsync(opening.Id, opening.Revision,
            new(GenerationMode.FullyDynamic, 25, 80) { Model = model.Id, ReviewProfiles = true, CharacterJournal = true });
        model.Reading = ready.Id;
        model.Submission = ready.SubmissionId;
        var committed = await library.WithSnapshot(ready).ChooseAsync(ready.Id, ready.Revision, "repair", ready.SubmissionId);
        Check.That(committed.CanReviewArrival && model.Calls == 0, "Review work must wait for a committed choice.");
        async Task<ReadingView> Recover()
        {
            var job=new ReadingJob(owner,ready.Id,committed.Revision,committed.Snapshot!.Save.EditionDigest,model.Submission);
            var request=ReviewRecovery.Request(job,committed.Arrival!,ready.Generation,model.LocalWritingModel)!;
            Check.That(request!=null && ReviewRecovery.Request(job,committed.Arrival!,
                ready.Generation with {Model="hosted/disabled"},model.LocalWritingModel)==null,
                "A hosted review received a recovery ticket.");
            await using var services=new ServiceCollection().AddSingleton(catalog).AddSingleton<IReadingStore>(store)
                .AddSingleton(credit).AddScoped(_=>new StoryWriter(model)).BuildServiceProvider(validateScopes:true);
            var ledger=new TestLedger();
            await ledger.OfferAsync(request!,default);
            using var recovery=new ReviewRecovery(ledger,services.GetRequiredService<IServiceScopeFactory>(),new(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ReviewRecovery>.Instance);
            var first=recovery.RecoverOneAsync(default);
            Check.That(!await recovery.RecoverOneAsync(default),"Two model workers owned a single reading.");
            Check.That(await first && !ledger.Finished &&
                (await store.GetAsync(owner,ready.Id)).Revision==committed.Revision,
                "The interrupted review published a partial result.");
            using var replacement=new ReviewRecovery(ledger,services.GetRequiredService<IServiceScopeFactory>(),new(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ReviewRecovery>.Instance);
            Check.That(await replacement.RecoverOneAsync(default) && ledger.Finished && ledger.Resumed==2 &&
                !await replacement.RecoverOneAsync(default),"A new worker failed to resume exactly two stage receipts.");
            return await library.GetAsync(ready.Id);
        }
        var review = recover ? Recover() : library.ReviewArrivalAsync(committed, default);
        try
        {
            await model.ProfileStarted.Task.WaitAsync(Limit);
            if (local) Check.That(!model.JournalStarted.Task.IsCompleted, "Local model requests overlapped.");
            else await model.JournalStarted.Task.WaitAsync(Limit);
            var pending = await store.GetAsync(owner, ready.Id);
            Check.That(model.Overlap == !local && !review.IsCompleted && pending.Revision == committed.Revision &&
                pending.Save.Moments[^1].Reflection == null && pending.Save.State.ProfileObservation == null,
                "The provider concurrency policy or the single atomic merge was violated.");
        }
        finally { model.Release.TrySetResult(); }
        var result = await review.WaitAsync(Limit);
        if (!recover) await library.ReviewArrivalAsync(committed, default);
        var saved = await library.GetAsync(ready.Id);
        var assessed = ProfileTimeline.RecentAssessments(book, saved.Snapshot!.Save.State);
        var entries = ReaderLibrary.Reflections(saved);
        var digest=committed.Snapshot!.Save.EditionDigest;
        var exchanges=credit.Executor.Activity.Snapshot(owner,ready.Id,digest);
        var jobs=credit.Executor.Snapshot(owner,ready.Id,digest);
        Check.That(new[]{AgentRole.Characters,AgentRole.Journal,AgentRole.Reviewer}.All(role=>
            jobs.Any(j=>j.Agent==AgentNames.Display(role) &&
                exchanges.Any(e=>e.Id==j.ExchangeId && e.Recipient==j.Agent))),
            "A parent stage claimed another specialist’s inference or lost its exchange.");
        Check.That(model.Overlap == !local && model.Calls == 3 && credit.Current == null &&
            saved.Revision == committed.Revision + 1 && result.Revision == saved.Revision &&
            saved.Snapshot!.Save.State.Revision == 1 && saved.Minute == committed.Minute &&
            saved.Choices.SequenceEqual(committed.Choices) && saved.Paragraphs.SequenceEqual(committed.Paragraphs) &&
            (failure == Failure.Profile ? assessed.Count == 0 : assessed is [{ Cues: [{ Evidence:Repair }] }]) &&
            (failure == Failure.JournalReview ? entries.Count == 0 : entries is [{ Revision:1, Text:Reflection }]),
            "A failed role lost independent work, a rejected draft was saved, or the turn was written more than once.");
    }
}
