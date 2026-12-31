using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ModelResidencyChecks
{
    private const string Alias="quay";

    private sealed class Hosted : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default) => throw new InvalidOperationException("Unexpected hosted call.");
    }

    private sealed class Server : HttpMessageHandler,IHttpClientFactory
    {
        internal List<string> Calls { get; }=[];
        internal bool Running,Remote,Sleeping,WrongAlias,Unavailable;
        internal CancellationTokenSource? Cancel;
        public HttpClient CreateClient(string name) => new(this,false)
            { BaseAddress=new("http://127.0.0.1:18180/") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var uri=request.RequestUri!;
            Check.That(uri.IsLoopback && request.Headers.Authorization == null,"A local probe changed trust boundary.");
            var path=uri.AbsolutePath;
            Calls.Add(path);
            Cancel?.Cancel();
            token.ThrowIfCancellationRequested();
            if (Unavailable) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            Check.That(uri.Port==18180, "A residency probe left the bundled router.");
            if (path=="/models/load")
            {
                Check.That(request.Method==HttpMethod.Post,"A load was not requested explicitly.");
                Running=true;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(new {success=true}) });
            }
            if (path!="/v1/chat/completions")
                Check.That(request.Method==HttpMethod.Get && request.Content==null,"Unexpected model operation.");
            object payload=path switch
            {
                "/v1/models" => new { data=new[] { LlamaFixture.Model(WrongAlias ? "unrelated" : Alias,Running,remote:Remote) } },
                "/props" when !Sleeping => new { model_alias=Alias,is_sleeping=false,vram_bytes=700,ram_bytes=300 },
                "/props" => new { model_alias=Alias, is_sleeping=Sleeping, model_path="private-path" },
                "/v1/chat/completions" => LlamaFixture.Completion(Alias,"{}",
                    loadMs:Sleeping ? 81.1 : Calls.Count(s=>s==path)==1 ? 1827 : 9),
                _ => throw new NotSupportedException("Unexpected adapter endpoint.")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=JsonContent.Create(payload) });
        }
    }

    internal static async Task RunAsync()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:LocalModels:Enabled"]="true", ["Numa:Ai:LocalModels:Reader"]=Alias
        }).Build();
        using var server=new Server();
        var local=new LlamaTextClient(server,config);
        var access=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        IModelResidencyProbe probe=new LlamaWritingProvider(local,new Hosted(),false,access);
        using (access.AuthorizeReading("fixture",Guid.NewGuid(),1,Guid.NewGuid(),1,"fixture/hosted"))
            Check.That(await probe.ObserveAsync()==null && server.Calls.Count==0,"A hosted task probed the local device.");
        var before=DateTimeOffset.UtcNow;
        var cold=await probe.ObserveAsync();
        Check.That(cold is { Route:"llama.cpp", Model:Alias, Loaded:false, VramBytes:null,RamBytes:null,
                Experts:64, ActiveExperts:8, WarmStartMs:null, ColdStartMs:null } && cold.ObservedAt>=before &&
            server.Calls.SequenceEqual(["/v1/models"]),
            "An installed model was treated as resident or inference was used to probe it.");
        await local.AskAsync(LocalTextTask.Reader,"Fixture",new { },32,default);
        server.Running=true;
        Check.That(await probe.ObserveAsync() is { Loaded:true, VramBytes:700, RamBytes:300, ColdStartMs:1827 },
            "Runtime memory or cold generation load time was lost.");
        await local.AskAsync(LocalTextTask.Reader,"Fixture",new { },32,default);
        Check.That(await probe.ObserveAsync() is { Loaded:true, ColdStartMs:1827, WarmStartMs:9 } &&
            server.Calls.Count(s=>s=="/v1/chat/completions")==2,"A warm load replaced the cold measurement or triggered extra inference.");
        server.Remote=true;
        Check.That(await probe.ObserveAsync() is { Loaded:null } && server.Calls[^1]=="/v1/models",
            "An unverified router model supplied local metadata.");

        server.Calls.Clear();
        server.Sleeping=true;
        server.Remote=false;
        var llama=new LlamaTextClient(server,config);
        var sleep=await llama.ObserveAsync(default);
        Check.That(sleep is { Route:"llama.cpp", Loaded:false, Experts:64, ActiveExperts:8,
                VramBytes:null, RamBytes:null } && server.Calls.SequenceEqual(["/v1/models","/props"]) &&
            !JsonSerializer.Serialize(sleep).Contains("private-path"),
            "A sleeping server was mistaken for a resident model or leaked its path.");
        await llama.AskAsync(LocalTextTask.Reader,"Fixture",new { },32,default);
        server.Sleeping=false;
        Check.That(await llama.ObserveAsync(default) is { Loaded:true, ColdStartMs:81, WarmStartMs:null },
            "Prompt processing time was counted as model startup.");
        server.WrongAlias=true;
        Check.That(await llama.ObserveAsync(default) is { Loaded:null } && server.Calls[^1]=="/v1/models",
            "An unrelated server supplied model metadata.");
        server.Unavailable=true;
        Check.That(await llama.ObserveAsync(default) is { Loaded:null },"An unavailable replica was declared cold.");
        using var stop=new CancellationTokenSource();
        server.Cancel=stop;
        await Check.ThrowsAsync<OperationCanceledException>(()=>llama.ObserveAsync(stop.Token),
            "The residency probe swallowed cancellation.");
        var count=server.Calls.Count;
        config["Numa:Ai:Enabled"]="false";
        Check.That(await probe.ObserveAsync()==null && await llama.ObserveAsync(default)==null && server.Calls.Count==count,
            "Revoked model permission still allowed a probe.");
    }
}
