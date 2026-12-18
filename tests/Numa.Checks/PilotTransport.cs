using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Web.Services;

namespace Numa.Checks;

// A single sequential run owns a new directory. Reserve before dispatch,
// including any retry made by the production client. Unknown usage stays held.
internal sealed class PilotTransport(string folder, decimal ceiling, bool longTrial=false) :
    DelegatingHandler(new HttpClientHandler { UseProxy=false,AllowAutoRedirect=false }), IHttpClientFactory
{
    internal const string Speech="google/gemini-2.5-flash-tts", Reasoning="openai/gpt-6.2-astra",
        Prose="anthropic/claude-opus-4.6";
    private const string Api="https://openrouter.ai/api/v1/";
    internal sealed record Receipt(string Model,string? Voice,long Milliseconds,decimal Held,
        decimal? Cost=null,int? Input=null,int? Output=null,string? Generation=null);
    public readonly List<Receipt> Receipts=[];
    public decimal Committed => Receipts.Sum(c=>c.Cost ?? c.Held);
    public HttpClient CreateClient(string name)=>new(this,disposeHandler:false) { Timeout=TimeSpan.FromSeconds(60) };
    private readonly SemaphoreSlim serial=new(1,1);
    protected override void Dispose(bool disposing)
    {
        if (disposing) serial.Dispose();
        base.Dispose(disposing);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
    {
        var address=request.RequestUri?.AbsoluteUri;
        if(request.Method==HttpMethod.Get && address==Api+"audio/speech/models/"+Speech)
            return await base.SendAsync(request,cancel);
        if (request.Method!=HttpMethod.Post || address is not (Api+"chat/completions" or Api+"audio/speech"))
            throw new InvalidDataException("Unexpected comparison route.");
        await serial.WaitAsync(cancel);
        try
        {
            var body=JsonNode.Parse(await request.Content!.ReadAsByteArrayAsync(cancel))!.AsObject();
            var model=body["model"]!.GetValue<string>();
            var speech=address==Api+"audio/speech";
            decimal hold;
            if (speech)
            {
                if(model!=Speech || body["input"]!.GetValue<string>().Length>120 || body.ToJsonString().Length>1400)
                    throw new InvalidDataException("Unexpected speech request.");
                // Upper bound of 32,768 audio tokens at $10/M plus input and margin.
                hold=.35m;
            }
            else
            {
                var (input,output)=model switch
                {
                    Reasoning=>(8,40), Prose=>(5,25), _=>throw new InvalidDataException("Unexpected text model.")
                };
                int tokens=body["max_tokens"]!.GetValue<int>();
                body["provider"]=JsonSerializer.SerializeToNode(new {max_price=new{prompt=input,completion=output,request=0},
                    allow_fallbacks=false,require_parameters=true});
                string json=body.ToJsonString();
                int bytes=Encoding.UTF8.GetByteCount(json);
                if (tokens is <1 or >1800 || bytes>32000) throw new InvalidDataException("Unexpected request size.");
                hold=((bytes+4096)*input+tokens*output)/1_000_000m;
                request.Content.Dispose();
                request.Content=new StringContent(json,Encoding.UTF8,"application/json");
            }
            if(longTrial && (speech || model!=Reasoning || ceiling>.79m))
                throw new InvalidDataException("This trial permits only bounded text decisions.");
            if (Receipts.Count>=(longTrial?230:120) || ceiling is <=0 or >1.61m || Committed+hold>ceiling)
                throw new InvalidDataException("Comparison stopped at the spending limit.");
            var file=Path.Combine(folder,$"usage-{Receipts.Count:D3}.json");
            var reserved=new Receipt(model,body["voice"]?.GetValue<string>(),0,hold);
            await using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                await JsonSerializer.SerializeAsync(stream,reserved,JsonSerializerOptions.Web,cancel);
            Receipts.Add(reserved);
            var clock=Stopwatch.StartNew();
            var response=await base.SendAsync(request,cancel);
            try
            {
                if(!response.IsSuccessStatusCode)
                    throw new InvalidDataException($"Provider returned HTTP {(int)response.StatusCode}. No retry.");
                await response.Content.LoadIntoBufferAsync(speech?4*1024*1024:128*1024,cancel);
                var elapsed=clock.ElapsedMilliseconds;
                Receipt actual;
                if (speech)
                {
                    var id=response.Headers.TryGetValues("X-Generation-Id",out var values) ? values.FirstOrDefault() : null;
                    decimal? price=id is {Length:>0 and <200}
                        ? await SpeechCostAsync(id,request.Headers.Authorization!,cancel) : null;
                    actual=reserved with { Cost=price,Milliseconds=elapsed,Generation=id };
                }
                else
                {
                    using var data=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel));
                    var root=data.RootElement;
                    if(root.GetProperty("model").GetString()!=model) throw new InvalidDataException("Model changed.");
                    var usage=root.GetProperty("usage");
                    actual=reserved with { Milliseconds=elapsed, Cost=usage.GetProperty("cost").GetDecimal(),
                        Input=usage.GetProperty("prompt_tokens").GetInt32(),Output=usage.GetProperty("completion_tokens").GetInt32() };
                }
                if(actual.Cost is <0 || actual.Cost>hold) throw new InvalidDataException("Unexpected usage.");
                Receipts[^1]=actual;
                await File.WriteAllTextAsync(file,JsonSerializer.Serialize(actual,JsonSerializerOptions.Web),CancellationToken.None);
                Console.WriteLine($"{Receipts.Count} {model} {elapsed}ms · billed or reserved USD {Committed:F6}");
                return response;
            }
            catch { response.Dispose(); throw; }
        }
        finally { serial.Release(); }
    }

    // Speech accounting can lag the audio response. Look up only existing
    // generation IDs and leave uncertain charges reserved, never replay a line.
    internal async Task LoadAsync(string key,CancellationToken cancel)
    {
        var paths=Directory.GetFiles(folder,"usage-*.json").Order(StringComparer.Ordinal).ToArray();
        if(paths.Length<1 || paths.Length>(longTrial?230:120)) throw new InvalidDataException("Invalid receipt count.");
        foreach(var (index,path) in paths.Index())
        {
            if(Path.GetFileName(path)!=$"usage-{index:D3}.json")throw new InvalidDataException("Incomplete receipts.");
            var receipt=JsonSerializer.Deserialize<Receipt>(await File.ReadAllTextAsync(path,cancel),JsonSerializerOptions.Web)!;
            if(receipt.Held is <=0 or >.35m || receipt.Cost is <0 || receipt.Cost>receipt.Held ||
                receipt.Model is not (Speech or Prose or Reasoning)) throw new InvalidDataException("Invalid usage receipt.");
            Receipts.Add(receipt);
        }
        if(Committed>ceiling) throw new InvalidDataException("Insufficient budget.");
        await ReconcileAsync(key,cancel);
    }

    internal async Task ReconcileAsync(string key,CancellationToken cancel)
    {
        for(int i=0;i<Receipts.Count;i++)
        {
            var r=Receipts[i];
            if(r is not {Model:Speech,Cost:null,Generation:{ Length:>0 and <200 } id})continue;
            var price=await SpeechCostAsync(id,new AuthenticationHeaderValue("Bearer",key),cancel);
            if(price is null)continue;
            if(price<0 || price>r.Held)throw new InvalidDataException("Unexpected voice price.");
            Receipts[i]=r with { Cost=price };
            var file=Path.Combine(folder,$"usage-{i:D3}.json");
            await File.WriteAllTextAsync(file,JsonSerializer.Serialize(Receipts[i],JsonSerializerOptions.Web),CancellationToken.None);
        }
    }

    private async Task<decimal?> SpeechCostAsync(string id,AuthenticationHeaderValue auth,CancellationToken cancel)
    {
        for(int i=0;i<4;i++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500*(i+1)),cancel);
            using var request=new HttpRequestMessage(HttpMethod.Get,Api+"generation?id="+Uri.EscapeDataString(id));
            request.Headers.Authorization=auth;
            using var response=await base.SendAsync(request,cancel);
            if(!response.IsSuccessStatusCode) continue;
            await response.Content.LoadIntoBufferAsync(65536,cancel);
            using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel));
            if(doc.RootElement.TryGetProperty("data",out var data) && data.ValueKind==JsonValueKind.Object &&
                data.TryGetProperty("id",out var returned) && returned.GetString()==id &&
                data.TryGetProperty("model",out var model) && model.GetString()==Speech &&
                data.TryGetProperty("total_cost",out var amount) && amount.ValueKind==JsonValueKind.Number &&
                amount.TryGetDecimal(out var cost)) return cost;
        }
        return null;
    }
}
