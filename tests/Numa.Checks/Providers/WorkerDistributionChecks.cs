using Numa.Intelligence;
using Numa.Web.Services;
using Numa.BookStudio;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Numa.Checks;

internal static class WorkerDistributionChecks
{
    internal static async Task RunAsync()
    {
        await WorkerRouteAsync();
        var queue=new ReadingWorkQueue(1,8);
        var order=new List<int>();
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first=queue.RunAsync(ReadingPriority.Committed,async ()=>{await release.Task;return 0;},default,"first");
        Task<int> Enqueue(string owner,int id,ReadingPriority priority=ReadingPriority.Committed)=>
            queue.RunAsync(priority,()=>{order.Add(id);return Task.FromResult(id);},default,owner);
        var a=Enqueue("a",1);
        var b=Enqueue("a",2);
        var c=Enqueue("b",3);
        var d=Enqueue("b",4);
        var e=Enqueue("c",5);
        var foreground=Enqueue("a",6,ReadingPriority.Foreground);
        release.SetResult();
        await Task.WhenAll(first,a,b,c,d,e,foreground).WaitAsync(TimeSpan.FromSeconds(5));
        Check.That(order.SequenceEqual([6,1,3,5,2,4]),"A busy account monopolized a queue or displaced foreground work.");

        var pool=new AiExecutor(localSlots:2);
        var both=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int running=0,peak=0;
        var gate=new Lock();
        async Task<string> Request(string owner)
        {
            using var work=new ReadingWork(new(owner,Guid.NewGuid(),0,"edition",Guid.NewGuid()),executor:pool);
            return await ReadingWork.InferAsync("Prose writer","Draft prose",true,"fixture",
                ReadingPriority.Foreground,async token=>
                {
                    lock (gate)
                    {
                        peak=Math.Max(peak,++running);
                        if (running==2) both.TrySetResult();
                    }
                    try { await resume.Task.WaitAsync(token); return ReadingWork.Current!.Identity.Owner; }
                    finally { lock(gate) running--; }
                },default,localWriter:true);
        }
        var tasks=new[]{"a","b","c","d"}.Select(Request).ToArray();
        try { await both.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { resume.TrySetResult(); }
        var results=await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));
        Check.That(results.SequenceEqual(["a","b","c","d"]) && peak==2 && running==0,
            "The authorized replica capacity or per-reading scope was lost.");
        Console.WriteLine("Passed per-owner queue rotation, priority and isolated model replica concurrency.");
    }

    private sealed class Offline : IStoryProvider
    {
        public bool Enabled=>false;
        public Task<System.Text.Json.JsonElement?> AskAsync(StoryTask task,string instruction,object input,
            int maxTokens,CancellationToken cancellationToken=default)=>throw new InvalidOperationException("No inference during validation.");
    }

    private static async Task WorkerRouteAsync()
    {
        Check.That(await ChapterWorkerHost.RunAsync([],token:new(true))==0 &&
            await ChapterWorkerHost.RunAsync([],reviews:true,token:new(true))==0,
            "A cancelled worker must stop before startup.");
        Check.That(ReviewWorkers.From("Cooperative",0)?.Parallelism==1 &&
            ReviewWorkers.From("Cooperative",100)?.Parallelism==8,
            "Worker concurrency must stay inside the resource bounds.");
        async Task<bool> Valid(string? model,bool llama=false,string? port=null)
        {
            var config=new ConfigurationBuilder().AddInMemoryCollection().Build();
            config[ReviewWorkers.ModeKey]="Cooperative";
            config["Numa:Ai:LocalModels:Enabled"]="true";
            if (llama)
            {
                config["Numa:Ai:LocalModels:LlamaCpp:Enabled"]="true";
                config["Numa:Ai:LocalModels:LlamaCpp:Port"]=port;
                config["Numa:Ai:LocalModels:LlamaCpp:Model"]=model;
            }
            else config["Numa:Ai:LocalModels:Reader"]=model;
            var services=new ServiceCollection();
            services.AddSingleton<IConfiguration>(config);
            services.AddSingleton<IStoryProvider>(new Offline());
            services.AddLocalReaderTransport();
            if (llama)
            {
                Check.Throws<InvalidOperationException>(()=>services.AddRoutedStoryWriter(config,development:false),
                    "A worker accepted the retired standalone model configuration.");
                return false;
            }
            services.AddRoutedStoryWriter(config,development:false);
            await using var container=services.BuildServiceProvider();
            await using var scope=container.CreateAsyncScope();
            return ReviewWorkerRoute.Configured(scope.ServiceProvider.GetRequiredService<StoryWriter>());
        }
        Check.That(!await Valid(null) && !await Valid("bad alias") && !await Valid("cloud-model") &&
            !await Valid("valid",true,"0") && !await Valid(null,true,"8080") &&
            await Valid("fixture-local") && !await Valid("fixture-local",true,"8080"),
            "An absent model alias or invalid loopback route passed a static worker check.");
    }
}
