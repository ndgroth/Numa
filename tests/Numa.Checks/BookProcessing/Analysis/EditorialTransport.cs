using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Numa.Web.Services;

namespace Numa.Checks;

// Both books share the same directory. The lock covers the entire lifetime of
// the trial, including the read of previous charges and any provider retries.
internal sealed class EditorialTransport : DelegatingHandler
{
    private const int MaxBytes = 128 * 1024;
    private const int MaxCalls = 240;
    private readonly decimal ceiling;
    private readonly FileStream lease;
    private readonly string path;
    private readonly SemaphoreSlim serial = new(1,1);
    private Receipt[] receipts = [];
    internal decimal Committed => Volatile.Read(ref receipts).Sum(r => r.Cost ?? r.Hold);
    internal int Calls => Volatile.Read(ref receipts).Length;

    private sealed record Receipt(string Model,int Bytes,int Tokens,decimal? Cost,int? Input,int? Output)
    {
        // Budget one input token per wire byte plus chat framing and the entire
        // completion allowance. Recompute the reservation on every restart.
        [JsonIgnore] internal decimal Hold => (Bytes + 4096 + 5 * Tokens) * Rate(Model) / 1_000_000m;
        internal bool Valid() => Bytes is > 0 and <= MaxBytes && Tokens is > 0 and <= 4096 &&
            (Cost == null ? Input == null && Output == null :
                Cost >= 0 && Cost <= Hold && Input is > 0 && Input <= Bytes + 4096 &&
                Output is >= 0 && Output <= Tokens);
    }

    private static int Rate(string model) => model switch
    {
        "openai/gpt-6.1-terra" => 1,
        "openai/gpt-6.2-sol" => 2,
        _ => throw new InvalidDataException("This model is outside the editorial trial.")
    };

