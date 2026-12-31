using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ChapterRecoveryChecks
{
    private sealed class Pending : IChapterWorkStore
    {
        internal PendingChapterWork[] Batch=[];
        internal int Completed;
        internal bool FailOnce=true;
        public Task<IReadOnlyList<PendingChapterWork>> ClaimChapterWorkAsync(int limit,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<PendingChapterWork>>(Batch.Take(limit).ToArray());
        }
        public Task CompleteChapterWorkAsync(Guid readingId,int revision,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (FailOnce)
            {
                FailOnce=false;
                throw new IOException("Synthetic loss of acknowledgement.");
            }
            if (Batch.Any(b=>b.ReadingId==readingId && b.Revision==revision))
                Interlocked.Increment(ref Completed);
            return Task.CompletedTask;
        }
    }

    private sealed class Windows : MemoryStore,IReadingStore
    {
        internal int Reads;
        internal readonly List<string> Order=[];
        public async Task<JournalWindow> ReadWindowAsync(string owner,Guid id,int? first,int count,CancellationToken token)
        {
            Check.That(first==null && count==JournalWindow.Limit,"Recovery requested an unbounded reading.");
            Reads++;
            Order.Add(owner);
            return JournalWindow.From(await GetAsync(owner,id),first,count);
        }
    }

    internal static async Task RunAsync()
    {
        const string owner="recovery-keeper";
        var catalog=ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(
            ChapterWeavingChecks.Edition(),JsonSerializerOptions.Web));
        var book=catalog.Latest.Single();
        var store=new Windows();
        await store.BookOwnerAsync(owner,book.Book.Id);
        var state=StoryEngine.Start(book.Book);
        var start=ReaderTurn.Open(book,state,MenuComposer.Local(book,state));
        var engine=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
        var low=await engine.AdvanceAsync(book,start,new(Guid.NewGuid(),0,"drain",false,null,null),null);
        var saved=await store.WriteAsync(owner,book,low with
        {
            Generation=new(GenerationMode.FullyDynamic,20,50) { Model="hosted/fixture", ReconcilePassages=true }
        },null);
        var receipt=new PendingChapterWork(owner,state.Id,saved.Revision);
        var pending=new Pending { Batch=[receipt with { Owner="another" },receipt with { Revision=33 },receipt] };
        var plans=new ChapterPlanningChecks.Plans(state.Id,owner,book.Digest) { Head=saved.Revision };
        // Start a new coordinator without any browser, model adapter or reading service.
        await using var coordinator=new ChapterPlanning(plans,pending:pending);
        var recovery=new ChapterRecovery(pending,store,catalog,coordinator,NullLogger<ChapterRecovery>.Instance,
            TimeProvider.System);
        await recovery.RecoverAsync(default);
        await coordinator.WhenIdleAsync(owner,state.Id,book.Digest).WaitAsync(TimeSpan.FromSeconds(8));
        Check.That(store.Reads==3 && plans.Writes==1 && !pending.FailOnce && pending.Completed==0 &&
            JsonSerializer.Deserialize<ChapterPlan>(plans.Saved!.Data,JsonSerializerOptions.Web)!.Scenes
                .Any(s=>s.SceneId=="watch-6" && s.Patches is [{AppliedRevision:1}]),
            "Recovery did not persist the pending edit independently of a page or provider.");
        pending.Batch=[receipt];
        await recovery.RecoverAsync(default);
        Check.That(pending.Completed==1 && plans.Writes==1 && plans.Loads==1,
            "An unacknowledged result reran instead of settling the saved version.");
        await using var remoteReader=new ChapterPlanning(plans,options:new(External:true));
        remoteReader.Schedule(owner,book,saved);
        var job=new ReadingJob(owner,state.Id,saved.Revision,book.Digest,Guid.NewGuid());
        var delivered=await remoteReader.ForTurnAsync(job,book.Book,saved.Save);
        Check.That(delivered?.Scenes.Any(s=>s.SceneId=="watch-6")==true &&
            remoteReader.Current(job,book.Book,saved.Save)==null && plans.Writes==1 &&
            await remoteReader.ForTurnAsync(job with {Owner="another"},book.Book,saved.Save)==null,
            "The external reader did not consume the worker's plan in isolation.");
        var good=plans.Saved;
        plans.Saved=good! with {Data=[1]};
        Check.That(await remoteReader.ForTurnAsync(job,book.Book,saved.Save)==null,"A malformed worker reply was trusted.");
        plans.Saved=good;
        var revoked=await store.WriteAsync(owner,book,saved.Save with { Generation=null },saved.Revision);
        pending.Batch=[receipt,receipt with { Revision=revoked.Revision }];
        await recovery.RecoverAsync(default);
        var current=await store.GetAsync(owner,state.Id);
        Check.That(pending.Completed==2 && current.Revision==revoked.Revision && current.Updated==revoked.Updated &&
            current.Save.Generation==null && plans.Writes==1,"Recovery advanced a reading or ignored revoked consent.");
        store.Order.Clear();
        pending.Batch=[receipt,receipt,receipt with {Owner="another"}];
        await recovery.RecoverAsync(default);
        Check.That(store.Order.SequenceEqual([owner,"another",owner]),"A busy owner monopolized a recovery batch.");
        await ResumeAsync(false);
        await ResumeAsync(true);
        Console.WriteLine("Passed fair chapter recovery, pressure, resumable checkpoints, lost acknowledgement and opt-out.");
    }

    private static async Task ResumeAsync(bool restart)
    {
        const string owner="quay-reader";
        int scenes=restart ? ChapterPlan.MaximumHorizon+8 : 90;
        var catalog=ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(
            ChapterAgentChecks.Edition(scenes,longRoute:true).Book,JsonSerializerOptions.Web));
        var book=catalog.Latest.Single();
        var store=new Windows();
        await store.BookOwnerAsync(owner,book.Book.Id);
        var state=book.StartReading(null);
        var row=await store.WriteAsync(owner,book,ReaderTurn.Open(book,state,MenuComposer.Local(book,state)) with
        {
            Generation=new(GenerationMode.FullyDynamic,20,50) {Model="hosted/fixture",ReconcilePassages=true}
        },null);
        var pending=new Pending {FailOnce=false,Batch=[new(owner,state.Id,row.Revision)]};
        var plans=new ChapterPlanningChecks.Plans(state.Id,owner,book.Digest) {Head=row.Revision};
        var credits=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var fast=new ChapterExecutionOptions {SweepDelay=TimeSpan.FromMilliseconds(10)};
        var limit=TimeSpan.FromSeconds(8);
        string Status(ChapterPlanning planner)=>planner.Coverage(owner,state.Id,book.Digest,row.Revision);
        async Task Recover(ChapterPlanning planner)
        {
            var recovery=new ChapterRecovery(pending,store,catalog,planner,NullLogger<ChapterRecovery>.Instance,
                TimeProvider.System);
            await recovery.RecoverAsync(default);
            await planner.WhenIdleAsync(owner,state.Id,book.Digest).WaitAsync(limit);
        }
        await using var coordinator=new ChapterPlanning(plans,pending:pending,credits:credits,options:fast);
        int firstHorizon;
        // A different reader holds an inference slot. The initial window
        // has no changes, but the next sweep must still have a checkpoint.
        using (var lifetime=new CancellationTokenSource())
        using (var busy=credits.Executor.Admit(new("elsewhere",Guid.NewGuid(),0,"other",
            new(GenerationMode.FullyDynamic,20,50) {Model="local",PrepareChoices=true},"fixture",null,null),
            lifetime,null) ?? throw new InvalidOperationException("Failed to simulate a busy reader."))
        {
            await Recover(coordinator);
            var plan=JsonSerializer.Deserialize<ChapterPlan>(plans.Saved!.Data,JsonSerializerOptions.Web)!;
            firstHorizon=plan.Horizon;
            Check.That(Status(coordinator)=="Deferred" && !coordinator.Completed(owner,state.Id,book.Digest,row.Revision) &&
                plan is {Expandable:true,Scanned.Count:>0,Scenes.Count:0,Focus.Count:0,Dependencies.Count:0} &&
                plans.Writes==1 && pending.Completed==0,"A busy sweep lost or prematurely acknowledged an empty checkpoint.");
            await Recover(coordinator);
            Check.That(Status(coordinator)=="Deferred" && plans.Writes==1 && pending.Completed==0,
                "Redelivery duplicated a partial scan or cleared a deferred marker.");
            if (!restart)
            {
                await Recover(coordinator);
                var advanced=JsonSerializer.Deserialize<ChapterPlan>(plans.Saved!.Data,JsonSerializerOptions.Web)!;
                Check.That(advanced.Horizon>firstHorizon && plans.Writes>1,
                    $"A busy neighbour starved the next bounded pass at {firstHorizon} scenes ({Status(coordinator)}).");
                for (int attempt=0;attempt<8 && !coordinator.Completed(owner,state.Id,book.Digest,row.Revision);attempt++)
                    await Recover(coordinator);
                Check.That(Status(coordinator)=="Complete" && pending.Completed==1,
                    "Unrelated continuous inference starved final coverage.");
            }
        }
        if (restart) coordinator.Forget(owner,state.Id);
        await using var peer=new ChapterPlanning(plans,pending:pending,credits:credits,options:fast);
        var ready=restart ? peer : coordinator;
        if (restart) await Recover(ready);
        var final=JsonSerializer.Deserialize<ChapterPlan>(plans.Saved!.Data,JsonSerializerOptions.Web)!;
        var expected=Math.Min(scenes,ChapterPlan.MaximumHorizon);
        var writes=1+(expected-firstHorizon+ChapterPlan.MaximumScenes-1)/ChapterPlan.MaximumScenes;
        Check.That(Status(ready)==(restart ? "At capacity" : "Complete") &&
            ready.Completed(owner,state.Id,book.Digest,row.Revision) &&
            ready.Coverage("stranger",state.Id,book.Digest,row.Revision)=="Waiting" &&
            final.Horizon==expected && !final.Expandable && final.Capped==restart && pending.Completed==1 &&
            plans.Loads==(restart ? 2 : 1) && plans.Writes==writes &&
            credits.Executor.Snapshot(owner,state.Id,book.Digest).Count==0,
            "The same head could not resume from a checkpoint without additional model work.");
    }
}
