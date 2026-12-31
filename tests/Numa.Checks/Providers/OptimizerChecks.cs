using System.Text.Json;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class OptimizerChecks
{
    internal static async Task RunAsync()
    {
        int calls=0;
        var optimizer=new PerformanceOptimizer();
        Task<JsonElement?> Send(bool approved)
        {
            calls++;
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { approved }));
        }
        Task<JsonElement?> Request(string model="one",string sender="a",int turn=2,bool approved=true,
            CancellationToken token=default)=>optimizer.ResolveAsync(model,sender,"review",new { turn },100,
                ()=>Send(approved),token);
        await Request();
        await Request();
        await Request(model:"other");
        await Request(sender:"b");
        await Request(turn:3);
        Check.That(calls==4,"Identical receipt reuse crossed a model, issuer or selected evidence.");
        await Request(turn:4,approved:false);
        await Request(turn:4,approved:false);
        await Check.ThrowsAsync<OperationCanceledException>(()=>Request(token:new(true)),"A cancelled query received cached evidence.");
        Check.That(calls==6,"A rejected answer was reused.");
        await DraftUseAsync();
        Console.WriteLine("Passed operation-local judgement reuse, invalidation and cancellation.");
    }

    private static async Task DraftUseAsync()
    {
        var clock=new TestTime();
        var executor=new AiExecutor(clock);
        var id=Guid.NewGuid();
        var job=new ReadingJob("reader",id,7,"edition",Guid.NewGuid());
        var issuer=new AiRequest("Prose writer","Draft",ReadingWork.LocalLabel("mock"),
            ReadingPriority.Speculative,true);
        using var stop=new CancellationTokenSource();
        for (var i=0;i<10;i++)
        {
            using var work=new ReadingWork(job with {Operation=Guid.NewGuid()},executor:executor);
            var draft=new PreparedNarration();
            Guid request=default;
            Task<JsonElement?> Send()=>executor.ExecuteAsync<JsonElement?>(work,issuer,
                _=>{ clock.Milliseconds+=300; return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {turn=i})); },
                stop.Token,r=>request=r.Job.Id);
            await draft.ResolveAsync(StoryTask.Prose,"write",new {i},123,Send,stop.Token);
            executor.Report(request,DraftOutcome.Approved);
            draft.Approved(executor,request);
            if (i==0)
                await draft.ResolveAsync(StoryTask.Prose,"write",new {i},123,
                    ()=>throw new InvalidOperationException("Identical evidence called twice."),default);
            else if (i!=1) draft.Discard();
        }
        Check.That(executor.RecentUse("reader",id,"edition","mock") is {Reused:1,Discarded:8,LowReturn:true} &&
            executor.RecentUse("other",id,"edition","mock")==default &&
            executor.RecentUse("reader",id,"other","mock")==default &&
            executor.RecentUse("reader",id,"edition","other")==default,
            "A pending approval or another reading was included in the reuse sample.");
        executor.RecordCache(job,AgentRole.Memory,true);
        executor.RecordCache(job,AgentRole.Memory,false);
        var report=executor.Efficiency("reader",id,"edition");
        Check.That(report is { Reused:1,Discarded:8,OverlappedMs:300,UnusedMs:2400,Cache:[{Hits:1,Misses:1}]} &&
            executor.Efficiency("other",id,"edition") is {Cache.Count:0,Reused:0} &&
            executor.Efficiency("reader",id,"other").Cache.Count==0,"Preparation receipts crossed an owner, edition or outcome.");
        await executor.ForgetAsync("reader",id);
        Check.That(executor.Efficiency("reader",id,"edition").Cache.Count==0,"Cache receipts outlived their reading.");
        Check.That(executor.RecentUse("reader",id,"edition","mock")==default,"A deleted reading retained usage.");
    }

    private sealed class TestTime : TimeProvider
    {
        internal int Milliseconds;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UnixEpoch.AddMilliseconds(Milliseconds);
    }
}
