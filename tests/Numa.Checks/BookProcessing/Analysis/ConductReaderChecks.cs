using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class ConductReaderChecks
{
    private const string Rescue = "Mira pulled Finn out of the way of the falling mast and shielded his head with both arms.";
    private const string Private = "A Mira le dolía intensamente la rodilla.";

    private sealed class Model : HttpMessageHandler, IHttpClientFactory
    {
        internal Uri Address = new("http://127.0.0.1:18180/");
        internal string Output = """{"scores":[]}""";
        internal JsonElement Request;
        internal Uri? Endpoint;
        internal int Calls;
        internal TaskCompletionSource? Hold;

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = Address };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == "/v1/models")
                return new() { Content = JsonContent.Create(LlamaFixture.Catalog("reader-small")) };
            Check.That(request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/v1/chat/completions",
                "The local model receives only a chat request after model discovery.");
            Calls++;
            Endpoint = request.RequestUri;
            Request = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            if (Hold != null)
            {
                Hold.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(LlamaFixture.Completion("reader-small", Output))
            };
        }

        internal IEnumerable<string> Keys => Request.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema").GetProperty("properties").GetProperty("scores")
            .GetProperty("items").GetProperty("properties").GetProperty("trait").GetProperty("enum")
            .EnumerateArray().Select(k => k.GetString()!);
    }

    internal static async Task RunAsync()
    {
        using var model = new Model();
        var rescue = new ConductSample("Mira", "Finn", Rescue, true);
        var pain = new ConductSample("Mira", null, Private, false);
        LlamaConductReader Reader(string setting = "Model", string value = "reader-small")
        {
            var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["Numa:Ai:LocalProfiles:" + setting] = value }).Build();
            return new(model, settings, new LlamaProfileReader(model, settings));
        }
        var local = Reader();
        Check.That(await Reader("ExchangeAnalysis", "false").ReadAsync(rescue, default) == null &&
            await Reader("ConductAnalysis", "false").ReadAsync(rescue, default) == null &&
            await Reader("Enabled", "false").ReadAsync(rescue, default) == null &&
            await Reader("Model", "anything:cloud").ReadAsync(rescue, default) == null && model.Calls == 0,
            "The local profile and exchange switches gate analysis of committed conduct too.");
        model.Address = new("https://remote.invalid/");
        Check.That(await local.ReadAsync(rescue, default) == null && model.Calls == 0,
            "Only a loopback endpoint can receive a story outcome.");
        model.Address = new("http://127.0.0.1:18180/");
        Check.That(await local.ReadAsync(rescue with { Passage = "Mira declined Finn’s invitation." }, default)
            is { Count: 0 }, "A refusal by itself can leave all traits unrated.");

        static string Scores(params object[] scores) => JsonSerializer.Serialize(new { scores });
        var cue = new { performer = "Mira", trait = "protectiveness", line = 1, value = 86, confidence = 94 };
        model.Output = Scores(cue with { performer = "Finn" });
        Check.That(await local.ReadAsync(new("Finn", "Mira", Rescue, true), default) == null,
            "Naming the recipient as performer cannot reverse a rescue even with a real citation.");
        model.Output = Scores(cue);
        var result = await local.ReadAsync(rescue, default);
        var prompt = JsonSerializer.Deserialize<JsonElement>(model.Request.GetProperty("messages")[1].GetProperty("content").GetString()!);
        Check.That(result is [{ Trait: "protectiveness", Value: 86, Confidence: 94, Evidence: Rescue }] &&
            model.Endpoint?.AbsoluteUri == "http://127.0.0.1:18180/v1/chat/completions" &&
            model.Request.GetProperty("model").GetString() == "reader-small" && prompt.EnumerateObject().Count() == 4 &&
            prompt.GetProperty("actor").GetString() == "Mira" && prompt.GetProperty("target").GetString() == "Finn" &&
            prompt.GetProperty("public").GetBoolean() && prompt.GetProperty("passage").GetProperty("1").GetString() == Rescue &&
            model.Keys.SequenceEqual(ProfileCharacteristic.Defaults.Where(t => !t.RequiresExplicitEvidence).Select(t => t.Key)),
            "A witnessed action carries only the supplied identities and outcome, with no private-only traits offered.");

        foreach (var invalid in new[]
        {
            Scores(cue with { performer = "Finn" }), Scores(cue with { trait = "pain" }),
            Scores(cue with { line = 0 }), Scores(cue with { line = 2 }),
            Scores(cue with { value = 101 }), Scores(cue with { confidence = 0 }), Scores(cue, cue),
            Scores(cue, cue with { trait = "courage" }, cue with { trait = "kindness" }, cue with { trait = "loyalty" }),
            """{"scores":[],"scores":[]}""", """{"scores":[null]}""", "not JSON"
        })
        {
            model.Output = invalid;
            Check.That(await local.ReadAsync(rescue, default) == null,
                "Reject unsupported roles, missing targets, invented excerpts, invalid numbers and malformed responses.");
        }
        model.Output = Scores(cue with { trait = "pain" });
        Check.That(await local.ReadAsync(pain, default) is [{ Trait: "pain", Evidence: Private }] &&
            model.Keys.SequenceEqual(ProfileCharacteristic.Defaults.Where(t => !t.Directed).Select(t => t.Key)),
            "An actor’s own explicit experience can support personal traits in the original language.");
        model.Output = Scores(cue);
        Check.That(await local.ReadAsync(rescue with { Passage = "Mira watches.\n" + Rescue }, default) == null,
            "The named target must appear in the selected sentence.");
        model.Output = Scores(cue with { line = 2 });
        Check.That(await local.ReadAsync(rescue with { Passage = "Mira watches.\n" + Rescue }, default)
            is [{ Evidence: Rescue }], "A line number restores the exact credited words.");
        model.Output = Scores(cue);
        Check.That(await local.ReadAsync(rescue with { Public = false, Target = null }, default) == null,
            "A person named in a passage cannot create an unsupplied relationship.");

        var config = new ConfigurationBuilder().Build();
        var exchange = new LlamaExchangeReader(model, config, new LlamaProfileReader(model, config));
        model.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();
        var pending = local.ReadAsync(rescue, stop.Token);
        await model.Hold.Task.WaitAsync(TimeSpan.FromSeconds(2));
        int calls = model.Calls;
        Check.That(await exchange.ReadAsync("Help me?", "Of course.", default) == null && model.Calls == calls,
            "Conduct and dialogue share one non-queued local inference slot.");
        stop.Cancel();
        await Check.ThrowsAsync<OperationCanceledException>(() => pending, "Cancelling a conduct sample releases the slot.");
        model.Hold = null;
        Check.That(await local.ReadAsync(rescue, default) is { Count: 1 }, "A later sample can run after cancellation.");
        Console.WriteLine("Passed local conduct attribution, public evidence, private conditions and shared capacity checks.");
    }
}
