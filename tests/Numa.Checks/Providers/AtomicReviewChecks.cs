using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

// Simulate process loss with separate coordinators sharing only a test
// store. No live database, inference or account is used.
internal static class AtomicReviewChecks
{
    private static readonly TimeSpan Limit=TimeSpan.FromSeconds(8);
    private enum Scenario { Restart, Presentation, Rejected, Withdraw, Hosted }

    private sealed class Store : MemoryStore,IAtomicReviewStore
    {
        private readonly Lock gate=new();
        internal int Atomic,Presented,Claims;
        internal bool Reject,Transient;
        internal ReviewRequest? Pending;
        private ReviewLease? active;

        public Task<(StoredRun Row,bool Enqueued)> WriteWithReviewAsync(string owner,PublishedBook book,
            SavedRun save,int expected,ReviewRequest request,CancellationToken token=default)
        {
            lock (gate)
            {
                Check.That(request.Key==new ReviewKey(owner,save.State.Id,expected+1,book.Digest,save.LastSubmission!.Id) &&
                    save.ReviewFence==null && save.Generation?.Model==ReadingModelOption.LocalId,
                    "The queue marker did not match the authorised reading write.");
                var row=base.WriteAsync(owner,book,save,expected,token).GetAwaiter().GetResult();
                Atomic++;
                if (!Reject) Pending=request;
                return Task.FromResult((row,!Reject));
            }
        }

        public override Task<StoredRun> WriteAsync(string owner,PublishedBook book,SavedRun save,int? expected,
            CancellationToken token=default)
        {
            lock (gate)
            {
                if (save.ReviewFence is {} lease)
                {
                    if (lease!=active || expected!=lease.Request.Key.Revision ||
                        save.ReviewedOperation!=lease.Request.Key.Operation)
                        throw new InvalidOperationException("The annotation lease expired.");
                    active=null;
                    save=save with {ReviewFence=null};
                }
                else save=save with {ReviewedOperation=null};
                return base.WriteAsync(owner,book,save,expected,token);
            }
        }

        public Task<bool> OfferAsync(ReviewRequest request,CancellationToken token)
        {
            lock (gate)
            {
                Presented++;
                if (Reject || Pending!=null || active!=null) return Task.FromResult(false);
                Pending=request;
                return Task.FromResult(true);
            }
        }

        public Task<ReviewLease?> ClaimAsync(string model,ReviewKey? key,CancellationToken token)
        {
            lock (gate)
            {
                if (Pending==null || Pending.Model!=model || key!=null && key!=Pending.Key)
                    return Task.FromResult<ReviewLease?>(null);
                active=new(Pending,Guid.NewGuid(),++Claims);
                Pending=null;
                return Task.FromResult<ReviewLease?>(active);
            }
        }

        public Task<bool> ActiveAsync(ReviewLease lease,CancellationToken token)
        {
            lock (gate)
            {
                if (Transient) { Transient=false; throw new TimeoutException("Transient fixture delay."); }
                return Task.FromResult(active==lease);
            }
        }

        public Task FinishAsync(ReviewLease lease,bool retry,CancellationToken token)
        {
            lock (gate)
                if (active==lease)
                {
                    if (retry) Pending=lease.Request;
                    active=null;
                }
            return Task.CompletedTask;
        }

        public Task WithdrawAsync(string owner,Guid readingId,int revision,CancellationToken token)
        {
            lock (gate)
                if ((Pending ?? active?.Request)?.Key is {} key && key.Owner==owner &&
                    key.ReadingId==readingId && key.Revision<=revision)
                {
                    active=null;
                    Pending=null;
                }
            return Task.CompletedTask;
        }

        public Task<string?> StatusAsync(string owner,Guid readingId,int revision,CancellationToken token)
        {
            lock (gate)
            {
                var key=(Pending ?? active?.Request)?.Key;
                return Task.FromResult<string?>(key!=null && key.Owner==owner && key.ReadingId==readingId &&
                    key.Revision==revision ? active!=null ? "Running" : "Queued" : null);
            }
        }
    }

    internal static async Task RunAsync()
    {
        foreach (var scenario in Enum.GetValues<Scenario>()) await ExerciseAsync(scenario);
        await ObserverAsync();
        Console.WriteLine("Passed atomic local admission, consent gate, capacity refusal, remote recovery, withdrawal and hosted isolation.");
    }