    private sealed record Ledger(int Version,Receipt[] Receipts);
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true
    };

    internal EditorialTransport(string folder,decimal ceiling)
        : this(folder,ceiling,new HttpClientHandler { UseProxy=false, AllowAutoRedirect=false, UseCookies=false }) { }

    internal EditorialTransport(string folder,decimal ceiling,HttpMessageHandler inner) : base(inner)
    {
        if (ceiling is <= 0 or > 1m) throw new InvalidDataException("The shared trial limit is at most US$1.");
        this.ceiling = ceiling;
        var root = Directory.CreateDirectory(folder).FullName;
        path = Path.Combine(root,"editorial-usage.json");
        var marker = Path.Combine(root,"editorial.lock");
        bool fresh = !File.Exists(marker);
        lease = new FileStream(marker,fresh ? FileMode.CreateNew : FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        try
        {
            if (fresh)
            {
                if (File.Exists(path)) throw new InvalidDataException("The editorial ledger lost its lock file.");
                Save([],false);
            }
            else
            {
                using var file = File.OpenRead(path);
                if (file.Length is <= 0 or > MaxBytes ||
                    JsonSerializer.Deserialize<Ledger>(file,Options) is not { Version:1,Receipts.Length:<= MaxCalls } data ||
                    data.Receipts.Any(r => r == null || !r.Valid()) ||
                    data.Receipts.SkipLast(1).Any(r => r.Cost == null))
                    throw new InvalidDataException("The editorial ledger is incomplete.");
                receipts = data.Receipts;
                if (Committed > ceiling) throw new InvalidDataException("Existing charges exceed this trial limit.");
            }
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    // Replace the entire small ledger atomically. No message text, addresses,
    // credentials or provider replies belong in this file.
    private void Save(Receipt[] next,bool replace=true)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                JsonSerializer.Serialize(stream,new Ledger(1,next),Options);
                stream.Flush(flushToDisk:true);
            }
            // A Windows scanner can briefly hold the flushed temporary
            // file. Retry only this rename. Never replay a model request.
            for (int attempt=0;;attempt++)
            {
                try { File.Move(temp,path,overwrite:replace); break; }
                catch (IOException error) when (attempt < 5 && (error.HResult & 0xffff) is 32 or 33)
                {
                    Thread.Sleep(20 << attempt);
                }
            }
            Volatile.Write(ref receipts,next);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static async Task<Receipt> PrepareAsync(HttpRequestMessage request,CancellationToken token)
    {
        if (request.Method != HttpMethod.Post || request.RequestUri?.AbsoluteUri != OpenRouterClient.DefaultEndpoint ||
            request.Headers.Host != null || request.Content == null)
            throw new InvalidDataException("Only the editorial chat endpoint is allowed.");
        await request.Content.LoadIntoBufferAsync(MaxBytes,token);
        var body = JsonSerializer.Deserialize<JsonObject>(await request.Content.ReadAsByteArrayAsync(token),Options);
        if (body == null || body.Any(p => p.Key is not ("model" or "messages" or "max_tokens" or
                "provider" or "response_format" or "reasoning")) ||
            body["model"] is not JsonValue id || !id.TryGetValue<string>(out var model) ||
            body["max_tokens"] is not JsonValue limit || !limit.TryGetValue<int>(out int tokens) ||
            tokens is < 1 or > 4096 || body["messages"] is not JsonArray { Count: > 0 and <= 2 } messages ||
            messages.Any(m => m is not JsonObject { Count:2 } row ||
                row["role"] is not JsonValue role || !role.TryGetValue<string>(out var actor) ||
                actor is not ("system" or "user") || row["content"]?.GetValueKind() != JsonValueKind.String))
            throw new InvalidDataException("The editorial trial accepts bounded text requests only.");
        int price = Rate(model);
        body["provider"] = JsonSerializer.SerializeToNode(new
        {
            max_price=new { prompt=price,completion=5*price,request=0 },
            allow_fallbacks=false,require_parameters=true
        });
        var encoded = JsonSerializer.SerializeToUtf8Bytes(body,Options);
        if (encoded.Length > MaxBytes) throw new InvalidDataException("The editorial request is too large.");
        request.Content.Dispose();
        request.Content = new ByteArrayContent(encoded);
        request.Content.Headers.ContentType = new("application/json");
        return new(model,encoded.Length,tokens,null,null,null);
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request,CancellationToken cancellationToken) =>
        throw new NotSupportedException("Use the metered asynchronous trial.");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        await serial.WaitAsync(token);
        try
        {
            if (receipts.LastOrDefault() is { Cost:null })
                throw new InvalidDataException("An earlier editorial charge is uncertain. Its reservation is still held.");
            var held = await PrepareAsync(request,token);
            if (Calls >= MaxCalls || Committed + held.Hold > ceiling)
                throw new InvalidDataException("The shared editorial budget cannot cover another request.");
            token.ThrowIfCancellationRequested();
            Save([..receipts,held]);
            var response = await base.SendAsync(request,token);
            try
            {
                if (!response.IsSuccessStatusCode)
                    throw new InvalidDataException($"Editorial provider returned HTTP {(int)response.StatusCode}. Reservation retained.");
                await response.Content.LoadIntoBufferAsync(MaxBytes,token);
                using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token),
                    new JsonDocumentOptions { AllowDuplicateProperties=false });
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("model",out var model) ||
                    model.GetString() != held.Model || !root.TryGetProperty("usage",out var usage) ||
                    usage.ValueKind != JsonValueKind.Object || !usage.TryGetProperty("cost",out var price) ||
                    !price.TryGetDecimal(out var cost) || !usage.TryGetProperty("prompt_tokens",out var prompt) ||
                    !prompt.TryGetInt32(out int input) || !usage.TryGetProperty("completion_tokens",out var completion) ||
                    !completion.TryGetInt32(out int output))
                    throw new InvalidDataException("Provider usage was not confirmed. Reservation retained.");
                var actual = held with { Cost=cost,Input=input,Output=output };
                if (!actual.Valid()) throw new InvalidDataException("Unexpected editorial usage. Reservation retained.");
                Save([..receipts.SkipLast(1),actual]);
                return response;
            }
            catch { response.Dispose(); throw; }
        }
        finally { serial.Release(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lease.Dispose();
            serial.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal static class EditorialTransportChecks
{
    private const string Writer = "openai/gpt-6.1-terra", Critic = "openai/gpt-6.2-sol";
    private const string Private = "This trial passage must remain private.";
    private static object Envelope(string model=Writer,int tokens=4096) => new
    {
        model,max_tokens=tokens,messages=new[] { new { role="system",content="Read." },new { role="user",content=Private } },
        provider=new { allow_fallbacks=true }
    };

    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("numa-editorial-ledger-");
        try
        {
            var folder = root.CreateSubdirectory("both-books").FullName;
            var ledger = Path.Combine(folder,"editorial-usage.json");
            var provider = new Fake(ledger);
            Check.Throws<InvalidDataException>(() => new EditorialTransport(folder,1.01m,new Fake(ledger)).Dispose(),
                "The two books cannot reserve more than the authorized total.");
            using (var transport = new EditorialTransport(folder,1m,provider))
            using (var client = new HttpClient(transport,false))
            {
                Check.Throws<IOException>(() => new EditorialTransport(folder,1m,new Fake(ledger)).Dispose(),
                    "A second process cannot spend from an active trial.");
                var invalid = new object[]
                {
                    Envelope("other"),Envelope(tokens:4097),Envelope(tokens:0),
                    new { model=Writer,max_tokens=1,messages=new[]{new {role="user",content=new[]{new {type="image_url"}}}} },
                    new { model=Writer,max_tokens=1,messages=new[]{new {role="user",content=Private}},models=new[]{Critic} }
                };
                foreach (var request in invalid)
                    await Check.ThrowsAsync<InvalidDataException>(() => client.PostAsJsonAsync(OpenRouterClient.DefaultEndpoint,request),
                        "Unexpected models, token limits, media and fallback routes fail before reservation.");
                await Check.ThrowsAsync<InvalidDataException>(() => client.GetAsync(OpenRouterClient.DefaultEndpoint),
                    "No unmetered GET is allowed.");
                await Check.ThrowsAsync<InvalidDataException>(() => client.PostAsJsonAsync("https://example.invalid/",Envelope()),
                    "No alternative destination is allowed.");
                Check.That(provider.Calls == 0 && transport.Calls == 0 && transport.Committed == 0,"Invalid work is never sent.");
                var both = await Task.WhenAll(client.PostAsJsonAsync(OpenRouterClient.DefaultEndpoint,Envelope()),
                    client.PostAsJsonAsync(OpenRouterClient.DefaultEndpoint,Envelope(Critic)));
                foreach (var response in both) response.Dispose();
                Check.That(provider.Calls == 2 && transport.Calls == 2 && transport.Committed == .0009m &&
                    !File.ReadAllText(ledger).Contains(Private,StringComparison.Ordinal),
                    "Actual bills for both models replace the durable reservations without source text.");
            }
            using (var reopened = new EditorialTransport(folder,.005m,new Fake(ledger)))
            using (var client = new HttpClient(reopened,false))
            {
                await Check.ThrowsAsync<InvalidDataException>(() => client.PostAsJsonAsync(OpenRouterClient.DefaultEndpoint,Envelope()),
                    "A restart cannot authorize work beyond the available balance.");
                Check.That(reopened.Calls == 2 && reopened.Committed == .0009m,"Prior charges survive a restart.");
            }

            foreach (var failure in new[] { "transport","usage","price","model","status","tokens" })
            {
                var subfolder = root.CreateSubdirectory(failure).FullName;
                var path = Path.Combine(subfolder,"editorial-usage.json");
                decimal held;
                using (var handler = new EditorialTransport(subfolder,1m,new Fake(path,failure)))
                using (var client = new HttpClient(handler,false))
                {
                    Task Post() => client.PostAsJsonAsync(OpenRouterClient.DefaultEndpoint,Envelope());
                    if (failure == "transport") await Check.ThrowsAsync<HttpRequestException>(Post,"No unbilled retry.");
                    else await Check.ThrowsAsync<InvalidDataException>(Post,"Invalid usage is never counted as a zero cost.");
                    held = handler.Committed;
                    Check.That(held > .02m && handler.Calls == 1,"A request with an uncertain result remains reserved.");
                }
                using var restored = new EditorialTransport(subfolder,1m,new Fake(path));
                using var retry = new HttpClient(restored,false);
                await Check.ThrowsAsync<InvalidDataException>(() => retry.PostAsJsonAsync(OpenRouterClient.DefaultEndpoint,Envelope()),
                    "An uncertain result blocks further requests even after restart.");
                Check.That(restored.Committed == held && restored.Calls == 1,"Restart cannot free an uncertain charge.");
            }
            File.Delete(ledger);
            Check.Throws<FileNotFoundException>(() => new EditorialTransport(folder,1m,new Fake(ledger)).Dispose(),
                "A missing ledger cannot reset a previous budget.");
        }
        finally { root.Delete(true); }
        Console.WriteLine("Passed shared editorial budget, model restrictions, durable settlement and uncertain charges.");
    }

    private sealed class Fake(string path,string? failure=null) : HttpMessageHandler
    {
        private int active;
        internal int Calls { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            Check.That(Interlocked.Increment(ref active) == 1,"All hosted requests must be serialized.");
            Calls++;
            await Task.Yield();
            using var ledger = JsonDocument.Parse(await File.ReadAllTextAsync(path,cancel));
            var entries = ledger.RootElement.GetProperty("receipts");
            Check.That(entries[entries.GetArrayLength()-1].GetProperty("cost").ValueKind == JsonValueKind.Null,
                "The reservation is on disk before dispatch.");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(cancel));
            var model = body.RootElement.GetProperty("model").GetString();
            var provider = body.RootElement.GetProperty("provider");
            var rates = provider.GetProperty("max_price");
            int unit = model == Writer ? 1 : 2;
            Check.That(!provider.GetProperty("allow_fallbacks").GetBoolean() && provider.GetProperty("require_parameters").GetBoolean() &&
                rates.GetProperty("prompt").GetInt32() == unit && rates.GetProperty("completion").GetInt32() == unit*5 &&
                rates.GetProperty("request").GetInt32() == 0,"The wire request enforces prices and forbids fallback.");
            Interlocked.Decrement(ref active);
            if (failure == "transport") throw new HttpRequestException("Simulated outage.");
            var status = failure == "status" ? System.Net.HttpStatusCode.BadGateway : System.Net.HttpStatusCode.OK;
            return new HttpResponseMessage(status)
            {
                Content = JsonContent.Create(new
                {
                    model=failure == "model" ? "substitute" : model,
                    usage=failure == "usage" ? null : new { cost=failure == "price" ? 1m : .0003m * unit,
                        prompt_tokens=100, completion_tokens=failure == "tokens" ? 5000 : 40 }
                })
            };
        }
    }
}
