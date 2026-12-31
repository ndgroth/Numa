using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ChapterPlanningChecks
{
    private const string Owner = "keeper";
    private const string Digest = "watch-1";

    internal sealed class Plans(Guid reading,string account=Owner,string publication=Digest) : IChapterPlanStore
    {
        internal readonly TaskCompletionSource Blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Continue = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal StoredChapterPlan? Saved;
        internal int Head, Rejected, Loads, Writes, CompetingWrites;

        public Task<StoredChapterPlan?> LoadChapterPlanAsync(string owner,Guid readingId,string editionDigest,
            CancellationToken token)
        {
            Interlocked.Increment(ref Loads);
            return Task.FromResult((owner,readingId,editionDigest)==(account,reading,publication) ? Saved : null);
        }

        public async Task<bool> SaveChapterPlanAsync(string owner,Guid readingId,string editionDigest,
            int expectedReadingRevision,Guid? previousVersion,StoredChapterPlan updated,CancellationToken token)
        {
            if (expectedReadingRevision == 10)
            {
                Blocked.TrySetResult();
                await Continue.Task.WaitAsync(token);
            }
            if (CompetingWrites > 0 && Saved is { } current)
            {
                CompetingWrites--;
                Saved = current with { Version=Guid.NewGuid() };
            }
            if ((owner,readingId,editionDigest)!=(account,reading,publication) || Head!=expectedReadingRevision ||
                updated.Revision!=Head || previousVersion!=Saved?.Version || updated.Data.Length>StoredChapterPlan.MaximumBytes)
            {
                Interlocked.Increment(ref Rejected);
                return false;
            }
            Saved=updated;
            Interlocked.Increment(ref Writes);
            return true;
        }
    }

    internal static async Task RunAsync()
    {
        var edition=ChapterWeavingChecks.Edition();
        var published=new PublishedBook(edition,new(),Digest,new Dictionary<string,string>());
        var first=StoryEngine.Start(edition);
        var low=StoryEngine.Apply(edition,first,"drain");
        var taken=IncidentalActions.PickUp(edition,low,IncidentalActions.ParsePickup("take the brass tag")!).State;
        var full=StoryEngine.Apply(edition,taken,"refill");
        var store=new Plans(first.Id);
        var six=edition.FindScene("watch-6")!;
        var original=six.Passage;
        var settings=new GenerationSettings(GenerationMode.FullyDynamic,20,50)
            { Model="hosted/fixture", ReconcilePassages=true };
        StoredRun Row(Reading state,int revision) =>
            new(ReaderTurn.Open(published,state,[]) with { Generation=settings },revision,DateTimeOffset.UtcNow);
        ReadingJob Job(int revision) => new(Owner,first.Id,revision,Digest,Guid.NewGuid());
        Task Drain(ChapterPlanning planner) =>
            planner.WhenIdleAsync(Owner,first.Id,Digest).WaitAsync(TimeSpan.FromSeconds(8));

        var b=Row(taken,11);
        await using (var planner=new ChapterPlanning(store))
        {
            store.Head=10;
            planner.Schedule(Owner,published,Row(low,10));
            await store.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(8));
            // The first worker is inside its write. A second turn arrives
            // and commits before the first can publish its plan.
            store.Head=11;
            planner.Schedule(Owner,published,b);
            planner.Schedule(Owner,published,Row(low,10));
            store.Continue.TrySetResult();
            await Drain(planner);
            var plan=planner.Current(Job(11),edition,b.Save);
            Check.That(store.Rejected==1 && store.Writes==1 && store.Saved?.Revision==11 &&
                plan?.Scenes.Single(s => s.SceneId==six.Id).Patches is
                    [{ClaimIndex:0,AppliedRevision:2},{ClaimIndex:1,AppliedRevision:1}],
                "A superseded write must pass its edits to the next turn without becoming the current plan.");
            Check.That(planner.Current(Job(11) with {Owner="stranger"},edition,b.Save)==null &&
                planner.Current(Job(11) with {ReadingId=Guid.NewGuid()},edition,b.Save)==null &&
                planner.Current(Job(11) with {EditionDigest="other"},edition,b.Save)==null &&
                planner.Current(Job(10),edition,b.Save)==null &&
                planner.Current(Job(11),edition,b.Save with {Generation=null})==null &&
                plan!.Open(edition,six,full)==null,"A chapter draft escaped the reading, role, consent or arrival boundary.");
            var loads=store.Loads;
            planner.Schedule(Owner,published,b);
            await Drain(planner);
            Check.That(loads==store.Loads,"The same page triggered chapter work twice.");
        }
        // A new server process only has the persisted recipe. Undo the
        // earlier fuel edit, preserving the later change and its provenance.
        await using var resumed=new ChapterPlanning(store);
        var c=Row(full,12);
        store.Head=12;
        resumed.Schedule(Owner,published,c);
        await Drain(resumed);
        var restored=resumed.Current(Job(12),edition,c.Save)!;
        var destination=full;
        for(var i=0;i<5;i++) destination=StoryEngine.Apply(edition,destination,"next");
        Check.That(restored.Scenes.Single(s => s.SceneId==six.Id).Patches is [{ClaimIndex:0,AppliedRevision:2}] &&
            restored.Open(edition,six,destination)==SceneContinuity.Passage(six,destination) &&
            restored.Open(edition,six,destination)!.Contains("The shelf is empty.") && original==six.Passage &&
            !System.Text.Encoding.UTF8.GetString(store.Saved!.Data).Contains("shelf"),
            "Reload lost earlier work, stored prose or changed the publication.");
        var back=IncidentalActions.TryPlace(edition,edition.Scenes[0],full,"leave the brass tag on the shelf")!.Value.State;
        var cleared=Row(back,13);
        store.Head=13;
        resumed.Schedule(Owner,published,cleared);
        await Drain(resumed);
        Check.That(JsonSerializer.Deserialize<ChapterPlan>(store.Saved!.Data,JsonSerializerOptions.Web)!.Scenes.Count==0,
            "The last reverted edit was still present after save.");
        resumed.Forget(Owner,first.Id);
        Check.That(resumed.Current(Job(13),edition,cleared.Save)==null,"A deleted reading retained a plan.");

        // The database can reject the write just before the second request
        // has scheduled its follow-up. The failed version stays unpublished.
        var lateStore=new Plans(first.Id) { Head=11 };
        await using var late=new ChapterPlanning(lateStore);
        lateStore.Continue.TrySetResult();
        var a=Row(low,10);
        late.Schedule(Owner,published,a);
        await Drain(late);
        Check.That(lateStore.Rejected==1 && late.Current(Job(10),edition,a.Save)==null,
            "A rejected chapter version became visible to the reader.");
        late.Schedule(Owner,published,b);
        await Drain(late);
        var superseded=late.Current(Job(11),edition,b.Save);
        Check.That(superseded?.Scenes.Single(s => s.SceneId==six.Id).Patches is
            [{ AppliedRevision:2 },{ AppliedRevision:1 }],"A delayed schedule lost an in-flight edit.");
        Check.That(superseded!.Open(edition,six,destination)==restored.Open(edition,six,destination),
            "Reaching a passage before the next background pass left a stale fuel claim.");
        var hot=superseded.Scenes.Single(s => s.SceneId==six.Id);
        var loadsBeforeWarm=lateStore.Loads;
        lateStore.Head=12;
        late.Schedule(Owner,published,c);
        await Drain(late);
        var revised=late.Current(Job(12),edition,c.Save)!.Scenes.Single(s => s.SceneId==six.Id);
        Check.That(hot.WorkingText!.Contains("Only one litre") && !revised.WorkingText!.Contains("Only one litre") &&
            ReferenceEquals(hot.Patches[0],revised.Patches.Single()) && lateStore.Loads==loadsBeforeWarm,
            "The warm worker discarded an existing patch or unnecessarily reloaded its working version.");

        // Two independent hosts have different cached versions. After the
        // second host advances the base, the reader pauses on the first host.
        // No subsequent Schedule is available to repair a lost write.
        var shared = new Plans(first.Id) { Head=20 };
        await using var local = new ChapterPlanning(shared);
        await using var peer = new ChapterPlanning(shared);
        local.Schedule(Owner,published,Row(low,20));
        await Drain(local);
        shared.Head=21;
        peer.Schedule(Owner,published,Row(taken,21));
        await Drain(peer);
        shared.Head=22;
        var paused=Row(full,22);
        local.Schedule(Owner,published,paused);
        await Drain(local);
        Check.That(shared.Rejected==1 && shared.Writes==3 && shared.Saved?.Revision==22 &&
            local.Current(Job(22),edition,paused.Save)?.Scenes.Single(s => s.SceneId==six.Id).Patches is
                [{ ClaimIndex:0, AppliedRevision:2 }],
            "The paused reader lost a competing host's earlier edit or failed to persist the latest version.");
        peer.Schedule(Owner,published,paused);
        await Drain(peer);
        Check.That(shared.Rejected==2 && shared.Writes==3 && peer.Current(Job(22),edition,paused.Save)?.Revision==22,
            "A host lost a simultaneous winner for the same head or rewrote it unnecessarily.");

        // Another collision during that one retry must not spin. Preserve the
        // unpublished result for the following real turn, including its dates.
        var drainedAgain=StoryEngine.Apply(edition,full,"drain");
        shared.Head=23;
        shared.CompetingWrites=2;
        local.Schedule(Owner,published,Row(drainedAgain,23));
        await Drain(local);
        Check.That(shared.Rejected==4 && shared.Writes==3 && shared.Saved?.Revision==22 &&
            local.Current(Job(23),edition,Row(drainedAgain,23).Save)?.Revision==22,
            "Repeated conflicts published an uncommitted draft or exceeded the retry bound.");
        shared.Head=24;
        var night=Row(StoryEngine.Apply(edition,drainedAgain,"late"),24);
        local.Schedule(Owner,published,night);
        await Drain(local);
        Check.That(shared.Saved?.Revision==24 && local.Current(Job(24),edition,night.Save)?.Scenes
            .Single(s => s.SceneId==six.Id).Patches is [{ AppliedRevision:2 },{ AppliedRevision:4 }],
            "A later turn lost the private edits kept after the second collision.");
        CheckHorizon();
        Console.WriteLine("Passed concurrent chapter edits, save conflicts, owner and edition isolation, reload and selective undo.");
    }

    private static void CheckHorizon()
    {
        var book=ChapterWeavingChecks.Edition();
        var six=book.Scenes.Single(s => s.Chapter==6);
        var five=book.Scenes.Single(s => s.Chapter==5);
        five.Actions.Add(new() { Id="coast", Label="Follow the coast", Passage="Pip turns west.", To="stop-0" });
        for (int i=0;i<ChapterPlan.MaximumScenes;i++)
        {
            book.Scenes.Insert(book.Scenes.IndexOf(six),new()
            {
                Id=$"stop-{i}", Chapter=6, Location="Coast", Title="The path", Passage="A gull takes flight.",
                ViewpointName="Pip", Actions=[new() { Id="walk", Label="Follow the path", Passage="Pip walks.",
                    To=i+1==ChapterPlan.MaximumScenes ? six.Id : $"stop-{i+1}" }]
            });
        }
        var state=StoryEngine.Apply(book,StoryEngine.Start(book),"drain");
        var job=new ReadingJob(Owner,state.Id,1,Digest,Guid.NewGuid());
        var earlier=ChapterPlan.Revise(job,state,[six],null,[],default);
        var origin=book.FindScene(state.SceneId)!;
        var cold=ChapterPlan.Targets(book,origin,null);
        var warm=ChapterPlan.Targets(book,origin,earlier);
        Check.That(cold.Length==ChapterPlan.MaximumScenes && !cold.Contains(six) &&
            warm.Length==ChapterPlan.MaximumScenes && warm.Contains(six) && warm.Any(s => s.Chapter==7),
            "A dense chapter discarded ongoing work or starved a later chapter.");

        // The actual selected route may arrive at an opening beyond the
        // speculative horizon. The normal renderer must still use current facts.
        var limited=ChapterPlan.Revise(job,state,cold,null,[],default);
        for (int i=0;i<4;i++) state=StoryEngine.Apply(book,state,"next");
        var reached=StoryEngine.Apply(book,state,"next");
        using var scope=new ReadingWork(job,limited);
        var rendered=ReaderActions.ComposePassage(book,five,six,reached,reached.Turns[^1].Passage);
        Check.That(limited.Open(book,six,reached)==null && rendered.Contains("Only one litre remains",StringComparison.Ordinal) &&
            rendered.Contains(SceneContinuity.Passage(six,reached),StringComparison.Ordinal),
            "A missed chapter draft bypassed the ordinary continuity rules.");

    }
}
