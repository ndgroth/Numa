using System.Collections.Concurrent;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class AiExecutorChecks
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now=DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Now;
    }

    private static readonly TimeSpan Limit=TimeSpan.FromSeconds(6);

    internal static async Task RunAsync()
    {
        var clock=new Clock();
        var executor=new AiExecutor(clock,hostedConcurrency:1,capacity:4);
        var job=new ReadingJob("reader",Guid.NewGuid(),7,"edition",Guid.NewGuid());
        using var issuer=new ReadingWork(job,executor:executor);
        var callbacks=new ConcurrentQueue<AiCompletion<string>>();
        void Received(AiCompletion<string> reply) => callbacks.Enqueue(reply);
        IReadOnlyList<AiJobSnapshot> Visible()=>executor.Snapshot(job.Owner,job.ReadingId,job.EditionDigest);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var request=new AiRequest("Memory","Recall","fixture/test",ReadingPriority.Committed,false);
        var running=executor.ExecuteAsync<string>(issuer,request,async token=>
        {
            AiExecutionUsage.Record(42,8,2);
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            return "sensitive answer";
        },default,Received);
        await entered.Task.WaitAsync(Limit);
        var queueCalls=0;
        var waiting=executor.ExecuteAsync(issuer,request with { Agent="Journal" },_ =>
        {
            Interlocked.Increment(ref queueCalls);
            return Task.FromResult("unexpected");
        },default,Received);
        var queued=Visible().Single(j=>j.Status==AiJobStatus.Queued);
        var started=Visible().Single(j=>j.Status==AiJobStatus.Running);
        Check.That(!await executor.CancelAsync("other",job.ReadingId,job.EditionDigest,queued.Id) &&
            !await executor.CancelAsync(job.Owner,Guid.NewGuid(),job.EditionDigest,queued.Id) &&
            !await executor.CancelAsync(job.Owner,job.ReadingId,"other",queued.Id) &&
            executor.Snapshot("other",job.ReadingId,job.EditionDigest).Count==0 &&
            executor.Snapshot(job.Owner,Guid.NewGuid(),job.EditionDigest).Count==0 &&
            executor.Snapshot(job.Owner,job.ReadingId,"other").Count==0,
            "AI activity or cancellation escaped its authorized reading.");
        Check.That(await executor.CancelAsync(job.Owner,job.ReadingId,job.EditionDigest,queued.Id),
            "The queued request did not accept cancellation.");
        await Check.ThrowsAsync<OperationCanceledException>(()=>waiting.WaitAsync(Limit),"A cancelled job ran.");
        Check.That(queueCalls==0 && callbacks.Single() is { Job.Status:AiJobStatus.Cancelled,Result:null } &&
            !running.IsCompleted,"A cancelled waiter stole another job's result.");
        Check.That(await executor.CancelAsync(job.Owner,job.ReadingId,job.EditionDigest,started.Id),
            "Running request refused cancellation.");
        await Check.ThrowsAsync<OperationCanceledException>(()=>running.WaitAsync(Limit),"Running cancellation was lost.");
        Check.That(!await executor.CancelAsync(job.Owner,job.ReadingId,job.EditionDigest,started.Id) &&
            Visible().Single(j=>j.Id==started.Id) is { Status:AiJobStatus.Cancelled,InputTokens:42,OutputTokens:8,CostCents:2 },
            "Repeated cancellation or cancellation after billing lost measured usage.");
        var answer=await executor.ExecuteAsync(issuer,request,_=>Task.FromResult("sensitive answer"),default,Received);
        await Check.ThrowsAsync<IOException>(()=>executor.ExecuteAsync<string>(issuer,request,
            _=>throw new IOException("private detail"),default,Received),"Provider failure was hidden.");
        Check.That(answer=="sensitive answer" && callbacks.Count==4 && callbacks.DistinctBy(r=>r.Job.Id).Count()==4 &&
            callbacks.Single(c=>c.Job.Status==AiJobStatus.Completed).Result==answer &&
            callbacks.Single(c=>c.Job.Status==AiJobStatus.Failed).Error is IOException &&
            Visible().All(row=>!row.CanCancel && !row.ToString().Contains("private detail") &&
                !row.ToString().Contains("sensitive answer")),
            "One callback per terminal job or sanitized snapshots were lost.");
        await ReadingWork.InferAsync("Continuity editor","Propose correction",false,"fixture/test",
            ReadingPriority.Foreground,_=>Task.FromResult(1),default);
        await ReadingWork.InferAsync("Continuity editor","Review correction",false,"fixture/test",
            ReadingPriority.Foreground,_=>Task.FromResult(2),default);
        Check.That(Visible()[0].DependsOn=="Propose correction","The issuer did not receive its completion receipt.");
        clock.Now=clock.Now.AddMinutes(31);
        Check.That(Visible().Count==0,"Old AI job details did not expire.");
        await executor.ExecuteAsync(issuer,request,_=>Task.FromResult("reply"),default,Received);
        await executor.ForgetAsync("other",job.ReadingId);
        Check.That(Visible().Count==1,"Deleting another owner's reading removed private activity.");
        await executor.ForgetAsync(job.Owner,job.ReadingId);
        Check.That(Visible().Count==0,"The deleted reading left AI history in the monitor.");
        Console.WriteLine("Passed AI executor queue, callbacks, cancellation, private activity, usage and expiration.");
    }
}
