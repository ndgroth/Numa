using System.Text;
using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PersonalEditionChecks
{
    private const string Owner="personal-edition";
    private sealed class Plans(Guid id,string digest) : IChapterPlanStore,IChapterWorkStore
    {
        internal readonly ChapterPlanningChecks.Plans Inner=new(id,Owner,digest);
        internal readonly List<int> Sizes=[];
        internal readonly List<int> Completed=[];
        internal readonly TaskCompletionSource First=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<StoredChapterPlan?> LoadChapterPlanAsync(string owner,Guid readingId,string editionDigest,
            CancellationToken token)=>Inner.LoadChapterPlanAsync(owner,readingId,editionDigest,token);

        public async Task<bool> SaveChapterPlanAsync(string owner,Guid readingId,string editionDigest,
            int revision,Guid? previous,StoredChapterPlan next,CancellationToken token)
        {
            if (!await Inner.SaveChapterPlanAsync(owner,readingId,editionDigest,revision,previous,next,token)) return false;
            var plan=JsonSerializer.Deserialize<ChapterPlan>(next.Data,JsonSerializerOptions.Web)!;
            Check.That(next.Data.Length<=StoredChapterPlan.MaximumBytes &&
                !Encoding.UTF8.GetString(next.Data).Contains("canal gate",StringComparison.OrdinalIgnoreCase),
                "The personal edition retained source text or exceeded the storage ceiling.");
            Sizes.Add(plan.Horizon);
            First.TrySetResult();
            return true;
        }

        public Task<IReadOnlyList<PendingChapterWork>> ClaimChapterWorkAsync(int limit,CancellationToken token)=>
            throw new InvalidOperationException("Workers never claim their own recovery queue.");

        public Task CompleteChapterWorkAsync(Guid readingId,int revision,CancellationToken token)
        {
            Check.That(id==readingId,"Another reading acknowledged the extension.");
            Completed.Add(revision);
            return Task.CompletedTask;
        }
    }

    internal static async Task RunAsync()
    {
        var book=ChapterAgentChecks.Edition(160,longRoute:true);
        var engine=new ReaderTurn(()=>null,(b,s,_)=>Task.FromResult(MenuComposer.Local(b,s)),(_,_,_)=>null);
        var initial=book.StartReading(null);
        var first=ReaderTurn.Open(book,initial,MenuComposer.Local(book,initial));
        Task<SavedRun> Move(SavedRun from,string id)=>
            engine.AdvanceAsync(book,from,new(Guid.NewGuid(),from.State.Revision,id,false,null,null),null);
        var lowered=await Move(first,"lower");
        var raised=await Move(lowered,"raise");
        var settings=new GenerationSettings(GenerationMode.FullyDynamic,20,50)
            {Model="hosted/fixture",ReconcilePassages=true};
        StoredRun Row(SavedRun save,int revision)=>new(save with {Generation=settings},revision,DateTimeOffset.UtcNow);
        var store=new Plans(initial.Id,book.Digest);
        var credits=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var fast=new ChapterExecutionOptions {SweepDelay=TimeSpan.FromMilliseconds(10)};
        var limit=TimeSpan.FromSeconds(10);
        ReadingJob Job(int revision)=>new(Owner,initial.Id,revision,book.Digest,Guid.NewGuid());
        Task Drain(ChapterPlanning planner)=>planner.WhenIdleAsync(Owner,initial.Id,book.Digest).WaitAsync(limit);
        async Task<ChapterPlan> Plan(ChapterPlanning worker,StoredRun row)
        {
            store.Inner.Head=row.Revision;
            worker.Schedule(Owner,book,row);
            await Drain(worker);
            return worker.Current(Job(row.Revision),book.Book,row.Save)
                ?? throw new InvalidOperationException("A verified working version was not published.");
        }
        var row=Row(lowered,1);
        await using (var worker=new ChapterPlanning(store,pending:store,credits:credits,options:fast))
        {
            var plan=await Plan(worker,row);
            Check.That(store.Sizes.SequenceEqual([48,96,144,160]) && store.Completed.SequenceEqual([1]) &&
                plan.Horizon==160 && plan.Scenes.Count==160 && plan.Focus.Count==160 &&
                plan.Scenes.All(s=>s.Patches is [{AppliedRevision:1}]) &&
                !plan.Expandable && credits.Executor.Snapshot(Owner,initial.Id,book.Digest).Count==0,
                "The personal edition should expand progressively without additional model work.");
            Check.That(credits.Executor.Activity.Snapshot(Owner,initial.Id,book.Digest)
                .Any(e=>e.Recipient==AgentNames.Display(AgentRole.PersonalEdition)),
                "Missing personal edition consultation.");
            var latest=await Plan(worker,Row(lowered,2));
            Check.That(latest.Horizon==160 && ReferenceEquals(latest.Scenes.Last().Patches[0],plan.Scenes.Last().Patches[0]) &&
                ReferenceEquals(latest.Focus.Last(),plan.Focus.Last()),
                "A storage-only change discarded the previous working edition.");
        }
        await using (var resumed=new ChapterPlanning(store,pending:store,options:fast))
        {
            var cleared=await Plan(resumed,Row(raised,3));
            Check.That(cleared.Horizon==160 && cleared.Scenes.Count==0 && cleared.Focus.Count==160 &&
                cleared.Focus.All(f=>f.Sentences.Any(s=>s.Revisions.Contains(2))) &&
                store.Sizes.SequenceEqual([48,96,144,160,160,160]),
                "A restored distant adjustment survived its reversal or lost newer evidence.");
        }
        var paused=new Plans(initial.Id,book.Digest);
        paused.Inner.Head=1;
        await using (var worker=new ChapterPlanning(paused,pending:paused))
        {
            worker.Schedule(Owner,book,row);
            await paused.First.Task.WaitAsync(limit);
            var wait=Drain(worker);
            worker.Forget(Owner,initial.Id);
            await wait;
            Check.That(paused.Sizes.SequenceEqual([48]) && worker.Current(Job(1),book.Book,row.Save)==null,
                "Deletion retained a delayed expansion.");
        }
        var oversized=ChapterAgentChecks.Edition(ChapterPlan.MaximumHorizon+30,longRoute:true);
        var origin=oversized.Book.Scenes[0];
        var previous=ChapterPlan.Revise(Job(1),lowered.State,[],null,[],default)
            with {Horizon=ChapterPlan.MaximumHorizon};
        var capped=ChapterPlan.Select(oversized.Book,origin,previous,[],true,default);
        Check.That(capped.Scenes.Length==ChapterPlan.MaximumHorizon && !capped.More,
            "The horizon exceeded the scene ceiling.");
        Check.Throws<OperationCanceledException>(()=>ChapterPlan.Select(book.Book,book.Book.Scenes[0],null,[],true,new(true)),
            "An interrupted expansion kept reading the edition.");
        Console.WriteLine("Passed progressive chapter coverage, retained edits, replay, reversal, deletion and capacity limits.");
    }
}
