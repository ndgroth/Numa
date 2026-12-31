using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProviderExecutionUsageChecks
{
    private const string Model = "fixture";
    private static readonly IConfiguration Config = new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?>
        {
            ["Numa:Ai:LocalModels:Enabled"] = "true",
            ["Numa:Ai:LocalModels:Reader"] = Model,
            ["Numa:Ai:LocalProfiles:Model"] = Model,
            ["Numa:Ai:LocalInterpretation:Enabled"] = "true",
            ["Numa:Ai:LocalInterpretation:Model"] = Model
        }).Build();

    private sealed class Server : HttpMessageHandler, IHttpClientFactory
    {
        internal object Response { get; set; } = new { };
        public HttpClient CreateClient(string name) =>
            new(this, false) { BaseAddress = new("http://127.0.0.1:18180") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            object body = request.RequestUri!.AbsolutePath switch
            {
                "/v1/models" => new { data = new[] { new { id=Model, owned_by="llamacpp", meta=new { size=1, digest="local" } } } },
                "/v1/chat/completions" or "/v1/embeddings" => Response,
                _ => throw new InvalidOperationException("Unexpected local endpoint.")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }

    internal static async Task RunAsync()
    {
        await AdaptiveRoutingChecks.ExecutionUsageAsync();
        await StudioRecoveryChecks.ImageExecutionUsageAsync();
        await LocalAsync();
        await EmbeddingsAsync();
        await ParallelAsync();
    }

    private static async Task EmbeddingsAsync()
    {
        using var server=new Server();
        using var http=server.CreateClient("fixture");
        var local=await LlamaStoryEmbeddings.InstalledAsync(http,Model);
        Check.That(local.Digest.StartsWith("llama.cpp-v1:",StringComparison.Ordinal),
            "Embeddings reused the previous runtime's cache identity.");
        static object Vector(int index,params float[] embedding)=>new { index,embedding };
        server.Response=new {model=Model,data=new[]{Vector(1,0,9),Vector(0,3,4)}};
        var vectors=await LlamaStoryEmbeddings.EmbedAsync(http,Model,["first","second"]);
        Check.That(vectors.Length==2 && Math.Abs(vectors[0][0]-.6)<.00001 && vectors[1][1]==1 &&
            Math.Abs(LlamaStoryEmbeddings.Similarity(vectors[0],vectors[1])-.8)<.00001,
            "The local server changed candidate ordering or normalization.");
        foreach (var response in new[]
        {
            new {model="another",data=new[]{Vector(0,1),Vector(1,1)}},
            new {model=Model,data=new[]{Vector(0,1),Vector(1,0)}},
            new {model=Model,data=new[]{Vector(0,1),Vector(0,1)}},
            new {model=Model,data=new[]{Vector(0,1),Vector(1,1,1)}}
        })
        {
            server.Response=response;
            await Check.ThrowsAsync<InvalidDataException>(()=>LlamaStoryEmbeddings.EmbedAsync(http,Model,["one","two"]),
                "A malformed response reached the semantic index.");
        }
    }

    private static async Task LocalAsync()
    {
        using var server = new Server();
        using var http = server.CreateClient("fixture");
        var client = new LlamaTextClient(server, Config);
        using var usage = AiExecutionUsage.Capture();
        server.Response = LlamaFixture.Completion(Model,"""{"completion_tokens":999}""",
            usage:new { prompt_tokens=1.5,completion_tokens=-1 });
        Check.That(await client.AskAsync(LocalTextTask.Reader, "Test", new { }, 48, default) != null &&
            usage.InputTokens == null && usage.OutputTokens == null,
            "Optional malformed counts invalidated the answer or model text supplied usage.");

        server.Response = new { model=Model,data=new[] { new {index=0,embedding=new[] { 1f }} }, usage=new {prompt_tokens=7} };
        await LlamaStoryEmbeddings.EmbedAsync(http, Model, ["test"]);
        Check.That(usage.InputTokens == 7 && usage.OutputTokens == null, "Embeddings invented an output count.");
        server.Response = LlamaFixture.Completion(Model,"""{"scores":[]}""",usage:new {prompt_tokens=11,completion_tokens=3});
        var review = new LlamaObservations("Test", ["interest"], conduct: true);
        Check.That(await review.ReadAsync<object>(server, Config, new(server, Config), new { }, default) is [] &&
            usage.InputTokens == 18 && usage.OutputTokens == 3, "Missing local observation usage.");
        server.Response = LlamaFixture.Completion(Model,"""{"action":"choice-1"}""",usage:new {prompt_tokens=19,completion_tokens=5});
        var actions = new LlamaActionInterpreter(http, Config, new LinkedProfileAuthorChecks.Host(Environment.CurrentDirectory));
        Check.That(await actions.SuggestAsync("Wait", "A bell rings.", ["Wait"]) == 0 &&
            usage.InputTokens == 37 && usage.OutputTokens == 8 && usage.CostCents == null,
            "Local action usage did not accumulate or created a credit charge.");
    }

    private static async Task ParallelAsync()
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task MeasureAsync(bool truncated, int input)
        {
            using var server = new Server();
            var client = new LlamaTextClient(server, Config);
            using var usage = AiExecutionUsage.Capture();
            await start.Task;
            server.Response=LlamaFixture.Completion(Model,"{}",truncated ? "length" : "stop",
                new {prompt_tokens=input,completion_tokens=4,total_tokens=99});
            var answer = await client.AskAsync(LocalTextTask.Reader, "Test", new { }, 48, default);
            Check.That(answer.HasValue == !truncated && usage.InputTokens == input && usage.OutputTokens == 4 &&
                usage.CostCents == null, "A concurrent job lost usage, counted another request or accepted truncated text.");
        }

        using var outer = AiExecutionUsage.Capture();
        var first = MeasureAsync(true, 101);
        var second = MeasureAsync(false, 37);
        start.SetResult();
        await Task.WhenAll(first, second);
        Check.That(outer.InputTokens == null && outer.OutputTokens == null && outer.CostCents == null,
            "A child job leaked model usage to its caller.");
    }
}