    private static async Task ExerciseAsync(Scenario scenario)
    {
        const string owner="arrival-reader";
        var harbour=ProfileMemoryChecks.Room();
        harbour.Scenes[0].Actions[0]=new() {Id="repair",Label="Repair the winch",Passage=ParallelArrivalChecks.Repair,Minutes=1};
        var source=JsonSerializer.SerializeToNode(harbour,JsonSerializerOptions.Web)!;
        source["cover"]="cover.png";
        if (scenario==Scenario.Presentation)
            source["scenes"]![0]!["contentNotice"]=JsonSerializer.SerializeToNode(new ContentNotice("A dangerous crossing."),JsonSerializerOptions.Web);
        var catalog=ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(source));
        var book=catalog.Latest.Single();
        var store=new Store {Reject=scenario==Scenario.Rejected};
        var account=await store.BookOwnerAsync(owner,book.Book.Id);
        var meter=new ReadingGenerationChecks.Meter();
        var credit=new AiCreditAccess(meter);
        var model=new ParallelArrivalChecks.Model(credit,scenario!=Scenario.Hosted,ParallelArrivalChecks.Failure.None);
        await using var services=new ServiceCollection().AddSingleton(catalog).AddSingleton<IReadingStore>(store)
            .AddSingleton(credit).AddScoped(_=>new StoryWriter(model)).BuildServiceProvider(validateScopes:true);
        var scopes=services.GetRequiredService<IServiceScopeFactory>();
        await using var initial=new ArrivalCoordinator(scopes,ledger:store,options:new(true));
        await using var remote=new ArrivalCoordinator(scopes,ledger:store,options:new(true));
        var worker=new ReviewRecovery(store,scopes,new(),NullLogger<ReviewRecovery>.Instance);
        ReaderLibrary Library(ArrivalCoordinator arrivals)=>new(catalog,store,account,new(model),new(model,credit),
            credit,arrivals:arrivals);
        var reader=Library(initial);
        var start=await reader.StartAsync(book.Book.Id);
        var ready=await reader.SetGenerationAsync(start.Id,start.Revision,new(GenerationMode.FullyDynamic,25,80)
            {Model=model.Id,ReviewProfiles=true,CharacterJournal=true});
        model.Reading=ready.Id;
        model.Submission=ready.SubmissionId;
        if (scenario!=Scenario.Withdraw) model.Release.TrySetResult();
        try
        {
            var view=await reader.WithSnapshot(ready).ChooseAsync(ready.Id,ready.Revision,"repair",ready.SubmissionId);
            if (scenario==Scenario.Hosted)
            {
                await view.Arrival!.Scheduled!.WaitAsync(Limit);
                Check.That(store.Atomic==0 && store.Presented==0 && store.Claims==0 && model.Calls==3,
                    "A hosted review entered the durable worker or failed to run through its existing scope.");
                return;
            }
            if (scenario==Scenario.Rejected)
            {
                Check.That(store.Atomic==1 && view.Arrival==null && view.GenerationNotice?.Contains("could not be queued")==true &&
                    view.Revision==ready.Revision+1 && !await worker.RecoverOneAsync(default) && model.Calls==0,
                    "A refused review lost a saved turn or pretended work was queued.");
                return;
            }
            if (scenario==Scenario.Presentation)
            {
                Check.That(view.Notices.Count>0 && store.Atomic==0 && store.Presented==0 &&
                    view.Arrival?.Scheduled==null && !await worker.RecoverOneAsync(default),
                    "A presentation-gated turn dispatched a review before the reader saw the passage.");
                var review=reader.ReviewArrivalAsync(view,default);
                Check.That(store.Presented==1 && await worker.RecoverOneAsync(default) &&
                    (await review.WaitAsync(Limit)).Revision==view.Revision+1 && model.Calls==3,
                    "The authorized presentation did not release its single review.");
                return;
            }
            Check.That(store.Atomic==1 && store.Presented==0 && store.Pending!=null && model.Calls==0,
                "The local marker was not visible at the same time as the saved turn.");
            await initial.DisposeAsync();
            var second=Library(remote);
            var rejoined=await second.OpenAsync(view.Id);
            Check.That(rejoined.Arrival?.Scheduled!=null && store.Presented==0,
                "A remote observer either missed the committed review or submitted it again.");
            if (scenario==Scenario.Withdraw)
            {
                var run=worker.RecoverOneAsync(default);
                await model.ProfileStarted.Task.WaitAsync(Limit);
                var marked=await second.WithSnapshot(rejoined).BookmarkAsync(view.Id,view.Revision).WaitAsync(Limit);
                await run.WaitAsync(Limit);
                Check.That(marked.Revision==view.Revision+1 && marked.Bookmarks.Count==1 &&
                    !await worker.RecoverOneAsync(default) && ReaderLibrary.Reflections(marked).Count==0,
                    "A withdrawn local lease was requeued after a confirmed foreground mutation.");
                await Check.ThrowsAsync<InvalidOperationException>(()=>second.WithSnapshot(rejoined)
                    .SetGenerationAsync(view.Id,view.Revision,GenerationSettings.Authored),
                    "An unrelated bookmark was accepted as the certified review.");
                return;
            }
            store.Transient=true;
            Check.That(await worker.RecoverOneAsync(default) && store.Pending!=null && model.Calls==0,
                "A temporary worker failure lost the pending review.");
            meter.Busy=true;
            Check.That(await worker.RecoverOneAsync(default) && !await worker.RecoverOneAsync(default) &&
                model.Calls==3 && store.Claims==2,"A retry repeated work or could not recover behind the foreground lock.");
            meter.Busy=false;
            var updated=await second.WithSnapshot(rejoined).BookmarkAsync(view.Id,view.Revision);
            Check.That(updated.Revision==view.Revision+2 && ReaderLibrary.Reflections(updated).Count==1 &&
                updated.Snapshot?.Save.ReviewedOperation==null,"The foreground click lost a remote annotation or copied its marker.");
        }
        finally { model.Release.TrySetResult(); }
    }

    private static async Task ObserverAsync()
    {
        await using var queue=new ReadingReviewQueue<string>(capacity:2,localSlots:1);
        var job=new ReadingJob("one",Guid.NewGuid(),1,"digest",Guid.NewGuid());
        var hold=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watching=queue.Start(job,true,async token=>
        {
            entered.TrySetResult();
            await hold.Task.WaitAsync(token);
            return "watched";
        },observer:true);
        await entered.Task.WaitAsync(Limit);
        try
        {
            var sibling=job with {Owner="two",ReadingId=Guid.NewGuid()};
            Check.That(await queue.Start(sibling,true,_=>Task.FromResult<string?>("selected")).WaitAsync(Limit)=="selected",
                "Waiting for a remote receipt monopolized a local inference lane.");
        }
        finally { hold.TrySetResult(); }
        await watching.WaitAsync(Limit);
    }
}
