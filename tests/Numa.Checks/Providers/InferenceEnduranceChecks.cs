using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Numa.BookStudio;
using Numa.Inference;
using Numa.Intelligence;
using Numa.Web.Services;

namespace Numa.Checks;

// Two independent reader pools share the production Kestrel scheduler.
// The only replacement is the downstream HTTP transport. Neither llama-server
// nor a real model, account, database, user prompt or disk fixture is used.
internal static class InferenceEnduranceChecks
{
    private const string Model="endurance-fixture";
    private static TaskCompletionSource Signal()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
    private sealed record Seat(string Owner,Guid Reading,string Digest);
    private sealed class Hold
    {
        internal readonly TaskCompletionSource Entered=Signal(),Release=Signal(),Exited=Signal();
    }

    private sealed class Downstream : HttpMessageHandler,IHttpClientFactory
    {
        internal readonly Hold Admission=new(),Cancellation=new(),Shutdown=new();
        internal int Calls,Running,Overlap,Leaks,Failures;
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new Uri("http://127.0.0.1:18180/")};

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (request.RequestUri is not { IsLoopback:true } uri || request.Headers.Authorization!=null ||
                request.Headers.Contains(InferenceHost.AudienceHeader))
            {
                Interlocked.Increment(ref Leaks);
                throw new InvalidOperationException("The adapter exposed service credentials.");
            }
            static HttpResponseMessage Reply(object data)=>new(HttpStatusCode.OK) { Content=JsonContent.Create(data) };
            if (uri.AbsolutePath=="/v1/models")
                return Reply(LlamaFixture.Catalog(Model));
            if (uri.AbsolutePath!="/v1/chat/completions") throw new InvalidOperationException("Unexpected downstream call.");
            var input=await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            using var prompt=JsonDocument.Parse(input.GetProperty("messages")[1].GetProperty("content").GetString()!);
            var tag=prompt.RootElement.GetProperty("tag").GetString()!;
            Interlocked.Increment(ref Calls);
            if (Interlocked.Increment(ref Running)>1) Interlocked.Increment(ref Overlap);
            try
            {
                var hold=tag switch {"hold"=>Admission,"cancel"=>Cancellation,"shutdown"=>Shutdown,_=>null};
                if (hold!=null)
                {
                    hold.Entered.TrySetResult();
                    try { await hold.Release.Task.WaitAsync(token); }
                    finally { hold.Exited.TrySetResult(); }
                }
                if (tag is "timeout" or "unavailable")
                {
                    Interlocked.Increment(ref Failures);
                    if (tag=="timeout") throw new TimeoutException("Simulated local timeout.");
                    return new(HttpStatusCode.ServiceUnavailable);
                }
                await Task.Delay(1,token);
                return Reply(LlamaFixture.Completion(Model,JsonSerializer.Serialize(new {tag}),
                    usage:new {prompt_tokens=31,completion_tokens=5}));
            }
            finally { Interlocked.Decrement(ref Running); }
        }
    }

    private sealed class Clients(IConfiguration config) : IHttpClientFactory,IDisposable
    {
        private readonly SocketsHttpHandler pool=new() {UseProxy=false,UseCookies=false,AllowAutoRedirect=false,
            MaxConnectionsPerServer=32};
        internal readonly AiExecutor Executor=new(localSlots:8);
        public HttpClient CreateClient(string name)=>new(pool,false);
        public void Dispose()=>pool.Dispose();

        internal async Task<JsonElement?> Ask(Seat seat,int revision,string tag,ReadingPriority priority,CancellationToken token)
        {
            var gateway=new InferenceGateway(this,config);
            var job=new ReadingJob(seat.Owner,seat.Reading,revision,seat.Digest,Guid.NewGuid());
            using var scope=new ReadingWork(job,executor:Executor,model:Model);
            var result=await ReadingWork.InferAsync("Prose writer","Endurance",true,Model,priority,
                ct=>gateway.AskAsync(Model,"Return only the tag.",JsonSerializer.SerializeToElement(new {tag}),40,null,ct),
                token,localWriter:true);
            Check.That(ReadingWork.Current?.Identity==job && LocalDispatchContext.Current==null,
                "A parallel request replaced its caller's identity or leaked its dispatch scope.");
            return result;
        }

        internal async Task<HttpStatusCode> Post(Uri address,string key,InferenceDispatch dispatch,string audience,
            CancellationToken token)
        {
            using var client=CreateClient("");
            using var request=new HttpRequestMessage(HttpMethod.Post,new Uri(address,"generate"))
                {Content=JsonContent.Create(dispatch)};
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
            request.Headers.Add(InferenceHost.AudienceHeader,audience);
            using var response=await client.SendAsync(request,token);
            return response.StatusCode;
        }
    }

    private static async Task WaitCount(InferenceScheduler scheduler,int target,CancellationToken token)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (scheduler.ActiveCount!=target) await Task.Delay(5,limit.Token);
    }

    private static async Task ProbeAsync(Clients[] pools,Uri address,string key,string stale,
        InferenceScheduler scheduler,Downstream stub,Seat seat,CancellationToken token)
    {
        var audience=new string('A',64);
        var other=new string('B',64);
        var gate=new InferenceDispatch(Guid.NewGuid(),audience,Model,"Foreground","Return the tag.",
            JsonSerializer.SerializeToElement(new {tag="hold"}),40,null);
        var held=pools[0].Post(address,key,gate,audience,token);
        try
        {
            await stub.Admission.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
            var next=gate with {Id=Guid.NewGuid(),Input=JsonSerializer.SerializeToElement(new {tag="queued"})};
            Check.That(await pools[1].Post(address,key,gate,audience,token)==HttpStatusCode.Conflict &&
                await pools[1].Post(address,key,next,other,token)==HttpStatusCode.BadRequest &&
                await pools[1].Post(address,stale,next,audience,token)==HttpStatusCode.Unauthorized,
                "A duplicate, mismatched audience or stale service key reached the shared model.");
            using var cancel=CancellationTokenSource.CreateLinkedTokenSource(token);
            var waiting=Enumerable.Range(0,7).Select(i=>pools[i%2].Post(address,key,
                next with {Id=Guid.NewGuid()},audience,cancel.Token)).ToArray();
            await WaitCount(scheduler,8,token);
            Check.That(await pools[1].Post(address,key,next,audience,token)==HttpStatusCode.TooManyRequests,
                "An owner exceeded the shared limit by using a second client pool.");
            await cancel.CancelAsync();
            await Check.ThrowsAsync<OperationCanceledException>(()=>Task.WhenAll(waiting),"Queued requests survived cancellation.");
            await WaitCount(scheduler,1,token);
            Check.That(stub.Calls==1,"A rejected or cancelled waiter dispatched downstream.");
        }
        finally { stub.Admission.Release.TrySetResult(); }
        Check.That(await held==HttpStatusCode.OK,"The gate request did not complete.");
        await WaitCount(scheduler,0,token);

        var running=pools[0].Ask(seat,0,"cancel",ReadingPriority.Committed,token);
        await stub.Cancellation.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
        var executor=pools[0].Executor;
        var job=executor.Snapshot(seat.Owner,seat.Reading,seat.Digest).Single();
        Check.That(!await pools[1].Executor.CancelAsync(seat.Owner,seat.Reading,seat.Digest,job.Id) &&
            !await executor.CancelAsync("another",seat.Reading,seat.Digest,job.Id) &&
            await executor.CancelAsync(seat.Owner,seat.Reading,seat.Digest,job.Id),
            "The live cancellation did not stay with its issuing reader.");
        await Check.ThrowsAsync<OperationCanceledException>(()=>running,"A cancelled model request returned an answer.");
        await stub.Cancellation.Exited.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
        await WaitCount(scheduler,0,token);
        foreach (var failure in new[]{"timeout","unavailable"})
            Check.That(await pools[1].Ask(seat,0,failure,ReadingPriority.Foreground,token)==null,
                "A simulated provider failure produced usable text.");
        var recovered=await pools[0].Ask(seat,0,"recovery",ReadingPriority.Foreground,token);
        Check.That(recovered?.GetProperty("tag").GetString()=="recovery" && stub.Failures==2 &&
            stub.Calls==5 && scheduler.ActiveCount==0,"A failed model request poisoned the next call or triggered a retry.");
    }

    internal static async Task RunAsync(int readers,int rounds)
    {
        if (readers is <8 or >128) throw new ArgumentOutOfRangeException(nameof(readers));
        if (rounds is <1 or >25) throw new ArgumentOutOfRangeException(nameof(rounds));
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token=limit.Token;
        var seats=Enumerable.Range(0,readers).Select(i=>new Seat($"fixture-{i}",Guid.NewGuid(),
            i%3==0 ? "fixture-tower" : "fixture-orchard")).ToArray();
        var times=new double[readers*rounds];
        var elapsed=new Stopwatch();
        var initial=GC.GetTotalMemory(false);
        var allocated=GC.GetTotalAllocatedBytes();
        var collections=Enumerable.Range(0,3).Select(GC.CollectionCount).ToArray();
        string stale=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        int round=0;
        for (int epoch=0;epoch<2;epoch++)
        {
            var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {
                [InferenceEndpoint.Prefix+"Port"]="17839",[InferenceEndpoint.Prefix+"Key"]=key,
                [LlamaTextClient.Section+"Enabled"]="true",[LlamaTextClient.Section+"Reader"]=Model
            }).Build();
            using var stub=new Downstream();
            await using var app=InferenceHost.Create(config,stub);
            await app.StartAsync(token);
            using var a=new Clients(config);
            using var b=new Clients(config);
            Clients[] pools=[a,b];
            var scheduler=app.Services.GetRequiredService<InferenceScheduler>();
            try
            {
                var address=new Uri(app.Urls.Single());
                Check.That(address.Host=="127.0.0.1","The fixture listener must stay on loopback.");
                config[InferenceEndpoint.Prefix+"Port"]=address.Port.ToString(CultureInfo.InvariantCulture);
                await ProbeAsync(pools,address,key,stale,scheduler,stub,seats[0],token);
                var priorities=Enum.GetValues<ReadingPriority>();
                int end=epoch==0 ? (rounds+1)/2 : rounds;
                for (;round<end;round++)
                {
                    int revision=round+1;
                    int before=stub.Calls;
                    async Task Send(int i)
                    {
                        var tag=$"r{revision}-s{i}";
                        var pool=pools[(i+revision)%2];
                        var seat=seats[i];
                        var started=Stopwatch.GetTimestamp();
                        var response=await pool.Ask(seat,revision,tag,priorities[(i+revision)%priorities.Length],token);
                        times[(revision-1)*readers+i]=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                        var receipt=pool.Executor.Snapshot(seat.Owner,seat.Reading,seat.Digest);
                        Check.That(response?.GetProperty("tag").GetString()==tag && receipt.Count is >0 and <=64 &&
                            receipt[0] is {Status:AiJobStatus.Completed,InputTokens:31,OutputTokens:5,CostCents:0},
                            "A reader received another request's answer or invalid metering.");
                    }
                    elapsed.Start();
                    await Task.WhenAll(Enumerable.Range(0,readers).Select(Send)).WaitAsync(token);
                    elapsed.Stop();
                    Check.That(stub.Calls-before==readers && scheduler.ActiveCount==0 && stub.Running==0 &&
                        pools.All(p=>p.Executor.ActiveCount==0) && stub.Overlap==0 && stub.Leaks==0 &&
                        ReadingWork.Current==null && LocalDispatchContext.Current==null,
                        "A round retained an active slot or response, exceeded model capacity or duplicated work.");
                }
                // Stop mid-generation. A fresh host must reject the old key
                // and accept new work from exactly the same synthetic readers.
                var exiting=a.Ask(seats[0],round+1,"shutdown",ReadingPriority.Foreground,token);
                await stub.Shutdown.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
                await app.StopAsync(token);
                await stub.Shutdown.Exited.Task.WaitAsync(TimeSpan.FromSeconds(10),token);
                try { Check.That(await exiting==null,"Stopping the model host produced a candidate."); }
                catch (HttpRequestException) { }
                await WaitCount(scheduler,0,token);
                foreach (var pool in pools)
                foreach (var seat in seats)
                {
                    await pool.Executor.ForgetAsync(seat.Owner,seat.Reading);
                    Check.That(pool.Executor.Snapshot(seat.Owner,seat.Reading,seat.Digest).Count==0,
                        "Removal retained reading activity.");
                }
                Check.That(stub.Running==0 && stub.Overlap==0 && pools.All(p=>p.Executor.ActiveCount==0),
                    "Stopping the host leaked a model slot.");
            }
            finally
            {
                stub.Admission.Release.TrySetResult();
                stub.Shutdown.Release.TrySetResult();
                stub.Cancellation.Release.TrySetResult();
                if (!app.Lifetime.ApplicationStopped.IsCancellationRequested)
                {
                    using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await app.StopAsync(cleanup.Token);
                }
            }
            stale=key;
        }
        Array.Sort(times);
        double Percentile(double p)=>times[(int)Math.Ceiling(p*times.Length)-1];
        Console.WriteLine($"Passed two client pools, two Kestrel lifetimes, authenticated admission, cancellation, timeout, unavailability and restart.");
        Console.WriteLine(FormattableString.Invariant(
            $"Measured {readers} readers × {rounds} rounds · {times.Length} completed · {elapsed.Elapsed.TotalSeconds:F2} s · {times.Length/elapsed.Elapsed.TotalSeconds:F1} calls/s · p50/p95/p99 {Percentile(.5):F2}/{Percentile(.95):F2}/{Percentile(.99):F2} ms"));
        var gc=string.Join("/",collections.Select((n,i)=>GC.CollectionCount(i)-n));
        Console.WriteLine(FormattableString.Invariant(
            $"Managed allocation {(GC.GetTotalAllocatedBytes()-allocated)/1048576d:F2} MiB · heap delta {(GC.GetTotalMemory(false)-initial)/1048576d:F2} MiB · GC 0/1/2 {gc}"));
        Console.WriteLine("Only loopback requests to the production inference host. One stub model slot with a 1 ms requested delay. No paid calls.");
    }
}
