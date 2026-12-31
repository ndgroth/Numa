using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class ExchangeReaderChecks
{
    private const string Opening = "Je te fais confiance pour le trajet.";
    private const string Reply = "Y yo confío en ti. Muchas gracias.";
    private const string First = """{"trait":"trust","value":79,"confidence":87,"evidence":"Je te fais confiance","isReply":false}""";
    private const string Second = """{"trait":"trust","value":62,"confidence":93,"evidence":"yo confío en ti","isReply":true}""";

    private sealed class Model : HttpMessageHandler, IHttpClientFactory
    {
        internal Uri Address = new("http://127.0.0.1:18180/");
        internal string Output = """{"scores":[]}""";
        internal string Reason = "stop";
        internal int Calls;
        internal JsonElement Request;
        internal Uri? Endpoint;
        internal TaskCompletionSource? Block;
        internal bool Unavailable;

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
            if (Block != null)
            {
                Block.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            if (Unavailable) return new(HttpStatusCode.ServiceUnavailable);
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(LlamaFixture.Completion("reader-small", Output, Reason, new { completion_tokens = 45 }))
            };
        }
    }

    internal static async Task RunAsync()
    {
        using var model = new Model();
        LlamaExchangeReader Reader(string key = "Model", string value = "reader-small")
        {
            var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["Numa:Ai:LocalProfiles:" + key] = value }).Build();
            return new(model, settings, new LlamaProfileReader(model, settings));
        }
        var local = Reader();
        Check.That(await Reader("ExchangeAnalysis", "false").ReadAsync(Opening, Reply, default) == null &&
            await Reader("Enabled", "false").ReadAsync(Opening, Reply, default) == null &&
            await Reader("Model", "anything:cloud").ReadAsync(Opening, Reply, default) == null &&
            await local.ReadAsync(new string('x', 601), Reply, default) == null && model.Calls == 0,
            "Exchange analysis respects the local profile settings and input size before contacting the model.");
        model.Address = new("https://remote.invalid/");
        Check.That(await local.ReadAsync(Opening, Reply, default) == null && model.Calls == 0,
            "The two lines cannot be sent off the local machine.");
        model.Address = new("http://127.0.0.1:18180/");
        Check.That(await local.ReadAsync("Could you help?", "Sorry, I can’t.", default) is { Count: 0 },
            "A model abstention is a valid observation without a rating for refusal.");
        static string Scores(string items) => "{\"scores\":[" + items + "]}";
        model.Output = Scores(First + "," + Second);
        var result = await local.ReadAsync(Opening, Reply, default);
        var request = model.Request;
        var prompt = JsonSerializer.Deserialize<JsonElement>(request.GetProperty("messages")[1].GetProperty("content").GetString()!);
        var instruction = request.GetProperty("messages")[0].GetProperty("content").GetString()!;
        var schema = request.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema").GetProperty("properties").GetProperty("scores");
        Check.That(result is [{ Trait: "trust", Value: 79, Confidence: 87, IsReply: false },
                { Trait: "trust", Value: 62, Evidence: "yo confío en ti", IsReply: true }] &&
            model.Endpoint?.AbsoluteUri == "http://127.0.0.1:18180/v1/chat/completions" &&
            request.GetProperty("model").GetString() == "reader-small" && !request.GetProperty("stream").GetBoolean() &&
            prompt.EnumerateObject().Count() == 2 && prompt.GetProperty("opening").GetString() == Opening &&
            prompt.GetProperty("reply").GetString() == Reply && schema.GetProperty("maxItems").GetInt32() == 4 &&
            ProfileCharacteristic.Defaults.All(t => instruction.Contains(
                $"{t.Key} | {(t.Directed ? "directed" : "personal")} | {(t.RequiresExplicitEvidence ? "explicit" : "excerpt")} | {t.Description}")) &&
            schema.GetProperty("items").GetProperty("properties").GetProperty("trait").GetProperty("enum")
                .EnumerateArray().Select(p => p.GetString()).SequenceEqual(ProfileTimeline.ObservableTraits),
            "One local request can cite an exact phrase in each language and keep each speaker’s estimate separate.");

        model.Output = Scores(First);
        Check.That(await local.ReadAsync(Opening, "", default) is [{ Value: 79, IsReply: false }],
            "A listener can receive a meaningful line and choose to stay silent.");
        model.Output = Scores(Second);
        Check.That(await local.ReadAsync(Opening, "", default) == null,
            "A missing answer cannot supply evidence about a listener.");
        const string challenge = "Why should I follow your instructions?";
        model.Output = Scores("""{"isReply":false,"trait":"disregard","evidence":"Why should I follow your instructions?","value":85,"confidence":90}""");
        Check.That(await local.ReadAsync(challenge, "", default) is [],
            "A standalone challenge is not evidence of disregard, even if a model assigns high confidence.");
        const string self = "I consider myself a patient person.";
        model.Output = Scores("""{"isReply":false,"trait":"patience","speakerView":"self","evidence":"I consider myself a patient person.","value":77,"confidence":95}""");
        Check.That(await local.ReadAsync(self, "", default) is [{ SpeakerView: "self", Value: 77 }] &&
            await local.ReadAsync("Earlier I said, " + self, "", default) == null,
            "The local model must ground a self-assessment in the speaker's full line.");
        const string personal = "Me duele mucho la rodilla.";
        model.Output = Scores("""{"isReply":true,"trait":"pain","evidence":"Me duele mucho la rodilla.","value":83,"confidence":97}""");
        Check.That(await local.ReadAsync("¿Cómo estás?", personal, default) is [{ Trait: "pain", Value: 83 }] &&
            await local.ReadAsync("¿Cómo estás?", "Nunca dije eso. " + personal, default) == null,
            "A sensitive expression requires the whole speaker line. An isolated phrase cannot stand for a self-report.");

        foreach (var invalid in new[]
        {
            "not JSON", """{"scores":[],"scores":[]}""", """{"scores":[],"secret":true}""", Scores("null"),
            Scores(First + "," + First), Scores(First.Replace("false", "true")),
            Scores(Second.Replace("yo confío", "yo confio")), Scores(Second.Replace("trust", "private")),
            Scores(Second.Replace("62", "101")), Scores(Second.Replace("93", "0")),
            Scores(Second.Replace(",\"isReply\":true", "")), Scores(First + "," + Second.Replace("62", "6.2")),
            Scores(string.Join(',', Enumerable.Repeat(First, 5))), new string('x', 33 * 1024)
        })
        {
            model.Output = invalid;
            Check.That(await local.ReadAsync(Opening, Reply, default) == null,
                "Reject the whole batch for a malformed, misattributed, repeated or unsupported observation.");
        }
        model.Output = Scores(Second);
        model.Reason = "length";
        Check.That(await local.ReadAsync(Opening, Reply, default) == null, "A truncated answer cannot supply observations.");
        model.Reason = "stop";
        model.Unavailable = true;
        Check.That(await local.ReadAsync(Opening, Reply, default) == null, "An offline model does not affect the turn.");
        model.Unavailable = false;
        model.Block = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();
        var pending = local.ReadAsync(Opening, Reply, stop.Token);
        await model.Block.Task.WaitAsync(TimeSpan.FromSeconds(2));
        int calls = model.Calls;
        Check.That(await local.ReadAsync(Opening, Reply, default) == null && model.Calls == calls,
            "A busy local reader neither queues work nor starts a second request.");
        stop.Cancel();
        await Check.ThrowsAsync<OperationCanceledException>(() => pending, "Caller cancellation propagates.");
        model.Block = null;
        Check.That(await local.ReadAsync(Opening, Reply, default) is { Count: 1 }, "Cancellation releases the model slot.");
        Console.WriteLine("Passed local exchange scope, directional evidence, limits, rejection and cancellation checks.");
    }
}
