using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileEstimateChecks
{
    private const string Storm = "Despite her fear, Lou braved the storm to protect Ori.";

    private sealed class Model : HttpMessageHandler, IHttpClientFactory
    {
        internal string? Bad;
        internal List<string[]> Requests { get; } = [];
        internal JsonElement Last;

        public HttpClient CreateClient(string name) =>
            new(this, disposeHandler: false) { BaseAddress = new Uri("http://127.0.0.1:18180/") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == "/v1/models")
                return new() { Content = JsonContent.Create(LlamaFixture.Catalog("qwen35-9b")) };
            Check.That(request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/v1/chat/completions",
                "The local model receives only a chat request after model discovery.");
            var input = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            var prompt = input.GetProperty("messages")[1].GetProperty("content").GetString()!;
            Last = JsonSerializer.Deserialize<JsonElement>(prompt);
            Check.That(request.RequestUri!.IsLoopback &&
                !prompt.Contains("unrelated") && !prompt.Contains("secret") && !prompt.Contains("future"),
                "The local model sees just the selected published evidence, without later chapters or private notes.");
            var first = Last.GetProperty("passage").GetProperty("1");
            string performer = first.GetProperty("actor").GetString()!;
            string toward = first.GetProperty("toward").GetString() ?? "";
            object Rating(string trait, int value, int line, string evidence) =>
                new { trait, performer, toward, value, line, evidence, confidence = 87, kind = "action", support = 0, review = "direct" };
            object? Answer(string key) => key switch
            {
                "confidence" => Rating(key, 69, 1, "kept the ledger"),
                "trust" => Rating(key, 69, 1, "let Ori take the till"),
                "courage" or "protectiveness" => Rating(key, 84, 2, "braved the storm to protect Ori"),
                "femininity" => Rating(key, 73, 1, "kept the ledger"),
                _ => null
            };
            var keys = input.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema").GetProperty("properties").GetProperty("scores").GetProperty("items")
                .GetProperty("properties").GetProperty("trait").GetProperty("enum").EnumerateArray()
                .Select(k => k.GetString()!).ToArray();
            var traits = JsonSerializer.Deserialize<JsonElement>(prompt).GetProperty("traits");
            Check.That(traits.EnumerateObject().Count() == keys.Length && keys.All(key =>
                ProfileCharacteristic.Find(key) is { } definition && traits.TryGetProperty(key, out var item) &&
                item.GetProperty("scope").GetString() == (definition.Directed ? "directed" : "personal") &&
                item.GetProperty("description").GetString() == definition.Description &&
                item.GetProperty("explicit").GetBoolean() == definition.RequiresExplicitEvidence),
                "The local reader receives only the requested trait definitions, scope and explicit evidence rules.");
            Requests.Add(keys);
            Check.That(!keys.Any(k => k is "promiscuity" or "bodyFat" or "pain" or "sadism" or "femdom" or
                "desireToInflictPain" or "beauty" or "seductiveness" or "attraction"),
                "Neither physical appearance nor protective conduct implies an intimate rating.");
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(LlamaFixture.Completion("qwen35-9b",
                    Bad ?? JsonSerializer.Serialize(new { scores = keys.Select(Answer).OfType<object>() })))
            };
        }
    }

    private sealed class Cache : IEditionEditorialFiles, IProfileEstimateStore, IProfileAuthorStore
    {
        internal List<ProfileEstimateBatch> Batches { get; } = [];
        internal IReadOnlyList<ProfilePoint> Manual { get; init; } = [];
        public Task<ProfileAuthorSettings> LoadAuthorProfilesAsync(PublishedBook book, CancellationToken token) =>
            Task.FromResult(new ProfileAuthorSettings(0, Manual));
        public Task<ProfileAuthorSettings> SaveAuthorProfilesAsync(PublishedBook book, long expected,
            IReadOnlyList<ProfilePoint> points, CancellationToken token) => throw new InvalidOperationException();
        public Task<byte[]?> EditorialFileAsync(string bookId, string edition, string file, CancellationToken token) =>
            Task.FromResult<byte[]?>(null);
        public Task<IReadOnlyList<ProfileEstimateBatch>> LoadEstimatesAsync(PublishedBook book, string version, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<ProfileEstimateBatch>>(Batches.ToArray());
        public Task<ProfileEstimateBatch> StoreEstimatesAsync(PublishedBook book, string version, ProfileEstimateBatch batch,
            CancellationToken token)
        {
            new ProfilePointValidator(book.Book).ValidateEstimates(batch);
            Batches.Add(batch);
            return Task.FromResult(batch);
        }
    }

    internal static async Task RunAsync()
    {
        var book = new BookEdition
        {
            Id = "winding-river", Edition = "2.0",
            Characters = [new() { Id = "lead", Name = "Lou", ViewpointTraits = ["secret account"] },
                new() { Id = "friend", Name = "Ori" }, new() { Id = "guest", Name = "Ena" }],
            Scenes = [
                new() { Id = "harbour", Chapter = 1, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = $"Lou kept the ledger and let Ori take the till.\n{Storm}\n" +
                        "Lou described her feminine voice to Ori.\nAn unrelated conversation followed." },
                new() { Id = "bay", Chapter = 2, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "Lou and Ori left for a future engagement." }
            ]
        };
        var edition = new PublishedBook(book, new(), "edition-digest", new Dictionary<string, string>());
        using var model = new Model();
        var local = new LlamaProfileReader(model, new ConfigurationBuilder().Build());
        var disabled = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Numa:Ai:Enabled"] = "false",
            ["Numa:Ai:LocalProfiles:Enabled"] = "true"
        }).Build();
        Check.That(!new LlamaProfileReader(model, disabled).Enabled,
            "An explicit AI shutdown also disables local profile inference.");
        var cache = new Cache();
        ProfileEditions Source() => new(cache, estimates: cache, local: local);
        var source = Source();
        await source.EstimateAsync(edition, "lead", null, 1, default);
        await source.EstimateAsync(edition, "lead", "friend", 1, default);
        await source.EstimateAsync(edition, "lead", "guest", 1, default);
        var reloaded = Source();
        await reloaded.EstimateAsync(edition, "lead", "friend", 1, default);
        var editor = (await reloaded.OpenAsync(edition, default)).Edition.Book;
        var play = (await reloaded.ForReadingAsync(edition, default)).Book;
        var offline = (await new ProfileEditions(cache, estimates: cache).ForReadingAsync(edition, default)).Book;
        var point = editor.ProfileBaseline[("lead", "friend", "trust")].Single();
        Check.That(model.Requests.Count == 2 && cache.Batches.Count == 2 && point.Value == 69 &&
            point.ThroughChapter == 1 && point.Evidence!.Contains("69% · Lou kept the ledger") &&
            !editor.ProfileBaseline.Contains(("friend", "lead", "trust")) &&
            play.ProfileBaseline[("lead", "friend", "trust")].Single() == point with { Evidence = null } &&
            play.ProfileCastNames.Count == 0 && offline.ProfileBaseline[("lead", "friend", "trust")].Single().Value == 69 &&
            book.ProfileBaseline.Count == 0,
            "The shared baseline reuses the saved analysis in the editor and engine, preserving the direction and original edition.");
        var personal = model.Requests[0];
        var directed = model.Requests[1];
        Check.That(personal.Contains("deduction") && personal.Contains("femininity") && directed.Contains("revenge") &&
            personal.Contains("greed") && personal.Contains("recklessness") &&
            !personal.Intersect(directed).Any() &&
            editor.ProfileBaseline[("lead", null, "courage")].Single().Value == 84 &&
            editor.ProfileBaseline[("lead", null, "courage")].Single().Evidence!.Contains(Storm) &&
            editor.ProfileBaseline[("lead", "friend", "protectiveness")].Single().Evidence!.Contains(Storm) &&
            !editor.ProfileBaseline.Contains(("lead", null, "femininity")) &&
            !editor.ProfileBaseline.Contains(("lead", null, "deduction")) &&
            !editor.ProfileBaseline.Contains(("lead", "friend", "revenge")),
            "Both scopes retain English trait keys and original evidence. Unknown or miscited values stay unrated.");
        var reserved = await local.EstimateAsync(book, "lead", null, 1, ["pain", "bodyFat", "promiscuity", "trust"], default);
        var excluded = await local.EstimateAsync(book, "lead", "friend", 1,
            ["sadism", "femdom", "desireToInflictPain", "greed", "recklessness"], default);
        Check.That(reserved?.Points.Count == 0 && excluded?.Points.Count == 0 && model.Requests.Count == 2,
            "Direct requests for reserved or out-of-scope traits never reach the model.");
        var legacy = new Cache();
        var approved = point with { Value = 75, Evidence = "Ollama estimate · qwen3.5:9b · strong · Lou kept the ledger and let Ori take the till." };
        await legacy.StoreEstimatesAsync(edition, local.Version, new("lead", "friend", 1, [approved]), default);
        var prior = new ProfileEditions(legacy, estimates: legacy, local: local);
        await prior.EstimateAsync(edition, "lead", "friend", 1, default);
        Check.That(LlamaProfileReader.IsEstimate(approved.Evidence) && LlamaProfileReader.IsEstimate(point.Evidence) &&
            !LlamaProfileReader.IsEstimate("Llama estimated in the margin") &&
            local.Version == "profile-v2-qwen3.5:9b" && model.Requests.Count == 2 &&
            (await prior.OpenAsync(edition, default)).Edition.Book.ProfileBaseline[("lead", "friend", "trust")].Single() == approved,
            "Previously approved category-based points stay readable without rerating their scope.");
        var oversized = Enumerable.Repeat("trust", ProfilePointValidator.EstimateLimit + 1).ToArray();
        Check.That(await local.EstimateAsync(book, "lead", "friend", 1, oversized, default) == null &&
            model.Requests.Count == 2, "Oversized analyses never reach the model.");
        const string trust = """{"trait":"trust","line":1,"value":45,"evidence":"let Ori take the till","performer":"Lou","toward":"Ori","kind":"action","confidence":87,"review":"direct","support":0}""";
        static string Scores(string items) => "{\"scores\":[" + items + "]}";
        foreach (var bad in new[] { "{}", """{"trust":"strong 1"}""", Scores("null"), Scores(trust + "," + trust),
            Scores(trust.Replace("45", "-1")), Scores(trust.Replace("45", "101")),
            Scores(trust.Replace("45", "12.5")), Scores(trust.Replace("45", "\"56\"")),
            Scores(trust.Replace("1", "0")), Scores(trust.Replace("1", "4")), Scores(trust.Replace("1", "2")),
            Scores(trust.Replace("45", "45,\"extra\":false")), Scores(trust.Replace("45", "45,\"value\":65")),
            Scores(trust.Replace("trust", "strength")), Scores(trust.Replace("let Ori take the till", "invented quotation")),
            Scores(trust.Replace("87", "101")), Scores(trust.Replace("87", "0")),
            Scores(trust.Replace("direct", "certain")), Scores(trust.Replace("action", "theory")),
            Scores(trust.Replace("\"support\":0", "\"support\":9")), Scores(trust.Replace(",\"confidence\":87", "")) })
        {
            model.Bad = bad;
            Check.That(await local.EstimateAsync(book, "lead", "friend", 1, ["trust"], default) == null,
                "Malformed, duplicate, extra and uncited answers are rejected.");
        }
        model.Bad = Scores(trust.Replace("45", "0") + "," + trust.Replace("trust", "respect").Replace("45", "100"));
        Check.That((await local.EstimateAsync(book, "lead", "friend", 1, ["trust", "respect"], default))?.Points
            is [{ Value: 0 }, { Value: 100 }], "Supported endpoints are numeric. Zero is distinct from unknown.");
        await Check.ThrowsAsync<OperationCanceledException>(() =>
            local.EstimateAsync(book, "lead", "friend", 1, ["trust"], new(true)), "Cancelling abandons the request.");
        model.Bad = null;
        book.Characters.Add(new() { Id = "porter", Name = "Ada Jones" });
        book.Scenes.Add(new() { Id = "crossing", ViewpointId = "porter", ViewpointName = "Ada Jones", Chapter = 1,
            Passage = "Ada kept the ledger out of the rain and let the ferry pass." });
        var cameo = await local.EstimateAsync(book, "porter", null, 1, ["confidence"], default);
        Check.That(cameo?.Points is [{ SceneId: "crossing", ActorId: "porter", Value: 69 }] &&
            (await local.EstimateAsync(book, "porter", "friend", 1, ["trust"], default))?.Points.Count == 0,
            "A character's own scene may support a personal observation without inventing a meeting with someone else.");
        await ContextAsync();
        Console.WriteLine("Passed local estimate scope, citations, invalid replies, cancellation and approved baseline reuse.");
    }

    private static async Task ContextAsync()
    {
        const string first = "Lou put the only lockbox key in Ori’s hand.";
        const string later = "Ten minutes later, Lou handed Ori the warehouse register.";
        var book = new BookEdition
        {
            Id = "stores", Edition = "1.1",
            Characters = [new() { Id = "l", Name = "Lou", Aliases = ["Captain"] },
                new() { Id = "o", Name = "Ori" }, new() { Id = "z", Name = "Zed", Aliases = ["Captain"] }],
            Scenes = [
                new() { Id = "x", Chapter = 1, ViewpointId = FullBookCompiler.BaselineId, Passage = "Earlier private material." },
                new() { Id = "y", Chapter = 2, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = $"Ori asked Lou for the key.\n{first}\nShe waited for his answer.\n{later}\nOri closed the door.\n" +
                        "***\nCaptain stopped Ori.\nLou was rescued by Ori.\nLou never helped Ori.\nOri thanked Lou." },
                new() { Id = "w", Chapter = 2, ViewpointId = "l", ViewpointName = "Lou",
                    Passage = "Lou gave Ori an unrelated answer.", People = [new() { Id = "o", Name = "Ori" }] },
                new() { Id = "z", Chapter = 3, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "Lou and Ori discussed the future.", Actions = [new() { Label = "secret proposal" }] }
            ]
        };
        using var model = new Model();
        var reader = new LlamaProfileReader(model, new ConfigurationBuilder().Build());
        var choice = new { trait = "trust", performer = "Lou", toward = "Ori", line = 2, support = 1, value = 83,
            confidence = 91, kind = "action", review = "direct", evidence = "Lou handed Ori the warehouse register" };
        static string Scores(params object[] scores) => JsonSerializer.Serialize(new { scores });
        model.Bad = Scores(choice, choice with { trait = "loyalty", confidence = 49 },
            choice with { trait = "respect", review = "conflict" });
        var analysis = await reader.ReviewAsync(book, "l", "o", 2, ["trust", "loyalty", "respect"], default);
        var lines = model.Last.GetProperty("passage");
        var focus = lines.GetProperty("1");
        Check.That(lines.EnumerateObject().Count() == 2 && focus.GetProperty("focus").GetString() == first &&
            focus.GetProperty("before").GetString() == "Ori asked Lou for the key." &&
            focus.GetProperty("after").GetString() == "She waited for his answer." &&
            lines.GetProperty("2").GetProperty("focus").GetString() == later &&
            !model.Last.GetRawText().Contains("Earlier private material") &&
            analysis is { Batch.Points: [{ Value: 83, Minute: 10, Evidence: { } note }], Withheld.Count: 2 } &&
            note.EndsWith(later, StringComparison.Ordinal) && note.Contains("91% confidence") && note.Contains("earlier event"),
            "Context stays within one chapter. Evidence is dated, attributed and distinct from the supporting event.");

        foreach (var suspect in new[]
        {
            choice with { performer = "Ori", toward = "Lou" }, choice with { toward = "Zed" },
            choice with { evidence = "the warehouse register" }, choice with { review = "reported" },
            choice with { review = "ambiguous" }, choice with { support = 2 }, choice with { kind = "dialogue" },
            choice with { line = 1, support = 2, evidence = first }
        })
        {
            model.Bad = Scores(suspect);
            Check.That(await reader.ReviewAsync(book, "l", "o", 2, ["trust"], default) is
                { Batch.Points.Count: 0, Withheld.Count: 1 },
                "Uncertain, reversed, reported or future-supported judgments stay out of the accepted batch.");
        }

        var cache = new Cache { Manual = [new("l", "o", "respect", 2, 0, 27, true)] };
        cache.Batches.Add(new("l", "o", 3, [new("l", "o", "trust", 3, 0, 9, true, "Future editorial note.", null, 3)]));
        model.Bad = Scores(choice, choice with { trait = "loyalty", confidence = 50 });
        var profiles = new ProfileEditions(cache, cache, cache, reader);
        var edition = new PublishedBook(book, new(), "stores", new Dictionary<string, string>());
        var message = await profiles.EstimateAsync(edition, "l", "o", 2, default);
        Check.That(!model.Requests.Last().Contains("respect") && message.Contains("Ch. 3") && message.Contains("uncertain") &&
            cache.Batches.Count == 2 && cache.Batches.Last().Points is [{ Trait: "trust", Value: 83 }] &&
            cache.Manual.Single().Value == 27 && !model.Last.GetRawText().Contains("Future editorial note"),
            "A later score may trigger editorial review only. Existing manual choices and the accepted value remain unchanged.");

        const string speech = "“I trust you, Ori.”";
        var quote = new Scene { Id = "reply", Chapter = 4, ViewpointId = FullBookCompiler.BaselineId,
            Passage = speech + " Lou said.", Speech = [new(0, speech.Length, "l")] };
        book.Scenes.Add(quote);
        model.Bad = Scores(choice with { line = 1, support = 0, evidence = speech, kind = "dialogue" });
        Check.That((await reader.EstimateAsync(book, "l", "o", 4, ["trust"], default))?.Points is [{ Value: 83 }],
            "The attributed speaker and a named listener can support a direct exchange.");
        int calls = model.Requests.Count;
        quote.Speech[0] = new(0, speech.Length, "o");
        Check.That((await reader.EstimateAsync(book, "l", "o", 4, ["trust"], default))?.Points.Count == 0 &&
            model.Requests.Count == calls, "A conflicting speaker attribution is rejected before inference.");
        const string lead = "Lou nodded first.\n";
        book.Scenes.Add(new() { Id = "correction", Chapter = 5, ViewpointId = FullBookCompiler.BaselineId,
            Passage = lead + speech + "\nShe was only pretending.", Speech = [new(lead.Length, speech.Length, "l")] });
        Check.That(await reader.ReviewAsync(book, "l", "o", 5, ["trust"], default) is
            { Batch.Points.Count: 0, Withheld: [{ Reason: "check surrounding context" }] },
            "An attributed reply corrected in the next sentence cannot silently become an established belief.");
        book.Scenes.Add(new() { Id = "long", Chapter = 6, ViewpointId = FullBookCompiler.BaselineId,
            Passage = string.Join('\n', Enumerable.Range(1, 25).Select(n => $"Lou handed Ori bundle {n}.")) });
        model.Bad = Scores();
        await reader.EstimateAsync(book, "l", "o", 6, ["trust"], default);
        var sample = model.Last.GetProperty("passage");
        Check.That(sample.EnumerateObject().Count() == 12 && sample.GetProperty("12").GetProperty("focus")
                .GetString() == "Lou handed Ori bundle 25.",
            "A bounded selection represents the end of a long chapter without reading ahead.");
    }
}
