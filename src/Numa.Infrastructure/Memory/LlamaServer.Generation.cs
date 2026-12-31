using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Numa.Intelligence;

namespace Numa.Web.Services;

public static partial class LlamaServer
{
    // Serialise switches across the reader and Studio. A shared use handle
    // remains open through inference so another host cannot evict this model.
    private static FileStream? TryLease(string path,bool exclusive)
    {
        try
        {
            return new(path,FileMode.Open,FileAccess.Read,exclusive ? FileShare.None : FileShare.Read);
        }
        catch (IOException) { return null; }
    }

    private static async Task<bool> ReleaseIdleAsync(HttpClient client,Entry other,CancellationToken token)
    {
        if (other.Folder==null || other.State is not ("sleeping" or "loaded")) return false;
        using var release=TryLease(Path.Combine(other.Folder,"model.json"),true);
        if (release==null) return false;
        if (other.State=="loaded")
        {
            var slots=await SlotsAsync(client,other.Alias,token);
            if (slots.ValueKind!=JsonValueKind.Array || slots.GetArrayLength()==0 ||
                slots.EnumerateArray().Any(s=>Field(s,"is_processing").ValueKind!=JsonValueKind.False)) return false;
        }
        var result=await RequestAsync(client,"models/unload?wait=1",new {model=other.Alias},token);
        return Field(result,"success").ValueKind==JsonValueKind.True;
    }

    private static async Task<bool> MakeSpaceAsync(HttpClient client,Entry target,JsonElement[] inventory,
        bool speculative,CancellationToken token)
    {
        if (!Endpoints.TryGetValue(client,out var endpoint)) return true;
        var plan=VerifyRouter(endpoint);
        var occupied=0;
        foreach (var row in inventory)
        {
            if (Text(row,"id")==target.Alias || Text(Field(row,"status"),"value")=="unloaded") continue;
            var other=ReadEntry(client,row);
            if (!plan.Conflicts(target.Kind!,target.Alias,other.Kind!,other.Alias))
            {
                occupied++;
                continue;
            }
            if (speculative || !await ReleaseIdleAsync(client,other,token)) return false;
        }
        return occupied<plan.Maximum;
    }

    private static Task<JsonElement> SlotsAsync(HttpClient client,string alias,CancellationToken token)=>
        RequestAsync(client,"slots?model="+Uri.EscapeDataString(alias)+"&autoload=false",null,token);

    // Prediction is best effort. Never queue behind a switch, replace an
    // existing worker or send a prompt. /slots wakes a sleeping worker via
    // its task queue; hold only its individual lease while it wakes.
    public static async Task<bool> WarmAsync(HttpClient client,string model,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        FileStream? lease=null;
        try
        {
            if (!await Changes.WaitAsync(0,token)) return false;
            Entry target;
            try
            {
                using var gate=TrySwitch(client);
                if (gate==null && Endpoints.TryGetValue(client,out _)) return false;
                var inventory=await ListAsync(client,limit.Token);
                target=Resolve(client,inventory,model);
                if (target.Folder!=null) CancelRelease(target.Alias);
                if (target.State is "loaded" or "loading") return true;
                if (target.State!="sleeping")
                {
                    if (target.State!="unloaded" || target.Failed ||
                        !await MakeSpaceAsync(client,target,inventory,true,limit.Token)) return false;
                    await StartWorkerAsync(client,target.Alias,limit.Token);
                    return true;
                }
                if (target.Folder!=null && (lease=TryLease(Path.Combine(target.Folder,"model.json"),false))==null)
                    return false;
            }
            finally { Changes.Release(); }
            var slots=await SlotsAsync(client,target.Alias,limit.Token);
            return slots.ValueKind==JsonValueKind.Array && slots.GetArrayLength()>0;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or
            InvalidDataException or JsonException or UnauthorizedAccessException) { return false; }
        finally { lease?.Dispose(); }
    }

    private static async Task StartWorkerAsync(HttpClient client,string alias,CancellationToken token)
    {
        var response=await RequestAsync(client,"models/load",new {model=alias},token);
        if (Field(response,"success").ValueKind!=JsonValueKind.True)
            throw new InvalidDataException("Model load declined.");
    }

    private sealed record Reservation(Entry Entry,FileStream? Handle,double LoadMs) : IDisposable
    {
        public void Dispose()=>Handle?.Dispose();
    }

