using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LlamaCppReaderChecks
{
    private const string Alias = "harbour-35b";

    private sealed class Hosted : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Unexpected paid request.");
    }

    private sealed class Server : HttpMessageHandler, IHttpClientFactory
    {
        public string Owner { get; set; } = "llamacpp";
        public string Model { get; set; } = Alias;
        public string Answer { get; set; } = """{"passage":"A light flashes."}""";
        public string Stop { get; set; } = "stop";
        public string Padding { get; set; } = "";
        public Action? OnPost { get; set; }
        public int Probes { get; private set; }
        public List<JsonElement> Requests { get; } = [];
        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new("http://127.0.0.1:18180/") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Check.That(request.RequestUri!.GetLeftPart(UriPartial.Authority) == "http://127.0.0.1:18180" &&
                request.Headers.Authorization == null, "Local model request left its configured endpoint or used credentials.");
            if (request.Method == HttpMethod.Get && request.RequestUri.AbsolutePath == "/v1/models")
            {
                Probes++;
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                {
                    data = new[] { new { id = Model, owned_by = Owner, meta = new { size = 1234, digest = "sample" } } }
                }) };
            }
            Check.That(request.Method == HttpMethod.Post && request.RequestUri.AbsolutePath == "/v1/chat/completions",
                "Unexpected llama-server operation.");
            Requests.Add(await request.Content!.ReadFromJsonAsync<JsonElement>(token));
            OnPost?.Invoke();
            token.ThrowIfCancellationRequested();
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
            {
                model = Model, padding = Padding,
                choices = new[] { new { finish_reason = Stop, message = new { role = "assistant", content = Answer } } }
            }) };
        }
    }

    private static ServiceProvider Services(Server server, bool standalone = false,
        bool development = true, bool studio = false)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Numa:Ai:LocalModels:Enabled"] = "true",
            ["Numa:Ai:LocalModels:Reader"] = Alias,
            ["Numa:Ai:LocalInterpretation:Model"] = Alias,
            ["Numa:Ai:LocalModels:LlamaCpp:Enabled"] = standalone.ToString(),
            ["Numa:Ai:LocalModels:LlamaCpp:Port"] = "8123"
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IHostEnvironment>(new LinkedProfileAuthorChecks.Host(Environment.CurrentDirectory)
            { EnvironmentName = development ? Environments.Development : Environments.Production });
        if (studio) services.AddStudioBookProcessing();
        else services.AddPersonalBookProcessing();
        services.AddRoutedStoryWriter(config, development, studio);
        services.AddSingleton<IHttpClientFactory>(server);
        return services.BuildServiceProvider();
    }

    internal static async Task RunAsync()
    {
        using var server = new Server();
        await using var production = Services(server, development: false);
        await using var editor = Services(server, studio: true);
        Check.That(production.GetService<IInferenceCapacity>() == null && editor.GetService<IInferenceCapacity>() == null,
            "The reader's pool must not replace the editor or hosted gateway.");
        Check.Throws<InvalidOperationException>(() => Services(server, standalone: true),
            "An old standalone port setting bypassed the bundled router.");
        await using var services = Services(server);
        var local = services.GetRequiredService<LlamaTextClient>();
        Check.That(ReferenceEquals(services.GetRequiredService<IInferenceCapacity>(),local) && local.LocalSlots is >=1 and <=8 &&
            server.Probes==0, "Reading capacity must come from the verified preset, without issuing an inference.");
        IStoryProvider writer = new LlamaWritingProvider(local, new Hosted(), false, null);
        Task<JsonElement?> Write(CancellationToken token = default) => writer.AskStoryAsync(StoryTask.Prose,
            "Describe the observation.", new { approvedOutcome = "A light flashes.", result = "observed" }, 4000, token);
        Check.That(local.Model(LocalTextTask.Reader) == Alias && await local.ReaderAvailableAsync(default) &&
            server.Probes == 1 && server.Requests.Count == 0, "Checking availability sent story data.");
        server.Model = "another-model";
        Check.That(await Write() == null && server.Requests.Count == 0, "Sent prose to the wrong model.");
        server.Model = Alias;
        server.Owner = "other";
        Check.That(!await local.ReaderAvailableAsync(default) && await Write() == null && server.Requests.Count == 0,
            "Accepted an unverified OpenAI-compatible endpoint.");
        server.Owner = "llamacpp";
        var probes = server.Probes;
        Check.That(await local.AskAsync(LocalTextTask.Reader, "Write.", new string('x', 16384), 80, default) == null &&
            probes == server.Probes, "An oversized passage reached the server.");
        Check.That(await Write() is { } reply && reply.GetProperty("passage").GetString() == "A light flashes.",
            "A complete, structured reader response was lost.");
        var payload = server.Requests.Single();
        Check.That(payload.GetProperty("model").GetString() == Alias && !payload.GetProperty("stream").GetBoolean() &&
            payload.GetProperty("max_tokens").GetInt32() == 768 &&
            !payload.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean() &&
            payload.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema")
                .GetProperty("properties").TryGetProperty("passage", out _), "Missing reader limits or writing schema.");
        server.Stop = "length";
        Check.That(await Write() == null, "Accepted a truncated local response.");
        server.Stop = "stop";
        server.Answer = """{"passage":"first","passage":"second"}""";
        Check.That(await Write() == null, "Accepted duplicate local fields.");
        server.Answer = """{"passage":"A light flashes."}""";
        server.Padding = new string('x', 129 * 1024);
        Check.That(await Write() == null, "Accepted an oversized response.");
        server.Padding = "";

        var interpreter = services.GetRequiredService<ILocalActionInterpreter>();
        Task<int?> Suggest() => interpreter.SuggestAsync("signal the boat", "A light flashes.", ["Wait", "Wave a lamp"]);
        server.Answer = """{"action":"choice-2"}""";
        Check.That(await Suggest() == 1 && server.Requests[^1].GetProperty("max_tokens").GetInt32() == 48,
            "Local action matching did not use the bounded reader route.");
        server.Answer = """{"action":"choice-3"}""";
        Check.That(await Suggest() == null, "An unavailable action was suggested.");
        server.Answer = """{"action":"choice-2","extra":true}""";
        Check.That(await Suggest() == null, "An invalid action response bypassed validation.");
        using var cancellation = new CancellationTokenSource();
        server.OnPost = cancellation.Cancel;
        await Check.ThrowsAsync<OperationCanceledException>(() => Write(cancellation.Token), "Reader cancellation was swallowed.");
        probes = server.Probes;
        var config = services.GetRequiredService<IConfiguration>();
        config[LlamaTextClient.Section + "Enabled"] = "false";
        Check.That(!writer.Enabled && !await local.ReaderAvailableAsync(default) &&
            server.Probes == probes, "Revoking local permission left the server available.");
        config[LlamaTextClient.Section + "Enabled"] = "true";
        config["Numa:Ai:Enabled"] = "false";
        Check.That(!writer.Enabled && !interpreter.Enabled && await Write() == null && await Suggest() == null &&
            server.Probes == probes, "Disabled local AI still sent a request.");
    }
}
