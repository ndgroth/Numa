using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PageMediaChecks
{
    private sealed class Offline : IStoryProvider
    {
        public int Calls;
        public bool Enabled=>false;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Calls++;
            throw new InvalidOperationException("Planning the page cannot call an image, sound or text provider.");
        }
    }

    private sealed class Clock : TimeProvider
    {
        public int Minutes;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UnixEpoch.AddMinutes(Minutes);
    }

    internal static async Task RunAsync()
    {
        var clock=new Clock();
        var executor=new AiExecutor(clock);
        var job=new ReadingJob("reader",Guid.NewGuid(),3,"edition",Guid.NewGuid());
        var page=new MediaWindow(1,11,45);
        var first=executor.BeginMix(job,page,default)!;
        var second=executor.BeginMix(job,page,default)!;
        var planning=executor.BeginPage(job,page,default)!;
        var estimate=new SoundEstimate(1,2,1,0,0,0,false,[]);
        second(estimate);
        first(estimate with {Layers=9});
        planning(new("Withhold","No subject.",[]),estimate with {Layers=5});
        PageMediaEstimate? Find(MediaWindow window)=>executor.MediaFor(job.Owner,job.ReadingId,job.EditionDigest,job.Revision,window);
        Check.That(Find(page) is {Mixed:true,Sound.Layers:2,Photos.Decision:"Withhold"} &&
            Find(page with {Part=2})==null && Find(page with {Start=12})==null &&
            executor.MediaFor("reader",job.ReadingId,"other",3,page)==null &&
            executor.MediaFor("reader",Guid.NewGuid(),"edition",3,page)==null &&
            executor.MediaFor("reader",job.ReadingId,"edition",4,page)==null &&
            executor.MediaFor("other",job.ReadingId,"edition",3,page)==null,
            "A media receipt crossed reading boundaries or overrode a more recent mix.");
        using var stop=new CancellationTokenSource();
        var cancelled=executor.BeginMix(job,page,stop.Token)!;
        stop.Cancel();
        cancelled(estimate with {Layers=8});
        Check.That(Find(page)?.Sound?.Layers==2,"Cancellation allowed a stale mixer update.");
        for (int i=0;i<6;i++)
        {
            clock.Minutes++;
            executor.BeginMix(job,page with {Start=12+i},default)!(estimate);
        }
        Check.That(Find(page)==null,"A reading kept an unbounded page history.");
        clock.Minutes+=16;
        Check.That(executor.RemoveExpired()>=6 && Find(page with {Start=17})==null,"Expired estimates survived.");
        var late=executor.BeginMix(job,page,default)!;
        await executor.ForgetAsync(job.Owner,job.ReadingId);
        late(estimate);
        Check.That(Find(page)==null,"A late mixer callback restored a deleted reading.");
        Console.WriteLine("Passed page isolation, reflow, source parts, mixer precedence, cancellation, expiry and deletion.");
    }

    internal static async Task ReadAsync(BookCatalog catalog)
    {
        const string owner="media-test";
        var edition=catalog.Latest.Single();
        var store=new MemoryStore();
        var provider=new Offline();
        var credits=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var reader=new ReaderLibrary(catalog,store,await store.BookOwnerAsync(owner,edition.Book.Id),
            new(provider),new(provider),credits);
        var view=await reader.StartAsync(edition.Book.Id);
        try
        {
            if (view.Personas.Count>0)
            {
                var lead=view.Personas.Where(p=>!p.IsManuscript).OrderByDescending(p=>p.Scenes).First();
                view=await reader.WithSnapshot(view).ChoosePersonaAsync(view.Id,view.Revision,lead.ActionId,view.SubmissionId);
            }
            var save=view.Snapshot!.Save;
            var text=save.Moments[^1].Text;
            var visible=SourceReading.Window(edition,save,0)!.Value;
            var start=PassageLayout.Current(edition.Book,save).First().WordStart;
            var end=Math.Min(start+160,ChoiceWindow.WordCount(text.AsSpan(0,visible.End)));
            var page=new MediaWindow(0,start,end);
            Check.That(page.Valid,"The opening needs a real page of visible text.");
            await reader.EstimateMediaAsync(view,page,default);
            var active=await reader.AiActivityAsync(view,page:page);
            Check.That(active.Media is {Photos:not null,Sound:not null,Mixed:false} &&
                active.Media.Photos.Placements.All(p=>p.Word>=start && p.Word<end) &&
                active.Media.Sound.Placements.All(c=>c.Word==null || c.Word>=start && c.Word<end) &&
                new[]{AgentRole.SoundEstimator,AgentRole.PhotoEstimator}.All(role=>active.Exchanges.Any(item=>
                    item.Sender==AgentNames.Display(AgentRole.Media) && item.Recipient==AgentNames.Display(role) &&
                    item.Status==AgentExchangeStatus.Answered)),"The real reader did not isolate both estimates on this leaf.");
            await reader.EstimateMediaAsync(view,page,default);
            var repeat=await reader.AiActivityAsync(view,page:page);
            Check.That(repeat.Exchanges.Count==active.Exchanges.Count && (await reader.AiActivityAsync(view)).Media==null,
                "Reopening an unchanged page replanned it or exposed it in an unscoped poll.");
            await Check.ThrowsAsync<OperationCanceledException>(()=>reader.EstimateMediaAsync(view,page,new(true)),
                "Cancelled page work started.");
            var other=new ReaderLibrary(catalog,store,new TestIdentity("unrelated",registered:true),new(provider),new(provider),credits);
            await Check.ThrowsAsync<KeyNotFoundException>(()=>other.EstimateMediaAsync(view,page,default),
                "A different account could use this reading.");
            using (credits.ObserveMedia(owner,view.Snapshot!,0,start,end))
                ReadingWork.Current!.RecordSoundEstimate(active.Media!.Sound! with {Layers=4});
            var observed=await reader.AiActivityAsync(view,page:page);
            Check.That(observed.Media is {Sound.Layers:4,Mixed:true} && observed.Media.Photos==active.Media!.Photos &&
                (await reader.GetAsync(view.Id)).Revision==view.Revision && provider.Calls==0,
                "The final mix displaced the photo estimate, changed the reading or spent tokens.");
            Console.WriteLine($"{edition.Book.Title} {edition.Book.Edition} · {end-start} visible words · " +
                $"{active.Media!.Sound!.Layers} local layers · {active.Media.Photos!.Placements.Count} picture recommendations · no generation.");
        }
        finally { await reader.DeleteAsync(view.Id); }
        Check.That((await store.ListAsync(owner)).Count==0,"A media check left a reading behind.");
    }
}