    private static async Task<Reservation> AcquireAsync(HttpClient client,string model,string kind,string? distinctFrom,
        CancellationToken token)
    {
        var clock=Stopwatch.StartNew();
        bool requested=false,loading=false;
        int attempts=0,accepted=0;
        FileStream? lease=null;
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        stop.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            while (true)
            {
                await Changes.WaitAsync(stop.Token);
                try
                {
                    using var gate=TrySwitch(client);
                    if ((gate!=null || !Endpoints.TryGetValue(client,out _)) && await ReserveAsync() is {} result)
                    {
                        if (result.Entry.Folder!=null) CancelRelease(result.Entry.Alias);
                        lease=null; // ownership moves to the generation or embedding request
                        return result;
                    }
                }
                finally { Changes.Release(); }
                // A slow worker or an in-use model must not hold up the other
                // worker classes. Keep only the shared per-model reservation.
                await Task.Delay(TimeSpan.FromMilliseconds(200),stop.Token);
            }
        }
        finally { lease?.Dispose(); }

        async Task<Reservation?> ReserveAsync()
        {
            var inventory=await ListAsync(client,stop.Token);
            var target=Resolve(client,inventory,model);
            if (target.Kind!=null && target.Kind!=kind)
                throw new InvalidDataException("The selected GGUF does not support this task.");
            CheckDistinct(client,target,inventory,distinctFrom);
            if (target.Folder!=null)
            {
                lease??=TryLease(Path.Combine(target.Folder,"model.json"),false);
                if (lease==null) return null;
            }
            if (target.State is "loaded" or "sleeping")
                return new(target,lease,requested || loading ? clock.Elapsed.TotalMilliseconds : 0);
            if (target.State=="loading") loading=true;
            if (target.State!="unloaded") return null;
            // A rejected capacity request and a confirmed child exit are
            // safe to recover here. A submitted inference is never replayed.
            if (requested && !target.Failed && !loading) return null;
            if (accepted>=2 || attempts>=3)
                throw new IOException("The llama.cpp worker could not start.");
            if (!await MakeSpaceAsync(client,target,inventory,false,stop.Token)) return null;
            attempts++;
            requested=loading=false;
            try
            {
                await StartWorkerAsync(client,target.Alias,stop.Token);
                requested=true;
                accepted++;
            }
            catch (HttpRequestException ex) when (attempts<3 && ex.StatusCode is
                HttpStatusCode.Conflict or HttpStatusCode.InternalServerError or HttpStatusCode.ServiceUnavailable)
            {
                // Recheck the live inventory before retrying a slot allocation.
            }
            return null;
        }
    }

    private static FileStream? TrySwitch(HttpClient client)
    {
        if (!Endpoints.TryGetValue(client,out var endpoint)) return null;
        var path=Path.Combine(endpoint.Runtime,"numa-models.ini");
        if (!File.Exists(path) || new FileInfo(path).LinkTarget!=null)
            throw new InvalidDataException("Prepare the model router first.");
        return TryLease(path,true);
    }

    public static async Task<ModelResidency?> ResidencyAsync(HttpClient client,string model,CancellationToken token)
    {
        var entry=Resolve(client,await ListAsync(client,token),model);
        var meta=Field(entry.Metadata,"meta");
        var loaded=entry.State=="loaded";
        long? vram=null,ram=null;
        if (loaded)
        {
            var props=await RequestAsync(client,"props?model="+Uri.EscapeDataString(entry.Alias),null,token);
            if (Text(props,"model_alias") is {} alias && alias!=entry.Alias) return null;
            if (Field(props,"is_sleeping").ValueKind==JsonValueKind.True) loaded=false;
            vram=Number(props,"vram_bytes");
            ram=Number(props,"ram_bytes");
            var devices=Field(Field(Field(entry.Metadata,"memory"),"effective"),"devices");
            if (devices.ValueKind==JsonValueKind.Array)
            {
                foreach (var device in devices.EnumerateArray())
                {
                    if (Number(device,"model") is not {} bytes) continue;
                    var size=bytes+(Number(device,"context")??0)+(Number(device,"compute")??0);
                    if (Text(device,"kind")=="device") vram=(vram??0)+size;
                    if (Text(device,"kind")=="host") ram=(ram??0)+size;
                }
            }
        }
        var experts=Count(meta,"n_expert");
        var used=Count(meta,"n_expert_used");
        return new("llama.cpp",entry.Alias,loaded,vram,ram,experts is >0?experts:null,
            used is >0 && used<=experts ? used:null,DateTimeOffset.UtcNow,null,null);
    }

    public static async Task<string?> CompleteAsync(HttpClient client,string model,string system,string prompt,
        object? schema,int maxTokens,CancellationToken token=default,string? distinctFrom=null,
        int? keepWarmSeconds=null,double temperature=0,int? seed=null,Action<int,int>? usage=null,Action<double>? startupMs=null)
    {
        if (maxTokens is <1 or >16384 || temperature is <0 or >2 || !double.IsFinite(temperature) ||
            Encoding.UTF8.GetByteCount(system)+Encoding.UTF8.GetByteCount(prompt)>262144)
            throw new InvalidDataException("Local generation exceeds its budget.");
        object format=schema==null ? new { type="json_object" } :
            new { type="json_schema",json_schema=new { name="numa",strict=true,schema } };
        using var active=await AcquireAsync(client,model,"chat",distinctFrom,token);
        var alias=active.Entry.Alias;
        var body=new Dictionary<string,object>
        {
            ["model"]=alias,["messages"]=new[]{new {role="system",content=system},new {role="user",content=prompt}},
            ["response_format"]=format,["stream"]=false,["cache_prompt"]=true,["temperature"]=temperature,
            ["max_tokens"]=maxTokens,["chat_template_kwargs"]=new {enable_thinking=false}
        };
        if (active.Entry.ReasoningFormat is {} mode) body["reasoning_format"]=mode;
        if (seed.HasValue) body["seed"]=seed.Value;
        var answer=await RequestAsync(client,"v1/chat/completions",body,token);
        token.ThrowIfCancellationRequested();
        var counts=Field(answer,"usage");
        int? input=Count(counts,"prompt_tokens"),output=Count(counts,"completion_tokens");
        AiExecutionUsage.Record(input,output,null);
        if (input.HasValue && output.HasValue) usage?.Invoke(input.Value,output.Value);
        if (Field(Field(answer,"timings"),"load_ms") is { ValueKind:JsonValueKind.Number } time &&
            time.TryGetDouble(out var ms) && ms is >=0 and <=180000) startupMs?.Invoke(ms);
        else if (active.LoadMs>0) startupMs?.Invoke(active.LoadMs);
        if (active.Entry.Folder!=null) ScheduleRelease(client,active.Entry,keepWarmSeconds);
        var choices=Field(answer,"choices");
        if (Text(answer,"model")!=alias || choices.ValueKind!=JsonValueKind.Array || choices.GetArrayLength()!=1 ||
            Text(choices[0],"finish_reason")!="stop" || Text(Field(choices[0],"message"),"role")!="assistant" ||
            Text(Field(choices[0],"message"),"content") is not {Length:>0 and <=65536} result ||
            Field(answer,"error").ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)) return null;
        return result;
    }

    private static readonly Dictionary<string,CancellationTokenSource> Releases=new(StringComparer.Ordinal);

    private static void CancelRelease(string alias)
    {
        lock (Releases)
            if (Releases.Remove(alias,out var previous)) previous.Cancel();
    }

    private static void ScheduleRelease(HttpClient client,Entry entry,int? seconds)
    {
        if (!Endpoints.TryGetValue(client,out var endpoint)) return;
        lock (Releases)
        {
            if (Releases.Remove(entry.Alias,out var previous)) previous.Cancel();
            if (seconds is not (>=0 and <=300)) return;
            var cancel=Releases[entry.Alias]=new();
            AiExecutionUsage.RecordRetention(seconds.Value);
            using (ExecutionContext.SuppressFlow())
                _=Task.Run(()=>ReleaseAsync(endpoint,entry.Alias,seconds.Value,cancel));
        }
    }

    private static async Task ReleaseAsync(Endpoint endpoint,string alias,int seconds,CancellationTokenSource cancel)
    {
        try
        {
            // The router also enforces its own idle limit if this host exits.
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1,seconds)),cancel.Token);
            cancel.CancelAfter(TimeSpan.FromSeconds(5));
            using var client=new HttpClient(new SocketsHttpHandler { AllowAutoRedirect=false,UseProxy=false,UseCookies=false })
                {BaseAddress=Address};
            Endpoints.Add(client,endpoint);
            await Changes.WaitAsync(cancel.Token);
            try
            {
                using var gate=TrySwitch(client);
                if (gate==null) return;
                var model=Resolve(client,await ListAsync(client,cancel.Token),alias);
                await ReleaseIdleAsync(client,model,cancel.Token);
            }
            finally { Changes.Release(); }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or
            InvalidDataException or OperationCanceledException or JsonException or UnauthorizedAccessException) { }
        finally
        {
            lock (Releases)
            {
                if (Releases.GetValueOrDefault(alias)==cancel) Releases.Remove(alias);
                cancel.Dispose();
            }
        }
    }
}
