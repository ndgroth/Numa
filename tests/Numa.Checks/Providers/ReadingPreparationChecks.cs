using System.Text.Json;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingPreparationChecks
{
    private sealed class Local(AiCreditAccess credit) : IStoryProvider
    {
        public bool Enabled => credit.Current?.Model == ReadingModelOption.LocalId;
        public bool UsesLocalWriting => true;
        public int Calls;
        internal TaskCompletionSource? Hold;
        internal TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Cancelled;
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new("local","Test model",true)]);
        public async Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Check.That(Enabled && credit.Current!.ReadingId.HasValue, "Local model request outside the reading.");
            Interlocked.Increment(ref Calls);
            Started.TrySetResult();
            if (Hold != null)
            {
                try { await Hold.Task.WaitAsync(cancellationToken); }
                catch (OperationCanceledException) { Interlocked.Increment(ref Cancelled); throw; }
            }
            return task == StoryTask.Prose
                ? JsonSerializer.SerializeToElement(new { passage="The hatch shut with a soft click." })
                : WritingQualityChecks.Approval;
        }
    }

    internal static async Task RunAsync()
    {
        const string owner = "prepare-test";
        var catalog = ProviderAccountingChecks.CreateCatalog();
        var book = catalog.Latest.Single();
        var store = new MemoryStore();
        var account = await store.BookOwnerAsync(owner,book.Book.Id);
        var credit = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var provider = new Local(credit);
        var library = new ReaderLibrary(catalog,store,account,new(provider),new(provider,credit),credit);
        var settings = new GenerationSettings(GenerationMode.FullyDynamic,20,50) { Model="local", PrepareChoices=true };
        async Task<ReadingView> Start()
        {
            var v = await library.StartAsync(book.Book.Id);
            return await library.SetGenerationAsync(v.Id,v.Revision,settings);
        }
        var stages = new List<ReadingStage>();
        Task<ReadingView> Commit(ReadingView v) =>
            library.WithProgress(stages.Add).WithSnapshot(v).ChooseAsync(v.Id,v.Revision,v.Choices.Single().Id,v.SubmissionId);

        var opening = await Start();
        await library.PrepareChoicesAsync(opening,null,null,0,4);
        Check.That(provider.Calls==0,"A hidden action was prepared.");
        await library.PrepareChoicesAsync(opening,null,null,1,1);
        await library.PrepareChoicesAsync(opening,null,null,1,4);
        var untouched = await library.GetAsync(opening.Id);
        Check.That(provider.Calls==2 && untouched.Revision==opening.Revision &&
            untouched.History.Count==1 && untouched.Minute==opening.Minute && credit.Current==null,
            "Preparing a visible choice must not advance, save or duplicate the work.");
        var committed = await Commit(opening);
        var replay = await Commit(opening);
        Check.That(!stages.Contains(ReadingStage.FinishingPassage) &&
            committed.Paragraphs.First()=="The hatch shut with a soft click." && provider.Calls==2 &&
            committed.History.Count==2 && replay.Revision==committed.Revision,"Expected validated replay without another model call.");

        var next = await Start();
        provider.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var page = new CancellationTokenSource();
        var work = library.PrepareChoicesAsync(next,null,null,1,4,page.Token);
        await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        library.SelectPreparedChoice(next,next.Choices.Single().Id);
        page.Cancel();
        var submit = Commit(next);
        provider.Hold.SetResult();
        await Task.WhenAll(work,submit).WaitAsync(TimeSpan.FromSeconds(5));
        Check.That(stages.Count(stage=>stage==ReadingStage.FinishingPassage)==1 &&
            provider.Calls==4 && provider.Cancelled==0 && submit.Result.History.Count==2,
            "A selected draft belongs to its submission even after the page token is cancelled.");

        var interrupted = await Start();
        provider.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        work = library.PrepareChoicesAsync(interrupted,null,null,1,1);
        await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        library.CancelPreparation(interrupted);
        await work.WaitAsync(TimeSpan.FromSeconds(5));
        Check.That(provider.Cancelled==1,"Withdrawal did not cancel local inference.");
        provider.Hold = null;
        await library.PrepareChoicesAsync(interrupted,null,null,1,1);
        var updated = await library.BookmarkAsync(interrupted.Id,interrupted.Revision);
        int before = provider.Calls;
        await Commit(updated);
        Check.That(provider.Calls==before+2,"A stale reading revision supplied an earlier draft.");

        // A page switch can cancel work already inside the provider. A later
        // navigation also cancels a selected draft while the turn awaits it,
        // preserving the deterministic choice without another inference.
        foreach (bool selected in new[] { false, true })
        {
            var leaving = await Start();
            using var lifetime = new CancellationTokenSource();
            var previousCalls = provider.Calls;
            var cancelled = provider.Cancelled;
            provider.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            provider.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var job = library.PrepareChoicesAsync(leaving,null,null,1,1,lifetime.Token);
            try
            {
                var limit = TimeSpan.FromSeconds(5);
                await provider.Started.Task.WaitAsync(limit);
                if (!selected)
                {
                    lifetime.Cancel();
                    await job.WaitAsync(limit);
                    Check.That((await library.GetAsync(leaving.Id)).Revision == leaving.Revision,
                        "A page change committed an unchosen turn.");
                }
                else
                {
                    var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var id = leaving.Choices.Single().Id;
                    library.SelectPreparedChoice(leaving,id);
                    lifetime.Cancel();
                    var turn = library.WithProgress(s => { if (s == ReadingStage.FinishingPassage) waiting.TrySetResult(); })
                        .WithSnapshot(leaving).ChooseAsync(leaving.Id,leaving.Revision,id,leaving.SubmissionId);
                    await waiting.Task.WaitAsync(limit);
                    library.CancelPreparation(leaving);
                    var result = await turn.WaitAsync(limit);
                    await job.WaitAsync(limit);
                    Check.That(result.Revision == leaving.Revision+1 && result.History.Count == 2 &&
                        result.Paragraphs.First() == "The hatch clicked shut." && (await Commit(leaving)).Revision == result.Revision,
                        "Closing the page lost or repeated the selected story turn.");
                }
                Check.That(provider.Cancelled == cancelled+1 && provider.Calls == previousCalls+1,
                    "A cancelled draft was left running or restarted on a departed page.");
            }
            finally { provider.Hold.TrySetResult(); }
        }

        var draft = new PreparedNarration();
        int calls=0;
        Task<JsonElement?> Send() => Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(++calls));
        using var cts = new CancellationTokenSource();
        await draft.ResolveAsync(StoryTask.Prose,"write",new { fact=1 },30,Send,cts.Token);
        await draft.ResolveAsync(StoryTask.Prose,"write",new { fact=2 },30,Send,default);
        Check.That(calls==2,"Changed facts must invalidate generated prose.");
        await QueueAsync(settings);
        await SelectionAsync(settings);
        await BudgetAsync(settings);
        await ChangingPagesAsync(settings);
        Console.WriteLine("Passed local preparation, consent, reuse, cancellation and revision checks.");
    }

    private static async Task ChangingPagesAsync(GenerationSettings settings)
    {
        var first = new ReadingPreparation();
        var other = new ReadingPreparation();
        var key = new ReadingPreparation.Position("reader",Guid.NewGuid(),1,"edition",settings,"local-1",null,(0,100));
        var next = key with { Page = (100,200) };
        var oldRequest = first.BeginPage(key.Part,key.Page)!.Value;
        var currentRequest = first.BeginPage(next.Part,next.Page)!.Value;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var limit = TimeSpan.FromSeconds(5);
        var running = first.StartAsync(next,["selected","later"],async (id,_,token) =>
        {
            Check.That(id=="selected","An unrelated branch started after selection.");
            started.SetResult();
            await release.Task.WaitAsync(token);
        },request:currentRequest);
        static Task Unexpected(string id,PreparedNarration draft,CancellationToken token) =>
            throw new InvalidOperationException("Stale preparation: " + id);
        try
        {
            await started.Task.WaitAsync(limit);
            await first.StartAsync(key,["obsolete"],Unexpected,request:oldRequest);
            first.CancelPage(oldRequest);
            var sibling = key with { Reading = Guid.NewGuid() };
            var waiting = other.StartAsync(sibling,["selected"],Unexpected);
            other.Select(sibling.Reading,sibling.Revision,"selected");
            await waiting.WaitAsync(limit);
            Check.That(await other.TakeAsync(sibling,"selected") == null && !running.IsCompleted,
                "A sibling reader cancelled another draft or waited for unrelated work.");
            first.Select(next.Reading,next.Revision,"selected");
            first.CancelPage(currentRequest);
        }
        finally { release.TrySetResult(); }
        await running.WaitAsync(limit);
        Check.That(await first.TakeAsync(next,"selected") != null,
            "A late page request or cancellation replaced the selected draft.");
    }

    private static async Task BudgetAsync(GenerationSettings settings)
    {
        var queue = new ReadingPreparation();
        var key = new ReadingPreparation.Position("reader",Guid.NewGuid(),1,"edition",settings,"local-1",null,null);
        var sent = new List<string>();
        async Task Prepare(string id,PreparedNarration draft,CancellationToken token)
        {
            if (id=="authored") return;
            await draft.ResolveAsync(StoryTask.Prose,"write",new {id},50,() =>
            {
                sent.Add(id);
                return Task.FromResult<JsonElement?>(WritingQualityChecks.Approval);
            },token);
        }
        string[] menu = ["authored","first","second","third"];
        await queue.StartAsync(key,menu,Prepare,1);
        Check.That(sent.SequenceEqual(["first"]),"A fixed outcome consumed the only model slot.");
        await queue.StartAsync(key,menu,Prepare,2);
        Check.That(sent.SequenceEqual(["first","second"]),"An expanded budget repeated a draft or ran too far.");
        queue.Select(key.Reading,key.Revision,"second");
        Check.That(await queue.TakeAsync(key,"first")==null,"An unrelated completed draft survived selection.");
    }

    private static async Task SelectionAsync(GenerationSettings settings)
    {
        var key = new ReadingPreparation.Position("reader",Guid.NewGuid(),1,"edition",settings,"local-1",null,null);
        var timeout = TimeSpan.FromSeconds(5);
        foreach (var selection in new[] { "ready", "running", "queued", "custom" })
        {
            var queue = new ReadingPreparation();
            var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new List<string>();
            CancellationToken current = default;
            var batch = queue.StartAsync(key,["ready","running","queued","last"],async (id,_,token) =>
            {
                started.Add(id);
                if (id != "running") return;
                current = token;
                running.SetResult();
                await release.Task.WaitAsync(token);
            });
            await running.Task.WaitAsync(timeout);
            var choice = selection == "custom" ? null : selection;
            queue.Select(key.Reading,key.Revision,choice);
            Check.That(current.IsCancellationRequested == (selection!="running"),
                "Only the selected model request can continue after a choice.");
            release.TrySetResult();
            await batch.WaitAsync(timeout);
            var result = await queue.TakeAsync(key,choice);
            Check.That((result!=null) == (selection is "ready" or "running") &&
                started.SequenceEqual(["ready","running"]),"Discarded work started or a queued action was replayed.");
        }
    }

    private static async Task QueueAsync(GenerationSettings settings)
    {
        var queue = new ReadingPreparation();
        var key = new ReadingPreparation.Position("reader",Guid.NewGuid(),1,"edition",settings,"local-1",null,null);
        var prepared = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Run(string action, PreparedNarration draft, CancellationToken token)
        {
            prepared.Add(action);
            if (action == "slow")
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite,token);
            }
        }
        await queue.StartAsync(key,["first"],Run);
        await queue.StartAsync(key,["first","second"],Run);
        var work = queue.StartAsync(key,["first","second","slow","later"],Run);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check.That(await queue.TakeAsync(key,"first") != null,"A ready choice must preempt an unrelated draft.");
        await work.WaitAsync(TimeSpan.FromSeconds(5));
        Check.That(prepared.SequenceEqual(["first","second","slow"]),"The queue repeated work or ignored cancellation.");
        await queue.StartAsync(key,["first","second"],Run);
        await queue.StartAsync(key,["first"],Run);
        Check.That(await queue.TakeAsync(key,"second") == null,"A hidden choice remained available.");
        await queue.StartAsync(key,["first"],Run);
        Check.That(await queue.TakeAsync(key with { Model="local-2" },"first") == null,
            "A different model reused the previous model's draft.");
    }
}
