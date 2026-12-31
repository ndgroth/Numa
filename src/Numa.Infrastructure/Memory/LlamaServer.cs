using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

// The router is a single loopback trust boundary for Reader, Studio, tools
// and workers. A probe reads metadata only. Only an authorised inference
// or prewarm can load a model. No automatic replay of a submitted prompt.
public static partial class LlamaServer
{
    private sealed record Endpoint(string Models,string Runtime);
    private sealed record Entry(string Alias,string Digest,string State,JsonElement Metadata,
        string? Folder,string? Kind,string? Pooling,bool Failed,string? ReasoningFormat=null);
    private static readonly ConditionalWeakTable<HttpClient,Endpoint> Endpoints=new();
    private static readonly JsonDocumentOptions Strict=new() {AllowDuplicateProperties=false,MaxDepth=40};
    private static readonly Uri Address=new("http://127.0.0.1:18180/");
    private static readonly SemaphoreSlim Changes=new(1,1);

    private static Endpoint Paths(IConfiguration? config)
    {
        var path=NumaDataPaths.Root(AppContext.BaseDirectory,config);
        return new(Path.Combine(path,"local","Models"),Path.Combine(path,"local","llama.cpp"));
    }

    public static void Configure(HttpClient client,IConfiguration? config=null)
    {
        client.BaseAddress=Address;
        client.MaxResponseContentBufferSize=4*1024*1024;
        Endpoints.AddOrUpdate(client,Paths(config));
    }

    public static string Alias(string model)=>model.Trim() switch
    {
        "qwen3.5:9b"=>"qwen35-9b",
        "hf.co/HemmingwayAI/Astrea-R8-Chat-9B-GGUF:Q4_K_M"=>"astrea-r8-9b",
        "hf.co/unsloth/gemma-4-12b-it-GGUF:IQ4_XS"=>"gemma4-12b",
        "deepseek-r1:8b"=>"deepseek-r1-8b",
        "Cydonia:latest"=>"cydonia",
        "mistral-small3.1:latest"=>"mistral-small-31",
        "huihui_ai/mistral-small-abliterated:latest"=>"mistral-small-abliterated",
        var name when name.EndsWith(":latest",StringComparison.Ordinal)=>name[..^7],
        var name=>name
    };

    private static bool Valid(string? name)=>name is {Length:>0 and <=96} &&
        char.IsAsciiLetterOrDigit(name[0]) && !name.Contains("cloud",StringComparison.OrdinalIgnoreCase) &&
        name.All(c=>char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or ':' or '/');

