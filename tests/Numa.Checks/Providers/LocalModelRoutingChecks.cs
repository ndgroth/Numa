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

    internal sealed class Server(string[] models) : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Calls { get; } = [];
        public string Answer { get; set; } = """{"reply":"Late."}""";
        public string? ReturnedModel { get; set; }
        public List<double> Temperatures { get; } = [];
        public string Stop { get; set; } = "stop";
        public bool Remote { get; set; }
        public bool Aliases { get; set; }
        public HttpClient LastClient { get; private set; } = null!;
        public HttpClient CreateClient(string name) =>
            LastClient = new(this, false) { BaseAddress = new("http://127.0.0.1:18180/") };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsolutePath == "/v1/models")
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
                {
                    data = models.Select(name => LlamaFixture.Model(name,digest:Aliases ? "same" : name,remote:Remote))
                }) };
            Check.That(request.RequestUri.AbsolutePath == "/v1/chat/completions", "Unexpected llama.cpp endpoint.");
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            Calls.Add(payload.GetProperty("model").GetString()!);
            Temperatures.Add(payload.GetProperty("temperature").GetDouble());
            Check.That(!payload.GetProperty("stream").GetBoolean() &&
                !payload.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean() &&
                payload.GetProperty("max_tokens").GetInt32() is > 0 and <= 768 &&
                payload.GetProperty("response_format").GetProperty("type").GetString()=="json_schema" &&
                payload.GetProperty("messages")[1].GetProperty("role").GetString()=="user",
                "Unbounded or unstructured generation.");
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(LlamaFixture.Completion(ReturnedModel??Calls[^1],Answer,Stop)) };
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

    private static async Task DefaultDisclosureAsync()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Numa:Ai:Enabled"]="true",["Numa:Ai:LocalModels:Enabled"]="true",
            ["Numa:Ai:LocalModels:Reader"]="example", [ReviewWorkers.ModeKey]="Submit",
            ["Numa:Ai:SemanticRecall:Enabled"]="false"
        }).Build();
        var services=new ServiceCollection();
        var credits=new AiCreditAccess(new ReadingGenerationChecks.Meter());
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IStoryProvider>(new Hosted());
        services.AddSingleton(credits);
        services.AddLocalReaderTransport();
        services.AddRoutedStoryWriter(config,development:false);
        await using var root=services.BuildServiceProvider();
        await using var scope=root.CreateAsyncScope();
        var writer=scope.ServiceProvider.GetRequiredService<StoryWriter>();
        var store=new MemoryStore();
        var library=new ReaderLibrary(ProviderAccountingChecks.CreateCatalog(),store,new TestIdentity("sample"),
            writer,new(new Hosted(),credits),credits);
        var legacy=new GenerationSettings(GenerationMode.FullyDynamic,20,50);
        Check.That(!library.UsesLocalWriting && !library.IsLocalWriting(legacy) &&
            library.IsLocalWriting(legacy with { Model=ReadingModelOption.LocalId }) &&
            writer.LocalWritingModel=="example","Worker capability changed the cost disclosure for the default route.");
        using (credits.Authorize("sample",Guid.NewGuid(),20))
            Check.That(!writer.UsesLocalWriting,"Default one-shot route disagreed with its billing disclosure.");
        using (credits.AuthorizeReading("sample",Guid.NewGuid(),20,Guid.NewGuid(),50,ReadingModelOption.LocalId))
            Check.That(writer.UsesLocalWriting,"An explicit local review lost the configured route.");
    }

    internal static async Task RunAsync(bool live = false)
    {
        await DefaultDisclosureAsync();
        var web = Settings("Numa.Web");
        var studio = Settings("Numa.BookStudio");
        const string prefix = "Numa:Ai:LocalModels:";
        string Tag(LocalTextTask task) => LlamaServer.Model(studio,task.ToString(),studio[prefix+task]) ?? throw new InvalidDataException($"Missing model for {task}.");
        var reader = Tag(LocalTextTask.Reader);
        var draft = Tag(LocalTextTask.Draft);
        var constrained = Tag(LocalTextTask.ConstrainedDraft);
        Check.That(LlamaServer.Model(web,"Reader",web[prefix+"Reader"])==reader &&
            LlamaServer.Alias(web["Numa:Ai:LocalProfiles:Model"]!)==reader &&
            LlamaServer.Alias(web["Numa:Ai:LocalInterpretation:Model"]!)==reader && Tag(LocalTextTask.SpeakerReview) == draft &&
            reader != draft && constrained != draft && constrained != reader, "Unexpected task assignments.");
        var hosted = new Hosted();
        using var server = new Server([reader, draft, constrained]);
        await using var normal = Services(web, hosted, studio: false, factory: server);
        await using var deployed = Services(web, hosted, studio: false, development: false, factory: server);
        Check.That(normal.GetRequiredService<StoryWriter>().Enabled && !deployed.GetRequiredService<StoryWriter>().Enabled &&
            normal.GetRequiredService<IStoryProvider>() == hosted, "Local model replaced a hosted or production service.");
        await using var editor = Services(studio, hosted, studio: true, factory: server);
        var local = editor.GetRequiredService<LlamaTextClient>();
        Check.That(await local.AskAsync(LocalTextTask.Reader,Instruction,Reply,96,default,Schema,
            expectedModel:constrained)==null && server.Calls.Count==0,
            "A stale model assignment was dispatched onto a different route.");
        var access = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        IStoryProvider player = new LlamaWritingProvider(normal.GetRequiredService<LlamaTextClient>(), hosted, false, access);
        IStoryProvider preview = new LlamaWritingProvider(local, hosted, true, null);
        Check.That(!player.Enabled, "Bypassed the reading scope.");
        using (access.Authorize("editor", Guid.NewGuid(), 50, Guid.NewGuid()))
            Check.That(!player.Enabled, "Upload authority allowed live prose.");
        using var authorization = access.AuthorizeReading("reader", Guid.NewGuid(), 50, Guid.NewGuid(), 100);
        Check.That(await player.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 4000) != null, "Reader did not return JSON.");
        Check.That(server.LastClient.Timeout == TimeSpan.FromSeconds(65), "A reader turn inherited the Studio timeout.");
        await preview.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 60);
        Check.That(server.LastClient.Timeout == TreatmentWriting.LocalDraftTimeout, "Studio draft lost its cold-start budget.");
        await preview.AskTreatmentAsync(StoryTask.Prose, Instruction, Reply, Schema, 60);
        Check.That(server.LastClient.Timeout == TreatmentWriting.LocalDraftTimeout, "Local proposal lost its cold-start budget.");
        await preview.AskTreatmentAsync(StoryTask.Reasoning, Instruction, Reply, Schema, 60);
        Check.That(server.LastClient.Timeout == TreatmentWriting.LocalDraftTimeout &&
            TreatmentWriting.LocalDraftTimeout == TimeSpan.FromMinutes(4), "Local review cannot load its own model.");
        await player.ExpansionReadyAsync();
        Check.That(hosted.Expansions == 1 && server.Calls.SequenceEqual([reader, draft, constrained, reader]) &&
            server.Temperatures.SequenceEqual([0,.45,.45,0]),
            "Reader, preview, constrained drafting or review sent to the wrong service.");
        server.Aliases = true;
        Check.That(await preview.AskTreatmentAsync(StoryTask.Prose, Instruction, Reply, Schema, 60) == null &&
            server.Calls.Count == 4, "Two aliases of the same model cannot supply independent review.");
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
        server.Answer = """{"reply":"Late."}""";
        server.ReturnedModel = constrained;
        Check.That(await player.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 60) == null && server.Calls.Count==7,
            "The router returned a different model or repeated the request.");
        web["Numa:Ai:Enabled"] = "false";
        Check.That(!player.Enabled && await player.AskStoryAsync(StoryTask.Prose, Instruction, Reply, 60) == null &&
            server.Calls.Count == 7, "A disabled writer made a request.");
        await ReadingModelChecks.RunAsync();
        if (live) await LiveAsync(studio, hosted);
    }

    private static async Task LiveAsync(IConfiguration studio, Hosted hosted)
    {
        await using var services = Services(studio, hosted, studio: true);
        var local = services.GetRequiredService<LlamaTextClient>();
        IStoryProvider preview = new LlamaWritingProvider(local, hosted, true, null);
        IStoryProvider reader = new LlamaWritingProvider(local, hosted, false, null);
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
        var interpreter = services.GetRequiredService<LlamaActionInterpreter>();
        Check.That(await interpreter.SuggestAsync("untie the rope", "The boat is moored.",
            ["Cast off the rope", "Call the ferryman"]) == 0, "Local action matching failed.");
        Console.WriteLine("Local interpretation matched the available action.");
    }
}
