using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Numa.BookStudio;
using Numa.Inference;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class InferenceHostChecks
{
    private const string Model="reader-fixture";
    private static readonly string First=new('B',64),Second=new('C',64),Third=new('D',64);
    private static TaskCompletionSource Signal()=>new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Replace the downstream transport only. Exercise the real gateway
    // listener, queue, request validation, local adapter and HTTP client.
    private sealed class Stub : HttpMessageHandler,IHttpClientFactory
    {
        internal readonly TaskCompletionSource Held=Signal(),Release=Signal(),Running=Signal(),Cancelled=Signal();
        internal readonly ConcurrentQueue<string> Seen=[];
        internal int Calls;
        internal int? Retention;
        internal bool Unavailable;
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new("http://127.0.0.1:18180/")};

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            Check.That(request.RequestUri!.IsLoopback && request.Headers.Authorization==null &&
                !request.Headers.Contains(InferenceHost.AudienceHeader),"A model call received service credentials.");
            if (Unavailable) return new(HttpStatusCode.ServiceUnavailable);
            static HttpResponseMessage Reply(object data)=>new(HttpStatusCode.OK) {Content=JsonContent.Create(data)};
            switch (request.RequestUri.AbsolutePath)
            {
                case "/v1/models":
                    return Reply(LlamaFixture.Catalog(Model));
                case "/props":
                    return Reply(new {model_alias=Model,is_sleeping=false,vram_bytes=700,ram_bytes=300});
                case "/v1/chat/completions":
                    var envelope=await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                    Retention=AiExecutionUsage.Measurement.RequestedRetention;
                    Check.That(!request.Headers.Contains(InferenceEndpoint.RetentionHeader) &&
                        !envelope.TryGetProperty("keep_alive",out _),"Gateway hints leaked into the local chat protocol.");
                    using (var json=JsonDocument.Parse(envelope.GetProperty("messages")[1].GetProperty("content").GetString()!))
                    {
                        var tag=json.RootElement.GetProperty("tag").GetString()!;
                        Seen.Enqueue(tag);
                        if (tag=="hold")
                        {
                            Held.TrySetResult();
                            await Release.Task.WaitAsync(token);
                        }
                        if (tag=="running")
                        {
                            Running.TrySetResult();
                            try { await Task.Delay(Timeout.InfiniteTimeSpan,token); }
                            finally { Cancelled.TrySetResult(); }
                        }
                        return Reply(LlamaFixture.Completion(Model,JsonSerializer.Serialize(new {tag}),
                            usage:new {prompt_tokens=101,completion_tokens=7}));
                    }
                default: throw new InvalidOperationException("Unexpected downstream endpoint.");
            }
        }
    }

    private sealed class Transport : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)=>new(new HttpClientHandler
            {AllowAutoRedirect=false,UseProxy=false,UseCookies=false});
    }

    internal static async Task RunAsync()
    {
        string secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            [InferenceEndpoint.Prefix+"Port"]="17839",
            [InferenceEndpoint.Prefix+"Key"]=secret,
            [LlamaTextClient.Section+"Enabled"]="true",
            [LlamaTextClient.Section+"Reader"]=Model
        }).Build();
        config[LlamaTextClient.Section+"LlamaCpp:Enabled"]="true";
        Check.Throws<InvalidOperationException>(()=>InferenceHost.Create(config),
            "The gateway accepted a legacy direct server.");
        config[LlamaTextClient.Section+"LlamaCpp:Enabled"]="false";
        using var stub=new Stub();
        await using var app=InferenceHost.Create(config,stub);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token=timeout.Token;
        await app.StartAsync(token);
        try
        {
            var listener=new Uri(app.Urls.Single());
            Check.That(listener.Host=="127.0.0.1","Inference was exposed outside numeric loopback.");
            var scheduler=app.Services.GetRequiredService<InferenceScheduler>();
            using var client=new Transport().CreateClient("");
            client.BaseAddress=listener;
            using (var unauthorized=await client.GetAsync("health",token))
                Check.That(unauthorized.StatusCode==HttpStatusCode.Unauthorized && stub.Calls==0,
                    "Unauthenticated health reached the provider.");
            client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",secret);
            using (var health=await client.GetAsync("health",token))
                Check.That(health.IsSuccessStatusCode && health.Headers.CacheControl?.NoStore==true &&
                    await health.Content.ReadFromJsonAsync<ModelResidency>(token) is {Loaded:true,Model:Model,VramBytes:700},
                    "Health did not expose a measured local model.");
            stub.Unavailable=true;
            using (var missing=await client.GetAsync("health",token))
                Check.That(missing.StatusCode==HttpStatusCode.ServiceUnavailable,"An unavailable model appeared healthy.");
            stub.Unavailable=false;

            static InferenceDispatch Job(string tag,string owner,string priority="Foreground")=>
                new(Guid.NewGuid(),owner,Model,priority,"Return the tag.",JsonSerializer.SerializeToElement(new {tag}),40,null);
            async Task<HttpStatusCode> Post(string url,string owner,HttpContent? content,CancellationToken ct)
            {
                using var request=new HttpRequestMessage(HttpMethod.Post,url){Content=content};
                request.Headers.Add(InferenceHost.AudienceHeader,owner);
                using var reply=await client.SendAsync(request,ct);
                return reply.StatusCode;
            }
            async Task<InferenceReply> Submit(InferenceDispatch job,CancellationToken ct)
            {
                using var request=new HttpRequestMessage(HttpMethod.Post,"generate"){Content=JsonContent.Create(job)};
                request.Headers.Add(InferenceHost.AudienceHeader,job.Audience);
                using var reply=await client.SendAsync(request,ct);
                Check.That(reply.StatusCode==HttpStatusCode.OK,"An authorised inference was not accepted.");
                var result=await reply.Content.ReadFromJsonAsync<InferenceReply>(ct);
                Check.That(result is {InputTokens:101,OutputTokens:7,Answer:not null} && result.Id==job.Id &&
                    result.Answer.Value.GetProperty("tag").GetString()==job.Input.GetProperty("tag").GetString(),
                    "An inference lost its metering or crossed requests.");
                return result!;
            }
            async Task AwaitEntry(Task signal,Task submission)
            {
                if (await Task.WhenAny(signal,submission).WaitAsync(token)==submission)
                {
                    await submission;
                    throw new InvalidOperationException("The fixture request completed before entering its hold.");
                }
            }
            async Task WaitCount(int count,params Task[] admitted)
            {
                while (scheduler.ActiveCount!=count)
                {
                    if (admitted.FirstOrDefault(t=>t.IsCompleted) is {} early)
                    {
                        await early;
                        throw new InvalidOperationException("A waiting request returned before its queue gate opened.");
                    }
                    await Task.Delay(10,token);
                }
            }

            var invalid=Job("secret",First);
            int before=stub.Calls;
            using (var denied=await client.PostAsync("prepare?model=external",null,token))
                Check.That(denied.StatusCode==HttpStatusCode.Conflict && stub.Calls==before,
                    "A client could warm an arbitrary model.");
            var wrongTask=invalid with {Model="external",Priority="Committed"};
            Check.That(await Post("generate",First,JsonContent.Create(wrongTask),token)==HttpStatusCode.BadRequest &&
                stub.Calls==before,"A background task bypassed model and classification validation.");
            client.DefaultRequestHeaders.Add(InferenceEndpoint.RetentionHeader,"301");
            Check.That(await Post("generate",First,JsonContent.Create(invalid),token)==HttpStatusCode.BadRequest &&
                stub.Calls==before,"Invalid retention reached the inference backend.");
            client.DefaultRequestHeaders.Remove(InferenceEndpoint.RetentionHeader);
            foreach (var bad in new[]{invalid with {Priority="0"},invalid with {Priority="foreground"},
                invalid with {Audience=Second},invalid with {Model="external"},invalid with {Tokens=769},
                invalid with {Id=Guid.Empty},invalid with {Schema=JsonSerializer.SerializeToElement(1)}})
                Check.That(await Post("generate",First,JsonContent.Create(bad),token)==HttpStatusCode.BadRequest,
                    "A malformed request or cross-owner header passed validation.");
            Check.That(await Post("generate",First,new StringContent(new string('x',InferenceHost.MaximumBody+1),
                Encoding.UTF8,"application/json"),token)==HttpStatusCode.RequestEntityTooLarge &&
                stub.Calls==before,"An oversized request passed the transport limit.");

            var first=Job("hold",Third);
            var held=Submit(first,token);
            await AwaitEntry(stub.Held.Task,held);
            Check.That(await Post("generate",Third,JsonContent.Create(first),token)==HttpStatusCode.Conflict,
                "The same active ID launched a second inference.");
            var chosen=Job("chosen",First,"Speculative");
            var promoted=Submit(chosen,token);
            await WaitCount(2,promoted);
            var review=Submit(Job("review",Second,"Committed"),token);
            await WaitCount(3,review);
            var prior=Submit(Job("prior",First),token);
            await WaitCount(4,prior);
            var peer=Submit(Job("peer",Second),token);
            await WaitCount(5,peer);
            string path=$"promote/{chosen.Id:D}";
            Check.That(await Post(path,Second,null,token)==HttpStatusCode.NotFound &&
                await Post(path,First,null,token)==HttpStatusCode.NoContent &&
                await Post(path,First,null,token)==HttpStatusCode.NoContent,
                "A different owner could promote a request or repeated selection was not idempotent.");

            using var waiting=CancellationTokenSource.CreateLinkedTokenSource(token);
            var waitingJobs=Enumerable.Range(0,6).Select(i=>Submit(Job("waiting"+i,First),waiting.Token)).ToArray();
            await WaitCount(11,waitingJobs);
            Check.That(await Post("generate",First,JsonContent.Create(Job("overflow",First)),token)==
                HttpStatusCode.TooManyRequests,"The owner cap did not hold under contention.");
            waiting.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(()=>Task.WhenAll(waitingJobs),
                "A disconnected queued request returned a result.");
            await WaitCount(5);
            stub.Release.TrySetResult();
            await Task.WhenAll(held,promoted,review,prior,peer).WaitAsync(token);
            Check.That(stub.Seen.SequenceEqual(["hold","prior","peer","chosen","review"]) &&
                await Post(path,First,null,token)==HttpStatusCode.NotFound,
                "The shared queue lost owner rotation, promotion or completed-request cleanup.");

            using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
            var running=Submit(Job("running",Second),stop.Token);
            await AwaitEntry(stub.Running.Task,running);
            stop.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(()=>running,"A disconnected running request returned a result.");
            await stub.Cancelled.Task.WaitAsync(token);
            await WaitCount(0);

            config[InferenceEndpoint.Prefix+"Port"]=listener.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var gateway=new InferenceGateway(new Transport(),config);
            using var usage=AiExecutionUsage.Capture();
            usage.KeepWarmSeconds=45;
            var live=await gateway.AskAsync(Model,"Return the tag.",JsonSerializer.SerializeToElement(new {tag="client"}),40,null,token);
            Check.That(live?.GetProperty("tag").GetString()=="client" && usage is {InputTokens:101,OutputTokens:7,CostCents:0} &&
                scheduler.ActiveCount==0,"The actual reader client failed the gateway contract.");
            Check.That(stub.Retention==45 && usage.AppliedKeepWarmSeconds is null or 45,
                "The local adapter lost a bounded retention hint or reported a different policy.");
            using var next=AiExecutionUsage.Capture();
            await gateway.AskAsync(Model,"Return the tag.",JsonSerializer.SerializeToElement(new {tag="unhinted"}),40,null,token);
            Check.That(stub.Retention==null && next.AppliedKeepWarmSeconds==null,
                "An unhinted request inherited another operation's retention policy.");
            Console.WriteLine("Passed authenticated loopback inference, owner fairness, admission, promotion, cancellation and usage.");
        }
        finally
        {
            stub.Release.TrySetResult();
            await app.StopAsync();
        }
    }
}
