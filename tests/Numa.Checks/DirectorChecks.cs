using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DirectorChecks
{
    internal static async Task RunAsync(BookCatalog catalog, PublishedBook published)
    {
        var book = published.Book;
        var start = StoryEngine.Start(book, "clinical-viewpoint-alternate");
        foreach (var (select, alter, hidden) in new[]
        {
            ("follow-rook", "rook-alter-report", "rook-altered-report"),
            ("follow-lexi", "lexi-alter-report", "lexi-altered-report")
        })
        {
            var actor = StoryEngine.Apply(book, start, select);
            Check.That(StoryEngine.ResolveCustom(book, actor, "falsify the blood results") == alter,
                "the selected clinician can receive the reader's direction");
            var after = StoryEngine.Apply(book, actor, alter);
            var max = published.Scene(after.SceneId);
            var secret = book.Facts.Single(f => f.Id == hidden);
            Check.That(after.Facts.Contains(hidden) && !FactVisibility.ForViewpoint(secret, max) &&
                FactVisibility.ForViewpoint(secret, published.Scene(actor.SceneId)),
                "the alteration persists but stays in the responsible character's knowledge");
            Check.That(!StoryEngine.VisitedForViewpoint(book, after, "protagonist").Contains(actor.SceneId),
                "a scene visited by another character is not counted as Max's visit");
            var choice = StoryEngine.Available(book, after).Single();
            var end = StoryEngine.Apply(book, after, choice.Id);
            Check.That(end.SceneId == "max-delayed-followup" && end.Facts.Contains("report-followup-delayed"),
                "the off-screen decision changes Max's later outcome");
        }
        var honestActor = StoryEngine.Apply(book, start, "follow-rook");
        var honest = StoryEngine.Apply(book, honestActor, "rook-pass-original");
        var honestEnd = StoryEngine.Apply(book, honest, StoryEngine.Available(book, honest).Single().Id);
        Check.That(honestEnd.SceneId == "max-original-followup", "the unchanged report preserves its own follow-up");

        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var (writer, menus) = ProviderStub.Services(http, true);
        stub.Reply = (instruction, input) =>
        {
            if (input.TryGetProperty("choices", out var choices) && instruction.Contains("Compose", StringComparison.Ordinal))
                return JsonSerializer.Serialize(new { choices = choices.EnumerateArray().Select(c => c.GetProperty("id").GetString()).Take(4).ToArray() });
            if (input.TryGetProperty("approvedOutcome", out _)) return """{"passage":"The next action takes place."}""";
            return """{"action":"none"}""";
        };
        var library = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("reader-a", registered: true), writer, menus);
        var reading = await library.StartAsync("gold-rush", "clinical-viewpoint-alternate");
        reading = await library.ChooseAsync(reading.Id, reading.Revision, "follow-rook");
        Check.That(reading.ViewpointName == "Dr. Helena Rook", "the current viewpoint is shown to the reader");
        reading = await library.CustomAsync(reading.Id, reading.Revision, "falsify the blood results");
        Check.That(reading.ViewpointName == "Max Morrow" && reading.KnownFacts.All(x => !x.Contains("altered", StringComparison.OrdinalIgnoreCase)),
            "Max's displayed knowledge excludes the clinician's private action");
        var current = reading.Choices.Single();
        reading = await library.CustomAsync(reading.Id, reading.Revision, current.Label);
        var resolution = stub.LastInput.GetProperty("resolution");
        var previous = resolution.GetProperty("previous").GetString()!;
        var known = resolution.GetProperty("known").EnumerateArray().Select(x => x.GetString()).ToArray();
        Check.That(!previous.Contains("Rook", StringComparison.OrdinalIgnoreCase) && known.All(x => x is null || !x.Contains("altered", StringComparison.OrdinalIgnoreCase)),
            "the model writing Max's next action does not receive the previous private scene");
        Check.That(reading.Ended, "the directed branch reaches its own conclusion");
        stub.Reply = (_, _) => """{"action":"choice-1"}""";
        var opaque = new[] { new StoryAction { Id = "private-report-altered", Label = "Read the report", Passage = "Read." } };
        Check.That(await writer.InterpretAsync(published.Scene("max-receives-report"), opaque, "read it") == "private-report-altered" &&
            !stub.LastInput.GetProperty("choices")[0].GetProperty("id").GetString()!.Contains("private", StringComparison.Ordinal),
            "internal action IDs do not disclose private causes to the interpreter");

        var maxScene = new Scene { Id = "max-scene", Title = "At home", Location = "House", Chapter = 1, Passage = "Max waits.",
            Actions = [new() { Id = "wait", Label = "Wait", Passage = "He waits." }, new() { Id = "look", Label = "Look", Passage = "He looks." }] };
        var privateScene = new Scene { Id = "private-scene", Title = "Office", Location = "Clinic", Chapter = 1,
            ViewpointId = "rook", ViewpointName = "Dr. Rook", Passage = "A private report." };
        var fixture = new BookEdition { Id = "perspective-check", Edition = "1.0", Title = "Check", Author = "Author", Description = "Check",
            Cover = "cover.jpg", StartScene = "max-scene", Scenes = [maxScene, privateScene],
            Facts = [new() { Id = "secret", Kind = "event", Label = "Private alteration", ReaderVisible = true, KnownTo = ["rook"] }] };
        var testBook = new PublishedBook(fixture, new WorldGuide(), "digest", new Dictionary<string, string>());
        var maxState = new Reading { Id = Guid.NewGuid(), BookId = fixture.Id, Edition = fixture.Edition, SceneId = maxScene.Id,
            Revision = 1, Facts = ["secret"], Turns = [new Turn { FromSceneId = privateScene.Id, SceneId = maxScene.Id, Label = "Falsify the report" }] };
        stub.Reply = (_, _) => """{"choices":["choice-1","choice-2"]}""";
        await menus.GenerateAsync(testBook, maxState, maxState.Turns[^1].Label);
        Check.That(stub.LastInput.GetProperty("lastChoice").ValueKind == JsonValueKind.Null &&
            !stub.LastInput.GetProperty("placesVisited").EnumerateArray().Any(v => v.GetString() == "Clinic") &&
            !stub.LastInput.GetProperty("known").EnumerateArray().Any(),
            "Max's menu does not disclose another viewpoint's action, location or private fact");

        const string oldMoment = """{"title":"Arrival","sceneId":"arrival","location":"Gate","chapter":1,"minute":0,"facts":[],"text":"Text","image":null,"request":null,"source":"authored","menu":null}""";
        var restored = JsonSerializer.Deserialize<Moment>(oldMoment, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Check.That(restored?.ViewpointId == "protagonist", "older saved moments default to the original viewpoint");
        Console.WriteLine("Passed viewpoint selection, private knowledge, later consequences and older saved moments.");
    }
}