    public static string? Model(IConfiguration config,string task,string? fallback)
    {
        try
        {
            var settings=Path.Combine(Paths(config).Runtime,"numa-models.json");
            if (File.Exists(settings))
            {
                if (new FileInfo(settings) is not {Length:>0 and <=32768,LinkTarget:null}) return null;
                using var doc=JsonDocument.Parse(File.ReadAllBytes(settings),Strict);
                var value=doc.RootElement;
                if (Number(value,"version")!=1) return null;
                if (Field(value,"tasks") is {ValueKind:JsonValueKind.Object} tasks &&
                    tasks.TryGetProperty(task,out var entry))
                    return entry.ValueKind==JsonValueKind.String && Valid(entry.GetString()) ? entry.GetString() : null;
            }
            return string.IsNullOrWhiteSpace(fallback) ? null : Alias(fallback);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { return null; }
    }

    private static JsonElement Field(JsonElement root,string key)=>
        root.ValueKind==JsonValueKind.Object && root.TryGetProperty(key,out var item) ? item : default;
    private static string? Text(JsonElement root,string key)=>Field(root,key) is {ValueKind:JsonValueKind.String} s
        ? s.GetString() : null;
    private static long? Number(JsonElement root,string key)=>Field(root,key) is {ValueKind:JsonValueKind.Number} n &&
        n.TryGetInt64(out long value) && value>=0 ? value : null;
    private static int? Count(JsonElement root,string key)=>Number(root,key) is {} n && n<=int.MaxValue ? (int)n : null;

    private static async Task<JsonElement> RequestAsync(HttpClient client,string path,object? body,CancellationToken token)
    {
        if (client.BaseAddress is not { UserInfo.Length:0,Query.Length:0,Fragment.Length:0 } address || address!=Address)
            throw new InvalidDataException("A local inference request requires the Numa router.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(client.Timeout);
        token=deadline.Token;
        using var request=new HttpRequestMessage(body==null ? HttpMethod.Get : HttpMethod.Post,path);
        if (Endpoints.TryGetValue(client,out var endpoint))
        {
            VerifyRouter(endpoint);
            var file=new FileInfo(Path.Combine(endpoint.Runtime,"numa-api.key"));
            if (!file.Exists || file.Length is <32 or >512 || file.LinkTarget!=null)
                throw new InvalidDataException("The private llama.cpp router is unavailable.");
            var key=(await File.ReadAllTextAsync(file.FullName,token)).Trim();
            if (key.Length is <32 or >256 || key.Any(c=>c<'!' || c>'~'))
                throw new InvalidDataException("Invalid local service key.");
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        }
        if (body!=null) request.Content=JsonContent.Create(body);
        using var reply=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
        reply.EnsureSuccessStatusCode();
        int max=path=="v1/embeddings" ? 4*1024*1024 : path is "v1/models" || path.StartsWith("props?",StringComparison.Ordinal)
            ? 1024*1024 : 128*1024;
        if (reply.Content.Headers.ContentLength>max) throw new InvalidDataException("Oversized local model response.");
        await reply.Content.LoadIntoBufferAsync(max,token);
        using var doc=JsonDocument.Parse(await reply.Content.ReadAsByteArrayAsync(token),Strict);
        return doc.RootElement.Clone();
    }

    private static Entry ReadEntry(HttpClient client,JsonElement value)
    {
        var alias=Text(value,"id");
        if (!Valid(alias) || Text(value,"owned_by")!="llamacpp") throw new InvalidDataException("Unverified local model.");
        var status=Field(value,"status");
        bool router=status.ValueKind==JsonValueKind.Object;
        var state=router ? Text(status,"value") : "loaded";
        var meta=Field(value,"meta");
        if (state is not ("loaded" or "unloaded" or "sleeping" or "loading" or "unloading") ||
            state=="loaded" && Number(meta,"size") is not >0) throw new InvalidDataException("Invalid local model status.");
        bool failed=Field(status,"failed").ValueKind==JsonValueKind.True;
        if (!Endpoints.TryGetValue(client,out var endpoint))
        {
            var digest=Text(meta,"digest");
            if (string.IsNullOrWhiteSpace(digest)) throw new InvalidDataException("Missing local model digest.");
            return new(alias!,digest,state,value,null,null,null,failed);
        }
        if (!router || Text(value,"source")!="preset" ||
            Field(status,"args") is not {ValueKind:JsonValueKind.Array} args)
            throw new InvalidDataException("Only local model presets are permitted.");
        var options=args.EnumerateArray().Select(s=>s.GetString()).ToArray();
        int slot=Array.IndexOf(options,"--model");
        if (slot<0 || slot+1>=options.Length || options[slot+1] is not {} path || !Path.IsPathFullyQualified(path) ||
            options.Count(t=>t=="--model")!=1 || !options.Contains("--offline"))
            throw new InvalidDataException("No offline GGUF found for this alias.");
        var file=new FileInfo(path);
        var dir=file.Directory;
        if (!file.Exists || file.LinkTarget!=null || dir==null || dir.LinkTarget!=null ||
            !string.Equals(dir.Parent?.FullName,endpoint.Models,OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("Model outside the local library.");
        var manifest=new FileInfo(Path.Combine(dir.FullName,"model.json"));
        if (!manifest.Exists || manifest.Length is <=0 or >65536 || manifest.LinkTarget!=null)
            throw new InvalidDataException("Missing model manifest.");
        using var doc=JsonDocument.Parse(File.ReadAllBytes(manifest.FullName),Strict);
        var model=doc.RootElement;
        if (Number(model,"version")!=1 || Text(model,"alias")!=alias || Text(model,"file")!=file.Name ||
            Text(model,"kind") is not ("chat" or "embedding") ||
            Field(model,"files") is not {ValueKind:JsonValueKind.Array} parts)
            throw new InvalidDataException("Model manifest did not match the served model.");

        var hashes=new List<string>();
        foreach (var part in parts.EnumerateArray())
        {
            var name=Text(part,"name");
            if (name==null || name!=Path.GetFileName(name) || name is "." or ".." || name.Contains(':'))
                throw new InvalidDataException("Invalid file name in local model manifest.");
            if (!name.EndsWith(".gguf",StringComparison.OrdinalIgnoreCase) || name.StartsWith("mmproj-",StringComparison.OrdinalIgnoreCase)) continue;
            var shard=new FileInfo(Path.Combine(dir.FullName,name));
            if (!shard.Exists || shard.LinkTarget!=null || shard.Length!=Number(part,"bytes") ||
                Text(part,"sha256") is not {Length:64} hash || !hash.All(char.IsAsciiHexDigit))
                throw new InvalidDataException("Missing or invalid GGUF shard.");
            hashes.Add(hash.ToLowerInvariant());
        }
        if (hashes.Count is <1 or >128 || !parts.EnumerateArray().Any(p=>Text(p,"name")==file.Name))
            throw new InvalidDataException("No model weights.");
        var fingerprint=hashes.Count==1 ? hashes[0] :
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
                Encoding.ASCII.GetBytes(string.Join(",",hashes.Order(StringComparer.Ordinal)))));
        var kind=Text(model,"kind");
        var pooling=Text(model,"pooling");
        int index=Array.IndexOf(options,"--pooling");
        if (kind=="embedding" && (pooling is not ("cls" or "mean" or "last") ||
            index<0 || index+1>=options.Length || options[index+1]!=pooling))
            throw new InvalidDataException("Embedding pooling changed. Refresh the router before indexing.");
        return new(alias!,fingerprint,state,value,dir.FullName,kind,pooling,failed,
            Text(model,"reasoningFormat")=="none" ? "none" : null);
    }

    private static async Task<JsonElement[]> ListAsync(HttpClient client,CancellationToken token)
    {
        var inventory=await RequestAsync(client,"v1/models",null,token);
        var data=Field(inventory,"data");
        if (data.ValueKind!=JsonValueKind.Array || data.GetArrayLength() is <1 or >512)
            throw new InvalidDataException("Invalid local model inventory.");
        return data.EnumerateArray().ToArray();
    }

    private static Entry Resolve(HttpClient client,JsonElement[] data,string model)
    {
        string alias=Alias(model);
        if (!Valid(alias) || data.Where(x=>Text(x,"id")==alias).ToArray() is not [var target])
            throw new InvalidDataException("Install one matching local model before using this task.");
        return ReadEntry(client,target);
    }

    private static void CheckDistinct(HttpClient client,Entry selected,JsonElement[] data,string? distinctFrom)
    {
        if (distinctFrom!=null && selected.Digest.Equals(Resolve(client,data,distinctFrom).Digest,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Independent review requires two different GGUF models.");
    }

    public static async Task<LocalEmbeddingModel> InstalledAsync(HttpClient client,string model,
        CancellationToken token=default,string? distinctFrom=null)
    {
        var list=await ListAsync(client,token);
        var selected=Resolve(client,list,model);
        CheckDistinct(client,selected,list,distinctFrom);
        return new(selected.Alias,selected.Digest) { Pooling=selected.Pooling };
    }
}
