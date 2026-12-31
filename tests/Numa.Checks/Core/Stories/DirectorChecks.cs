using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DirectorChecks
{
    internal static async Task RunAsync()
    {
        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var (writer, menus) = ProviderStub.Services(http, true);
        var publicScene = new Scene { Id = "public-scene", Title = "At home", Location = "House", Chapter = 1, Passage = "A customer waits.",
            Actions = [new() { Id = "wait", Label = "Wait", Passage = "He waits." }, new() { Id = "look", Label = "Look", Passage = "He looks." }] };
        var privateScene = new Scene { Id = "private-scene", Title = "Office", Location = "Clinic", Chapter = 1,
            ViewpointId = "keeper", ViewpointName = "Keeper", Passage = "A private report." };
        var fixture = new BookEdition { Id = "perspective-check", Edition = "1.0", Title = "Check", Author = "Author", Description = "Check",
            Cover = "cover.jpg", StartScene = "public-scene", Scenes = [publicScene, privateScene],
            Facts = [new() { Id = "secret", Kind = "event", Label = "Private alteration", ReaderVisible = true, KnownTo = ["keeper"] }] };
        var testBook = new PublishedBook(fixture, new WorldGuide(), "digest", new Dictionary<string, string>());
        var publicState = new Reading { Id = Guid.NewGuid(), BookId = fixture.Id, Edition = fixture.Edition, SceneId = publicScene.Id,
            Revision = 1, Facts = ["secret"], Turns = [new Turn { FromSceneId = privateScene.Id, SceneId = publicScene.Id, Label = "Falsify the report" }] };
        stub.Reply = (_, _) => """{"action":"choice-1"}""";
        var opaque = new[] { new StoryAction { Id = "private-report-altered", Label = "Read the report", Passage = "Read." } };
        Check.That(await writer.InterpretAsync(publicScene, opaque, "read it") == "private-report-altered" &&
            !stub.LastInput.GetProperty("choices")[0].GetProperty("id").GetString()!.Contains("private", StringComparison.Ordinal),
            "internal action IDs do not disclose private causes to the interpreter");

        stub.Reply = (_, _) => """{"choices":["choice-1","choice-2"]}""";
        await menus.GenerateAsync(testBook, publicState, publicState.Turns[^1].Label);
        Check.That(stub.LastInput.GetProperty("lastChoice").ValueKind == JsonValueKind.Null &&
            !stub.LastInput.GetProperty("placesVisited").EnumerateArray().Any(v => v.GetString() == "Clinic") &&
            !stub.LastInput.GetProperty("known").EnumerateArray().Any(),
            "The current menu does not disclose another viewpoint's action, location or private fact");

        const string oldMoment = """{"title":"Arrival","sceneId":"arrival","location":"Gate","chapter":1,"minute":0,"facts":[],"text":"Text","image":null,"request":null,"source":"authored","menu":null}""";
        var restored = JsonSerializer.Deserialize<Moment>(oldMoment, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Check.That(restored?.ViewpointId == "protagonist", "older saved moments default to the original viewpoint");
        Console.WriteLine("Passed private action identifiers, viewpoint-scoped menus and older saved moments.");
    }
}
