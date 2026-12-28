using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class LocalModelRoutingChecks
{
    private static readonly object Reply = new
    {
        context = new { heardRequest = "Is the ferry coming?", reportedSpeech = false },
        referenceReply = "The ferry is late."
    };
    private static readonly JsonElement Schema = WritingContract.Schema(StoryTask.Prose,
        JsonSerializer.SerializeToElement(Reply))!.Value;
    private const string Instruction = "Return the reference reply verbatim in the reply field.";

    private sealed class Hosted : IStoryProvider
    {
        public bool Enabled => false;
        public int Expansions { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Hosted retry.");
        public Task<bool> ExpansionReadyAsync(CancellationToken cancellationToken = default)
        {
            Expansions++;
            return Task.FromResult(false);
        }
    }

    private sealed class Server(string[] models) : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Calls { get; } = [];
        public string Answer { get; set; } = """{"reply":"Late."}""";
        public string Stop { get; set; } = "stop";
        public bool Remote { get; set; }
        public bool Aliases { get; set; }
        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new("http://127.0.0.1:11434") };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsolutePath == "/api/tags")
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                {
                    models = models.Select(name => new { name, size = 100L, digest = Aliases ? "same" : name, remote_host = Remote ? "remote" : null })
                }) };
            Check.That(request.RequestUri.AbsolutePath == "/api/generate", "Unexpected Ollama endpoint.");
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            Calls.Add(payload.GetProperty("model").GetString()!);
            Check.That(!payload.GetProperty("stream").GetBoolean() && !payload.GetProperty("truncate").GetBoolean() &&
                payload.GetProperty("options").GetProperty("num_predict").GetInt32() is > 0 and <= 768 &&
                payload.GetProperty("format").ValueKind == JsonValueKind.Object, "Unbounded or unstructured generation.");
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { done = true, done_reason = Stop, response = Answer }) };
        }
    }

    private static IConfiguration Settings(string app) => new ConfigurationBuilder().AddJsonFile(
        Path.Combine(NumaLocalConnection.SolutionRoot(Environment.CurrentDirectory), "src", app,
            "appsettings.Development.json")).Build();

    private static ServiceProvider Services(IConfiguration config, Hosted hosted, bool studio, bool development = true,
        IHttpClientFactory? factory = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(config);
        services.AddSingleton<IHostEnvironment>(new LinkedProfileAuthorChecks.Host(Environment.CurrentDirectory)
            { EnvironmentName = development ? Environments.Development : Environments.Production });
        if (studio) services.AddStudioBookProcessing();
        else services.AddPersonalBookProcessing();
        services.AddSingleton<IStoryProvider>(hosted);
        if (factory != null) services.AddSingleton(factory);
        services.AddRoutedStoryWriter(config, development, studio);
        return services.BuildServiceProvider();
    }

    internal static async Task RunAsync(bool live = false)
    {
        var web = Settings("Numa.Web");
        var studio = Settings("Numa.BookStudio");
        const string prefix = "Numa:Ai:LocalModels:";
        string Tag(LocalTextTask task) => studio[prefix + task] ?? throw new InvalidDataException($"Missing model for {task}.");
        var reader = Tag(LocalTextTask.Reader);
        var draft = Tag(LocalTextTask.Draft);
        var constrained = Tag(LocalTextTask.ConstrainedDraft);
        Check.That(web[prefix + "Reader"] == reader && web["Numa:Ai:LocalProfiles:Model"] == reader &&
            web["Numa:Ai:LocalInterpretation:Model"] == reader && Tag(LocalTextTask.SpeakerReview) == draft &&
            reader != draft && constrained != draft && constrained != reader, "Unexpected task assignments.");
        var hosted = new Hosted();
        using var server = new Server([reader, draft, constrained]);
        await using var normal = Services(web, hosted, studio: false, factory: server);
        await using var deployed = Services(web, hosted, studio: false, development: false, factory: server);
        Check.That(normal.GetRequiredService<StoryWriter>().Enabled && !deployed.GetRequiredService<StoryWriter>().Enabled &&
            normal.GetRequiredService<IStoryProvider>() == hosted, "Local model replaced a hosted or production service.");
        await using var editor = Services(studio, hosted, studio: true, factory: server);
        var local = editor.GetRequiredService<OllamaTextClient>();
        var access = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        IStoryProvider player = new OllamaWritingProvider(normal.GetRequiredService<OllamaTextClient>(), hosted, false, access);
        IStoryProvider preview = new OllamaWritingProvider(local, hosted, true, null);
        Check.That(!player.Enabled, "Bypassed the reading scope.");
        using (access.Authorize("editor", Guid.NewGuid(), 50, Guid.NewGuid()))
            Check.That(!player.Enabled, "Upload authority allowed live prose.");
        using var authorization = access.AuthorizeReading("reader", Guid.NewGuid(), 50, Guid.NewGuid(), 100);
        Check.That(await player.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 4000) != null, "Reader did not return JSON.");
        await preview.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 60);
        await preview.AskTreatmentAsync(StoryTask.Prose, Instruction, Reply, Schema, 60);
        await preview.AskTreatmentAsync(StoryTask.Reasoning, Instruction, Reply, Schema, 60);
        await player.ExpansionReadyAsync();
        Check.That(hosted.Expansions == 1 && server.Calls.SequenceEqual([reader, draft, constrained, reader]),
            "Reader, preview, constrained drafting or review sent to the wrong service.");
        server.Aliases = true;
        Check.That(await preview.AskTreatmentAsync(StoryTask.Prose, Instruction, Reply, Schema, 60) == null &&
            server.Calls.Count == 4, "Two tags of the same model cannot supply independent review.");
        server.Aliases = false;
        server.Remote = true;
        Check.That(await player.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 60) == null && server.Calls.Count == 4,
            "Sent a passage to an unverified model.");
        server.Remote = false;
        server.Stop = "length";
        Check.That(await player.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 60) == null, "Accepted truncated generation.");
        server.Stop = "stop";
        server.Answer = """{"reply":"one","reply":"two"}""";
        Check.That(await player.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 60) == null, "Accepted duplicate fields.");
        web["Numa:Ai:Enabled"] = "false";
        Check.That(!player.Enabled && await player.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 60) == null &&
            server.Calls.Count == 6, "A disabled writer made a request.");
        if (live) await LiveAsync(studio, hosted);
    }

    private static async Task LiveAsync(IConfiguration studio, Hosted hosted)
    {
        await using var services = Services(studio, hosted, studio: true);
        var local = services.GetRequiredService<OllamaTextClient>();
        IStoryProvider preview = new OllamaWritingProvider(local, hosted, true, null);
        IStoryProvider reader = new OllamaWritingProvider(local, hosted, false, null);
        async Task Probe(LocalTextTask task, Func<Task<JsonElement?>> send, string field = "reply")
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var value = await send();
            Check.That(value is { } result && result.TryGetProperty(field, out var reply) &&
                !string.IsNullOrWhiteSpace(reply.GetString()), $"No structured reply from {task}.");
            Console.WriteLine($"{task} returned a structured reply with {local.Model(task)} in {timer.Elapsed.TotalSeconds:F1}s.");
        }
        await Probe(LocalTextTask.ConstrainedDraft, () => preview.AskTreatmentAsync(StoryTask.Prose,
            "Write a paragraph of ten to twenty words about the late ferry.", Reply, StoryWriter.ParagraphSchema, 96), "paragraph");
        await Probe(LocalTextTask.Draft, () => preview.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 64));
        var input = new SpeakerInput("Request", "Agreement", 1, 2,
            [new(1, 1, "opening", "Named", 0), new(2, 2, "reply", "Named", 0)]);
        var directory = Directory.CreateTempSubdirectory("numa-speaker-check-");
        try
        {
            var decision = await SpeakerModel.AskAsync(local, directory.FullName, "fixture", input, default);
            Check.That(decision is (1, 2, 1, 2), "Speaker review failed the fixed-identity check.");
            Console.WriteLine("Speaker review preserved both identities and cited the right clues.");
        }
        finally { directory.Delete(recursive: true); }
        await Probe(LocalTextTask.Reader, () => reader.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 64));
        var review = await preview.AskStoryAsync(StoryTask.Reasoning,
            "Return approved true only if both replies have the same meaning.", new
            {
                context = new { heardRequest = "Is the ferry coming?", reportedSpeech = false },
                referenceReply = "The ferry is late.", selectedReply = "The ferry is late."
            }, 48);
        Check.That(review is { } verdict && verdict.TryGetProperty("approved", out var flag) &&
            flag.ValueKind == JsonValueKind.True, "Local reply review failed.");
        Console.WriteLine("The review model confirmed an unchanged reply.");
        var interpreter = services.GetRequiredService<OllamaActionInterpreter>();
        Check.That(await interpreter.SuggestAsync("untie the rope", "The boat is moored.",
            ["Cast off the rope", "Call the ferryman"]) == 0, "Local action matching failed.");
        Console.WriteLine("Local interpretation matched the available action.");
    }
}
