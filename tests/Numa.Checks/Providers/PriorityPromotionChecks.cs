using System.Text.Json;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PriorityPromotionChecks
{
    private static readonly TimeSpan Timeout=TimeSpan.FromSeconds(8);
    private static TaskCompletionSource Signal()=>new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal static async Task RunAsync()
    {
        await QueueAsync();
        await RunningAsync();
        Console.WriteLine("Passed selected draft promotion, owner rotation, protected repair and review, cancellation and replay.");
    }

    private static async Task QueueAsync()
    {
        var executor=new AiExecutor();
        var owner=new ReadingJob("reader",Guid.NewGuid(),1,"edition",Guid.NewGuid());
        var peer=owner with {Owner="peer",ReadingId=Guid.NewGuid()};
        var order=new List<string>();
        var hold=Signal();
        var entered=Signal();
        async Task<string> Start(ReadingJob job,string task,ReadingPriority priority,
            DraftPriority? selection=null,CancellationToken token=default)
        {
            using var work=new ReadingWork(job with {Operation=Guid.NewGuid()},executor:executor);
            return await ReadingWork.InferAsync("Prose writer",task,true,"local",priority,async ct=>
            {
                if (task=="hold")
                {
                    entered.TrySetResult();
                    await hold.Task.WaitAsync(ct);
                }
                order.Add(task);
                return task;
            },token,localWriter:true,selection:selection);
        }
        AiJobSnapshot Find(string task)=>executor.Snapshot(owner.Owner,owner.ReadingId,owner.EditionDigest)
            .Single(q=>q.Task==task);
        var selection=new DraftPriority();
        using var lifetime=new CancellationTokenSource();
        var blocker=Start(peer,"hold",ReadingPriority.Committed);
        await entered.Task.WaitAsync(Timeout);
        var optional=Start(owner,"optional",ReadingPriority.Speculative);
        var review=Start(owner,"review",ReadingPriority.Committed);
        var selected=Start(owner,"chosen",ReadingPriority.Speculative,selection);
        var first=Start(owner,"prior",ReadingPriority.Foreground);
        var second=Start(peer,"peer",ReadingPriority.Foreground);
        var cancelled=new DraftPriority();
        var leaving=Start(owner,"leaving",ReadingPriority.Speculative,cancelled,lifetime.Token);
        var withdrawn=Start(owner,"withdrawn",ReadingPriority.Speculative);
        var before=Find("chosen");
        try
        {
            selection.Promote();
            selection.Promote();
            var promoted=Find("chosen");
            Check.That(before is {CanCancel:true,Status:AiJobStatus.Queued,Priority:"Preparation"} &&
                promoted is {CanCancel:false,Status:AiJobStatus.Queued,Priority:"Selected turn",WasPrepared:true} &&
                promoted.Id==before.Id && promoted.QueuedAt==before.QueuedAt &&
                Find("optional") is {CanCancel:true,Priority:"Preparation"} &&
                Find("review") is {CanCancel:true,Priority:"Background"} &&
                !await executor.CancelAsync(owner.Owner,owner.ReadingId,owner.EditionDigest,promoted.Id),
                "Choosing a waiting inference must transfer its exact receipt and leave sibling jobs alone.");
            cancelled.Promote();
            lifetime.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(()=>leaving.WaitAsync(Timeout),
                "A promoted waiter escaped cancellation of its owning lifetime.");
            Check.That(await executor.CancelAsync(owner.Owner,owner.ReadingId,owner.EditionDigest,Find("withdrawn").Id),
                "An unrelated speculative request could not be withdrawn.");
            await Check.ThrowsAsync<OperationCanceledException>(()=>withdrawn.WaitAsync(Timeout),
                "An unrelated withdrawn request ran.");
        }
        finally { hold.TrySetResult(); }
        await Task.WhenAll(blocker,optional,review,selected,first,second).WaitAsync(Timeout);
        Check.That(order.SequenceEqual(["hold","prior","peer","chosen","review","optional"]) &&
            Find("chosen") is {Priority:"Selected turn",Status:AiJobStatus.Completed} && executor.ActiveCount==0,
            "Promotion broke owner rotation, jumped an earlier click, duplicated work or stranded a slot.");
    }

    private sealed class Local : IStoryProvider
    {
        internal readonly TaskCompletionSource Started=Signal(),Release=Signal();
        internal int Calls;
        public bool Enabled=>true;
        public bool UsesLocalWriting=>true;
        public string LocalWritingModel=>"local-1";
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken token=default)=>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new("local","Test model",true)]);

        public async Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            if (Interlocked.Increment(ref Calls)==1)
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
                // Invalid shape forces the existing single repair pass.
                return JsonSerializer.SerializeToElement(new {malformed=true});
            }
            return task==StoryTask.Prose
                ? JsonSerializer.SerializeToElement(new {passage="The hatch shut with a soft click."})
                : WritingQualityChecks.Approval;
        }
    }

    private static async Task RunningAsync()
    {
        const string owner="priority-reader";
        var catalog=ProviderAccountingChecks.CreateCatalog();
        var book=catalog.Latest.Single();
        var store=new MemoryStore();
        var account=await store.BookOwnerAsync(owner,book.Book.Id);
        var credit=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var model=new Local();
        var library=new ReaderLibrary(catalog,store,account,new(model),new(model,credit),credit);
        var start=await library.StartAsync(book.Book.Id);
        var view=await library.SetGenerationAsync(start.Id,start.Revision,new(GenerationMode.FullyDynamic,20,50)
            {Model=ReadingModelOption.LocalId,PrepareChoices=true});
        var id=view.Choices.Single().Id;
        var executor=credit.Executor;
        IReadOnlyList<AiJobSnapshot> Snapshot()=>executor.Snapshot(owner,view.Id,book.Digest);
        using var lifetime=new CancellationTokenSource();
        var batch=library.PrepareChoicesAsync(view,null,null,1,1,lifetime.Token);
        var waiting=Signal();
        Task<ReadingView> turn;
        try
        {
            await model.Started.Task.WaitAsync(Timeout);
            var job=Snapshot().Single();
            library.SelectPreparedChoice(view,id);
            lifetime.Cancel();
            Check.That(job is {Priority:"Preparation",CanCancel:true,Status:AiJobStatus.Running} &&
                Snapshot().Single() is {Priority:"Selected turn",CanCancel:false,Status:AiJobStatus.Running} next &&
                next.Id==job.Id && !await executor.CancelAsync(owner,view.Id,book.Digest,job.Id),
                "A selected running draft remained cancellable from the monitor or was duplicated.");
            turn=library.WithProgress(stage=>{if (stage==ReadingStage.FinishingPassage) waiting.TrySetResult();})
                .WithSnapshot(view).ChooseAsync(view.Id,view.Revision,id,view.SubmissionId);
            await waiting.Task.WaitAsync(Timeout);
        }
        finally { model.Release.TrySetResult(); }
        await Task.WhenAll(turn,batch).WaitAsync(Timeout);
        var jobs=Snapshot();
        Check.That(model.Calls==3 && jobs.Count==3 && jobs.Count(j=>j.Agent=="Prose writer")==2 &&
            jobs.Count(j=>j.Agent=="Narrative reviewer")==1 &&
            jobs.All(j=>j is {WasPrepared:true,Priority:"Selected turn",CanCancel:false,Status:AiJobStatus.Completed}) &&
            executor.RecentUse(owner,view.Id,book.Digest,model.LocalWritingModel) is {Reused:1,Discarded:0} &&
            turn.Result.History.Count==2 && turn.Result.Paragraphs.First()=="The hatch shut with a soft click.",
            "The repair and review must inherit the selection, replay once and preserve preparation origin.");
    }
}
