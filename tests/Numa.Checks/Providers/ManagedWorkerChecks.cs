using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ManagedWorkerChecks
{
    // Disposable synthetic prompts, no reading or manuscript data. Require
    // all three workers to stay resident after overlapping requests.
    internal static async Task LiveAsync()
    {
        var config=new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var reader=LlamaServer.Model(config,"Reader","qwen35-9b")!;
        var predictor=LlamaServer.PredictiveModel(config) ??
            throw new InvalidOperationException("Start the bundled router with a dedicated predictive worker.");
        var embeddings=LlamaServer.Model(config,"SemanticRecall","bge-m3")!;
        using var handler=new HttpClientHandler { AllowAutoRedirect=false,UseProxy=false };
        using var client=new HttpClient(handler) { Timeout=TimeSpan.FromSeconds(120) };
        LlamaServer.Configure(client,config);
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token=deadline.Token;
        const string evidence="The yellow ferry arrives at noon.";
        async Task Ask(string model)
        {
            var schema=new { type="object",properties=new { color=new { type="string" } },
                required=new[] { "color" },additionalProperties=false };
            var text=await LlamaServer.CompleteAsync(client,model,"Which color is the ferry? Return only JSON.",
                evidence,schema,48,token);
            using var answer=JsonDocument.Parse(text ?? throw new InvalidDataException($"No reply from {model}."));
            Check.That(answer.RootElement.GetProperty("color").GetString()?.Equals("yellow",StringComparison.OrdinalIgnoreCase)==true,
                $"Unexpected response from {model}.");
        }
        var vector=LlamaStoryEmbeddings.EmbedAsync(client,embeddings,[evidence],token);
        await Task.WhenAll(vector,Ask(reader),Ask(predictor));
        var results=await vector;
        Check.That(results is [{ Length: >0 }],"The semantic worker produced no vector.");
        foreach (var model in new[] { reader,predictor,embeddings })
            Check.That(await LlamaServer.ResidencyAsync(client,model,token) is {Loaded:true},
                $"Worker {model} was displaced by an independent request.");
        Console.WriteLine($"Passed concurrent {reader}, {predictor} and {embeddings} with {results[0].Length} dimensions.");
    }

    private sealed class Router : HttpMessageHandler
    {
        internal int Calls,Loads,Prompts;
        internal volatile string State="unloaded";
        internal bool RejectFirst,CrashOnLoad,FailPrompt;
        internal TaskCompletionSource Loading { get; }=new(TaskCreationOptions.RunContinuationsAsynchronously);

        private static HttpResponseMessage Reply(object data)=>new(HttpStatusCode.OK) { Content=JsonContent.Create(data) };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            token.ThrowIfCancellationRequested();
            if (request.RequestUri!.AbsolutePath=="/v1/models")
            {
                var state=State;
                if (state=="loading") Loading.TrySetResult();
                return Reply(new { data=new[]
                {
                    new { id="quay",owned_by="llamacpp",meta=new { size=8192,digest="quay" },
                        status=new { value=state=="failed" ? "unloaded" : state,failed=state=="failed" } },
                    new { id="harbour",owned_by="llamacpp",meta=new { size=4096,digest="harbour" },
                        status=new { value="loaded",failed=false } }
                } });
            }
            if (request.RequestUri.AbsolutePath=="/slots")
            {
                Check.That(request.Method==HttpMethod.Get && request.Content==null &&
                    request.RequestUri.Query=="?model=quay&autoload=false","A sleeping worker received an inference.");
                State="loaded";
                return Reply(new[] { new { is_processing=false } });
            }
            var body=await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            var model=body.GetProperty("model").GetString()!;
            if (request.RequestUri.AbsolutePath=="/models/load")
            {
                Check.That(model=="quay" && !body.TryGetProperty("messages",out _),"Prewarming sent a passage.");
                if (Interlocked.Increment(ref Loads)==1 && RejectFirst) return new(HttpStatusCode.Conflict);
                State=CrashOnLoad ? "failed" : "loaded";
                return Reply(new { success=true });
            }
            Check.That(request.RequestUri.AbsolutePath=="/v1/chat/completions","Unexpected worker control.");
            Interlocked.Increment(ref Prompts);
            if (FailPrompt)
            {
                State="failed";
                return new(HttpStatusCode.BadGateway);
            }
            return Reply(LlamaFixture.Completion(model,"{}"));
        }
    }

    private static HttpClient Client(Router router)=>new(router,false) { BaseAddress=new("http://127.0.0.1:18180/") };

    private static Task<string?> Send(HttpClient client,string model,CancellationToken token=default)=>
        LlamaServer.CompleteAsync(client,model,"Return JSON.","The ship arrives.",null,32,token);

    internal static async Task RunAsync()
    {
        static LlamaServer.WorkerPlan Plan(int maximum,string? predictive=null,int slots=1)=>
            LlamaServer.ReadPlan(JsonSerializer.SerializeToElement(new { maxModels=maximum,reader="quay",predictive,parallel=slots }));
        var plan=Plan(3,"pilot",2);
        Check.That(plan.Slots==2 && !plan.Conflicts("chat","quay","chat","pilot") &&
            !plan.Conflicts("chat","pilot","embedding","map") && !plan.Conflicts("chat","quay","embedding","map") &&
            plan.Conflicts("chat","draft","chat","quay") && plan.Conflicts("embedding","atlas","embedding","map") &&
            Plan(2).Conflicts("chat","quay","chat","pilot") && Plan(1).Conflicts("chat","quay","embedding","map"),
            "Worker classes must respect the active model budget and share the foreground slot.");
        Check.Throws<InvalidDataException>(()=>Plan(3,"quay"),"a predictor cannot be the foreground worker");
        Check.Throws<InvalidDataException>(()=>Plan(2,"pilot"),"the predictive worker requires its own reservation");
        Check.Throws<InvalidDataException>(()=>Plan(3,"pilot",9),"parallelism must be bounded");
        await RejectUnownedAsync();

        using var router=new Router { State="loading" };
        using var client=Client(router);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var pending=Send(client,"quay",deadline.Token);
        await router.Loading.Task.WaitAsync(deadline.Token);
        Check.That(await Send(client,"harbour",deadline.Token)=="{}" && !pending.IsCompleted && router.Loads==0,
            "A loading worker blocked an unrelated healthy worker or requested a duplicate load.");
        router.State="loaded";
        Check.That(await pending=="{}" && router.Prompts==2,"A waiting request was lost or replayed.");
        router.State="unloaded";
        Check.That(await LlamaServer.WarmAsync(client,"quay",deadline.Token) &&
            await LlamaServer.WarmAsync(client,"quay",deadline.Token) && router.Loads==1 && router.Prompts==2,
            "Prewarming must be idempotent and send no inference.");
        router.State="sleeping";
        Check.That(await LlamaServer.WarmAsync(client,"quay",deadline.Token) && router.State=="loaded" &&
            router.Loads==1 && router.Prompts==2,"A sleeping worker needs only a slot probe to wake.");

        using var failed=new Router { RejectFirst=true };
        using var retry=Client(failed);
        Check.That(await Send(retry,"quay",deadline.Token)=="{}" && failed.Loads==2 && failed.Prompts==1,
            "A capacity conflict retries only the worker allocation.");
        failed.FailPrompt=true;
        await Check.ThrowsAsync<HttpRequestException>(()=>Send(retry,"quay",deadline.Token),
            "an ambiguous completion failure must reach the caller");
        Check.That(failed.Prompts==2 && failed.Loads==2,"An ambiguous failure was silently replayed.");
        failed.FailPrompt=false;
        Check.That(await Send(retry,"quay",deadline.Token)=="{}" && failed.Loads==3 && failed.Prompts==3,
            "The next authorized turn did not recover its own failed worker.");
        failed.State="unloaded";
        failed.CrashOnLoad=true;
        await Check.ThrowsAsync<IOException>(()=>Send(retry,"quay",deadline.Token),"a repeatedly crashing worker stops retrying");
        Check.That(failed.Loads==5 && failed.Prompts==3,"Repeated worker failure sent a prompt or retried without bound.");
        Console.WriteLine("Passed managed worker capacity, independent progress, prewarming, ownership and bounded recovery.");
    }

    private static async Task RejectUnownedAsync()
    {
        var directory=Directory.CreateTempSubdirectory("numa-workers-");
        try
        {
            var runtime=directory.CreateSubdirectory(Path.Combine("local","llama.cpp"));
            await File.WriteAllTextAsync(Path.Combine(runtime.FullName,"numa-api.key"),new string('x',64));
            await File.WriteAllTextAsync(Path.Combine(runtime.FullName,"numa-router.json"),
                """{"version":1,"port":18180,"maxModels":3,"parallel":8,"reader":"quay","predictive":"pilot"}""");
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
                { ["Numa:Data:Path"]=directory.FullName }).Build();
            using var router=new Router();
            using var client=Client(router);
            client.BaseAddress=new("http://127.0.0.1:18181/");
            await Check.ThrowsAsync<InvalidDataException>(()=>LlamaServer.InstalledAsync(client,"quay"),
                "an arbitrary loopback endpoint cannot accept local traffic");
            LlamaServer.Configure(client,config);
            await Check.ThrowsAsync<InvalidDataException>(()=>LlamaServer.InstalledAsync(client,"quay"),
                "a local service without a verified bundled executable cannot receive a credential");
            Check.That(router.Calls==0 && LlamaServer.ManagedSlots(config,"quay")==1 && LlamaServer.PredictiveModel(config)==null,
                "An unverified instance advertised capacity or received a request.");
        }
        finally { directory.Delete(recursive:true); }
    }
}
