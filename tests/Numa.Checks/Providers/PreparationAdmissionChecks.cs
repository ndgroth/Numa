using System.Text.Json;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PreparationAdmissionChecks
{
    private static readonly TimeSpan Limit=TimeSpan.FromSeconds(6);
    private static TaskCompletionSource Signal()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static ReadingPreparation.Position Page(string owner)=>new(owner,Guid.NewGuid(),3,"fixture-edition",
        new(GenerationMode.FullyDynamic,20,50) { Model=ReadingModelOption.LocalId,PrepareChoices=true },
        "fixture-local",null,null);

    internal static async Task RunAsync()
    {
        await CapacityAsync();
        await RotationAsync();
        await PromotionAsync();
        await PressureAsync();
        Console.WriteLine("Passed bounded page admission, replica use, fairness, pressure and selected follow-up work.");
    }

    private static async Task<int> Call(AiExecutor host,ReadingPreparation.Position key,string label,
        Func<CancellationToken,Task<int>> invoke,CancellationToken token=default,DraftPriority? selection=null)
    {
        using var work=new ReadingWork(new(key.Owner,key.Reading,key.Revision,key.Digest,Guid.NewGuid()),executor:host);
        return await ReadingWork.InferAsync("Prose writer",label,true,key.Model,
            selection==null ? ReadingPriority.Foreground : ReadingPriority.Speculative,
            invoke,token,localWriter:true,selection:selection);
    }

    private static async Task CapacityAsync()
    {
        var host=new AiExecutor(capacity:4,localSlots:2);
        var both=Signal();
        var release=Signal();
        var pages=Enumerable.Range(0,4).Select(_=>new ReadingPreparation()).ToArray();
        var keys=Enumerable.Range(0,4).Select(i=>Page("reader-"+i)).ToArray();
        int started=0;
        Task Start(int i) => pages[i].StartAsync(keys[i],["go"],async (_,draft,token)=>
        {
            await Call(host,keys[i],"first",async ct=>
            {
                if (Interlocked.Increment(ref started)==2) both.TrySetResult();
                await release.Task.WaitAsync(ct);
                return i;
            },token,draft.Priority);
        },executor:host);
        var first=Start(0);
        var second=Start(1);
        try
        {
            Check.That(host.ActiveCount==2 && host.PreparationDepth==1,
                "Debouncing work escaped the admission budget.");
            await both.Task.WaitAsync(Limit);
            var waiting=Start(2);
            var denied=Start(3);
            Check.That(denied.IsCompletedSuccessfully,"An optional page consumed a selected slot.");
            Check.That(started==2 && host.ActiveCount==3 && host.PreparationDepth==1,
                "A model call used two admissions or an available replica was left idle.");
            var chosen=Call(host,keys[3],"chosen",_=>Task.FromResult(4));
            Check.That(host.ActiveCount==4 && !chosen.IsCompleted,"A selected choice lost its reserved admission.");
            await host.ForgetAsync(keys[2].Owner,keys[2].Reading);
            await waiting.WaitAsync(Limit);
            Check.That(host.ActiveCount==3 && started==2 && !first.IsCompleted && !second.IsCompleted,
                "Forgetting a waiting page did not free its admission or affected another owner.");
            release.TrySetResult();
            await Task.WhenAll(first,second,chosen).WaitAsync(Limit);
            await Start(3).WaitAsync(Limit);
            Check.That(chosen.Result==4 && started==3 && host.ActiveCount==0,
                "A refused page could not retry or retained capacity after completion.");
        }
        finally
        {
            release.TrySetResult();
            foreach (var page in pages) page.Cancel();
        }
    }

    private static async Task RotationAsync()
    {
        var host=new AiExecutor(capacity:16);
        var release=Signal();
        var order=new List<int>();
        async Task Run(string owner,int id,CancellationTokenSource stop)
        {
            using var page=host.Admit(Page(owner),stop,null) ?? throw new InvalidOperationException("Admission failed.");
            await page.DispatchAsync(new(),false,async ()=>
            {
                order.Add(id);
                if (id==0) await release.Task.WaitAsync(stop.Token);
            });
        }
        using var normal=new CancellationTokenSource();
        using var leaving=new CancellationTokenSource();
        var requests=new[]{Run("gate",0,normal),Run("a",1,normal),Run("a",2,normal),Run("b",3,normal),Run("b",4,normal)};
        var removed=Run("gone",5,leaving);
        try
        {
            leaving.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(()=>removed.WaitAsync(Limit),
                "A departing page kept its place in the dispatch queue.");
        }
        finally { release.TrySetResult(); }
        await Task.WhenAll(requests).WaitAsync(Limit);
        Check.That(order.SequenceEqual([0,1,3,2,4]) && host.ActiveCount==0,"Page dispatch lost reader rotation.");

        var barrier=Signal();
        var clicks=Enumerable.Range(0,8).Select(i=>Call(host,Page("busy"),"chosen-"+i,async ct=>
        {
            await barrier.Task.WaitAsync(ct);
            return i;
        })).ToArray();
        try
        {
            var overflow=Call(host,Page("busy"),"overflow",_=>Task.FromResult(-1));
            Check.That(overflow.IsCompleted,"A single account monopolized foreground admission.");
            await Check.ThrowsAsync<TimeoutException>(()=>overflow,"Unbounded foreground admission.");
            var other=Call(host,Page("other"),"chosen",_=>Task.FromResult(9));
            Check.That(host.ActiveCount==9,"Another reader lost foreground admission.");
            barrier.TrySetResult();
            Check.That(await other.WaitAsync(Limit)==9,"The other reader lost their result.");
        }
        finally { barrier.TrySetResult(); }
        await Task.WhenAll(clicks).WaitAsync(Limit);
    }

    private static async Task PromotionAsync()
    {
        var host=new AiExecutor(capacity:2);
        var page=new ReadingPreparation();
        var key=Page("reader");
        var ready=Signal();
        var review=Signal();
        var submitted=Signal();
        var barrier=Signal();
        var busy=Signal();
        var request=page.BeginPage(null,null)!.Value;
        int calls=0;
        PreparationResources? sample=null;
        var batch=page.StartAsync(key,["go","other"],async (_,draft,token)=>
        {
            await Call(host,key,"draft",_=>Task.FromResult(++calls),token,draft.Priority);
            ready.TrySetResult();
            await review.Task.WaitAsync(token);
            var pending=Call(host,key,"review",_=>Task.FromResult(++calls),token,draft.Priority);
            submitted.TrySetResult();
            await pending;
        },request:request,executor:host,resources:()=>sample);
        try
        {
            await ready.Task.WaitAsync(Limit);
            var other=Call(host,Page("peer"),"earlier",async ct=>
            {
                busy.TrySetResult();
                await barrier.Task.WaitAsync(ct);
                return 0;
            });
            await busy.Task.WaitAsync(Limit);
            page.Select(key.Reading,key.Revision,"go");
            page.CancelPage(request);
            var take=page.TakeAsync(key,"go");
            sample=new(DateTimeOffset.UtcNow,99,10,0);
            review.TrySetResult();
            await submitted.Task.WaitAsync(Limit);
            var job=host.Snapshot(key.Owner,key.Reading,key.Digest).Single(j=>j.Task=="review");
            Check.That(host.ActiveCount==2 && job is { WasPrepared:true,Priority:"Selected turn",CanCancel:false,
                Status:AiJobStatus.Queued } && !await host.CancelAsync(key.Owner,key.Reading,key.Digest,job.Id),
                "The selected follow-up lost its admission, priority or cancellation guard.");
            barrier.TrySetResult();
            await Task.WhenAll(batch,take,other).WaitAsync(Limit);
            Check.That(take.Result!=null && calls==2 && host.ActiveCount==0,
                "A sibling ran after selection or pressure interrupted a selected follow-up.");
        }
        finally { barrier.TrySetResult(); review.TrySetResult(); page.Cancel(); }
    }

    private static async Task PressureAsync()
    {
        var host=new AiExecutor();
        var key=Page("reader");
        var page=new ReadingPreparation();
        var calls=new List<string>();
        var sample=new PreparationResources(DateTimeOffset.UtcNow,10,2_000_000_000,1024);
        Task Start()=>page.StartAsync(key,["a","b"],async (id,draft,token)=>
        {
            calls.Add(id);
            await draft.ResolveAsync(StoryTask.Prose,"fixture",new {id},32,
                ()=>Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {id})),token);
            sample=new(DateTimeOffset.UtcNow,95,900_000_000,512);
        },executor:host,resources:()=>sample);
        try
        {
            await Start().WaitAsync(Limit);
            Check.That(calls.SequenceEqual(["a"]),"Device pressure was not rechecked before a second draft.");
            sample=new(DateTimeOffset.UtcNow,10,80_000_000,1024);
            await Start().WaitAsync(Limit);
            Check.That(calls.Count==1 && host.ActiveCount==0,"Severe memory pressure retained a queued draft.");
            sample=sample with { MeasuredAt=DateTimeOffset.UtcNow.AddMinutes(-1) };
            await Start().WaitAsync(Limit);
            Check.That(calls.SequenceEqual(["a","b"]),"A stale reading stopped work or a finished answer was repeated.");
        }
        finally { page.Cancel(); }
    }
}
