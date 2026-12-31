using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Numa.BookStudio;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LlamaReplicaChecks
{
    private static TaskCompletionSource Signal()=>new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Local : IStoryProvider, ILocalClassifier
    {
        public bool Enabled=>true;
        public bool UsesLocalWriting=>true;
        public string LocalWritingModel=>"reader-model";
        public string ClassifierModel=>"predictive-model";
        public int WriterCalls,ClassifierCalls,Warms;
        internal readonly TaskCompletionSource Held=Signal(),Release=Signal(),Warming=Signal();

        public async Task<bool> PrepareClassifierAsync(string model,CancellationToken token)
        {
            Check.That(model==ClassifierModel,"A predictive load targeted the foreground model.");
            Interlocked.Increment(ref Warms);
            Warming.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan,token);
            return false;
        }

        public async Task<JsonElement?> ClassifyAsync(string model,string instruction,JsonElement input,
            int maxTokens,CancellationToken token)
        {
            Check.That(model==ClassifierModel && WritingContract.Classification(instruction,input,maxTokens) &&
                LocalDispatchContext.Current?.Priority==ReadingPriority.Committed,
                "A foreground or out-of-contract request reached the CPU classifier.");
            Interlocked.Increment(ref ClassifierCalls);
            Held.TrySetResult();
            await Release.Task.WaitAsync(token);
            return JsonSerializer.SerializeToElement(new {scores=Array.Empty<object>()});
        }

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Interlocked.Increment(ref WriterCalls);
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new {scores=Array.Empty<object>()}));
        }
    }

    internal static async Task RunAsync()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection().Build();
        config[LlamaTextClient.Section+"Enabled"]="true";
        config[LlamaTextClient.Section+"Reader"]="reader-model";
        config[LlamaTextClient.Section+"LlamaCpp:Enabled"]="true";
        config[LlamaTextClient.Section+"LlamaCpp:Ports:0"]="8121";
        config[LlamaTextClient.Section+"LlamaCpp:Ports:1"]="8122";
        Check.Throws<InvalidOperationException>(()=>new ServiceCollection().AddRoutedStoryWriter(config,development:true),
            "A reader accepted a second local backend.");
        config[InferenceEndpoint.Prefix+"Slots"]="8";
        Check.That(InferenceEndpoint.Slots(config,2)==2,"An operator setting invented slots beyond the running preset.");
        config[InferenceEndpoint.Prefix+"Slots"]="1";
        Check.That(InferenceEndpoint.Slots(config,2)==1,"The gateway ignored an operator's narrower limit.");

        var local=new Local();
        var writer=new StoryWriter(local);
        var rows=new ConcurrentQueue<PredictionBatch>();
        var learning=new PredictionEngine([],rows.Enqueue);
        var executor=new AiExecutor(predictions:learning);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var input=JsonSerializer.SerializeToElement(new { deliveredExchange=new {opening="Wait.",reply="I will."} });
        var job=new ReadingJob("reader",Guid.NewGuid(),0,"edition",Guid.NewGuid());
        async Task<JsonElement?> ClassifyAsync(ReadingJob operation,CancellationToken token)
        {
            using var work=new ReadingWork(operation,executor:executor);
            return await writer.ReadCommittedProfileAsync("Score the conversation.",input,token);
        }

        var first=ClassifyAsync(job,limit.Token);
        try
        {
            await local.Held.Task.WaitAsync(limit.Token);
            var caller=job with { Owner="peer",ReadingId=Guid.NewGuid(),Operation=Guid.NewGuid() };
            using var waiting=CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
            var queued=ClassifyAsync(caller,waiting.Token);
            Check.That(!queued.IsCompleted && local.ClassifierCalls==1,"Two jobs occupied a single CPU slot.");
            waiting.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(()=>queued,"A cancelled classification was kept.");
            using var foreground=new ReadingWork(caller,executor:executor);
            var value=await ReadingWork.InferAsync("Prose writer","Draft prose",true,local.LocalWritingModel,
                ReadingPriority.Foreground,_=>Task.FromResult(1),limit.Token,localWriter:true);
            Check.That(value==1 && !first.IsCompleted,"CPU classification occupied a reader slot.");
        }
        finally { local.Release.TrySetResult(); }
        Check.That(await first!=null && local.ClassifierCalls==1 && local.WriterCalls==0 &&
            executor.Snapshot(job.Owner,job.ReadingId,job.EditionDigest).Single() is
                { Model:"Local · predictive-model",Status:AiJobStatus.Completed } &&
            rows.Any(b=>b.Rows[0].Task==PredictionTask.ProviderFailure),
            "Classifier usage did not return to the correct task and learning record.");

        var failure=new PredictionModel(PredictionTask.ProviderFailure,
            new float[PredictionSchema.Dimensions(PredictionTask.ProviderFailure)],.9f,40,.01,.4);
        var measuredAt=DateTimeOffset.UtcNow;
        var pressure=new AiExecutor(sampleResources:()=>new(measuredAt,94,12_000_000_000L,4096));
        Check.That(!executor.UseClassifier("Character simulation","Assess interaction","writer","cpu",384,new([failure])),
            "The classifier ignored a high predicted failure rate.");
        Check.That(!pressure.UseClassifier("Character simulation","Assess interaction","writer","cpu",384,learning),
            "A busy CPU was eligible for a background classification.");
        Check.That(!WritingContract.Classification("review",JsonSerializer.SerializeToElement(new {candidatePassage="private"}),384),
            "A speculative prose review was eligible for classification.");
        var priority=new DraftPriority();
        var warming=writer.PrepareClassifierAsync(priority,limit.Token);
        await local.Warming.Task.WaitAsync(limit.Token);
        priority.Promote();
        await warming;
        await writer.PrepareClassifierAsync(priority,limit.Token);
        Check.That(local.Warms==1,"Selecting a draft restarted optional loading.");
        Console.WriteLine("Passed managed slot limits, independent classification, priority, cancellation and forecast fallback.");
    }
}
