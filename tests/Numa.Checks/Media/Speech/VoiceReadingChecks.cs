using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class VoiceReadingChecks
{
    internal static async Task RunAsync()
    {
        var directory = Directory.CreateTempSubdirectory("numa-voice-reader-");
        try { await ReadAsync(Build(directory.FullName)); }
        finally { directory.Delete(recursive: true); }
    }

    internal static BookCatalog Build(string directory, string? passage = null, string? location = null)
    {
        var fixture = Program.Fixture("station");
        var target = Path.Combine(directory, "edition");
        foreach (var original in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories))
        {
            var file = Path.Combine(target, Path.GetRelativePath(fixture, original));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Copy(original, file);
        }
        var path = Path.Combine(target, "book.json");
        var data = JsonNode.Parse(File.ReadAllText(path))!;
        var style = data["narrativeStyle"]!;
        style["voice"] = JsonSerializer.SerializeToNode(new ManuscriptVoice { Language = "English", NarrativeStance = "First person, present tense.",
            Rhythm = "One short observation per sentence.", Diction = "Common words.", Dialogue = "Few words, no speeches.", Imagery = "Small changes in the room." }, JsonSerializerOptions.Web);
        style["placeOnTemplate"] = "I leave the {item} on the {surface}.";
        style["retrieveTemplate"] = "I take the {item} back from the {surface}.";
        var scene = data["scenes"]![0]!;
        if (passage is not null) scene["passage"] = passage;
        if (location is not null) scene["location"] = location;
        scene["surfaces"] = new JsonArray("console");
        var actions = scene["actions"]!.AsArray();
        void Local(string key, string label, string alias, string prose, params string[] requires)
        {
            var fact = "flight-deck." + key;
            data["facts"]!.AsArray().Add(JsonSerializer.SerializeToNode(new { id = fact, kind = "event", label, readerVisible = false }));
            actions.Add(JsonSerializer.SerializeToNode(new { id = fact + ".action", label, aliases = new[] { alias }, passage = prose,
                requires, forbids = new[] { fact }, add = new[] { fact } }));
        }
        Local("explored", "Ask about the receiver", "what can she hear", "I lean closer. The dial hardly moves.");
        Local("followed-up", "Wait for the second click", "listen for the next click", "One click. Then another.", "flight-deck.explored");
        File.WriteAllText(path, data.ToJsonString());
        return new BookCatalog(directory);
    }

    private static async Task ReadAsync(BookCatalog catalog)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, true);
        var store = new MemoryStore();
        var published = catalog.Current("station-at-dawn");
        var reader = new ReaderLibrary(catalog, store, await store.BookOwnerAsync("station-pilot", published.Book.Id), writer, menus);
        var run = await reader.StartAsync(published.Book.Id);
        var preview = PreviewNavigation.Open(published, published.StartReading(null));
        Check.That(run.Choices.Any(c => c.Id == "flight-deck.explored.action") && run.Choices.Any(c => c.Id == "approach") &&
            run.Choices.All(c => c.Id != "flight-deck.followed-up.action"), "a prepared scene offers its first exploration and a way onward");
        run = await reader.ChooseAsync(run.Id,run.Revision,"flight-deck.explored.action");
        preview = await PreviewNavigation.AdvanceAsync(published, preview, null, "what can she hear", () => writer);
        Check.That(run.History[^1].Text == "I lean closer. The dial hardly moves." && run.History[^1].Text == preview.Moments[^1].Text &&
            run.Choices.Any(c => c.Id == "flight-deck.followed-up.action"), "click and chat use the same prepared prose and earn the same sequel");
        run = await reader.CustomAsync(run.Id, run.Revision, "listen for the next click");
        run = await reader.CustomAsync(run.Id, run.Revision, "pick up the data crystal");
        run = await reader.CustomAsync(run.Id, run.Revision, "leave the data crystal on the console");
        Check.That(run.History[^1].Text == "I leave the data crystal on the console." && run.Inventory.All(i => !i.Contains("crystal")),
            "an edition voices its own physical action while the engine records actual custody");
        run = await reader.CustomAsync(run.Id, run.Revision, "pick up the data crystal from the console");
        Check.That(run.History[^1].Text == "I take the data crystal back from the console." && run.Inventory.Contains("data crystal") &&
            provider.Calls == 0, "prepared side turns, menus and ordinary object receipts are immediately playable without model requests");

        provider.Reply = (instruction,input) =>
        {
            if (input.TryGetProperty("context", out _))
            {
                Check.That(provider.LastModel == "test/reasoning" && input.GetProperty("passage").GetString() == "A hush. I let it stand.",
                    "the independent reasoning model receives the actual proposed side scene");
                return """{"opening":true,"choices":[true]}""";
            }
            Check.That(instruction.Contains("source language") && input.GetProperty("style").GetProperty("voice").GetProperty("rhythm").GetString() == "One short observation per sentence." &&
                input.GetProperty("baseline").GetString() == published.Scene("flight-deck").Passage &&
                !input.GetRawText().Contains("I leave the console in Chen's hands.", StringComparison.Ordinal), "new dialogue sees the book's voice, current passage and eligible labels, without unpublished outcomes");
            if (input.GetProperty("request").GetString() == "could she say a little more")
            {
                var match = input.GetProperty("eligibleActions").EnumerateArray().Single(e => e.GetProperty("label").GetString() == "Wait for the second click");
                return JsonSerializer.Serialize(new { action = match.GetProperty("id").GetString() });
            }
            return """{"accepted":true,"objectChanges":[],"title":"Listen by the door","location":"By the door","passage":"A hush. I let it stand.","choices":[{"label":"Listen","outcome":"Something ticks."}]}""";
        };
        var before=preview;
        try
        {
            await PreviewNavigation.AdvanceAsync(published,preview,null,"could she say a little more",()=>writer);
            throw new InvalidOperationException("The model silently performed an unrelated action.");
        }
        catch (Numa.Core.ClarificationNeeded question)
        {
            Check.That(question.Options.Single()=="Wait for the second click" && provider.Calls==1,
                "an uncertain interpretation offers the eligible label for confirmation");
            preview=await PreviewNavigation.AdvanceAsync(published,preview,null,question.Options.Single(),()=>null);
        }
        Check.That(preview.State.Revision==before.State.Revision+1 && preview.Moments[^1].Text == "One click. Then another." &&
            provider.Calls==1,"only the confirmed choice applies, without a second lookup");
        await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(run.Id,run.Revision,
            "ask about the quiet on the other side of the door"),"a missing listener cannot be invented by the prose model");
        run = await reader.CustomAsync(run.Id, run.Revision, "consider the quiet on the other side of the door");
        Check.That(run.History[^1].Text == "A hush. I let it stand." && provider.Calls == 3 && provider.LastModel == "test/reasoning",
            "an unforeseen reflection receives one voice-guided composition and a separate continuity check");
        run = await reader.ChooseAsync(run.Id, run.Revision, "detour-0");
        run = await reader.CustomAsync(run.Id, run.Revision, "return");
        Check.That(run.KnownFacts.Contains("Something ticks.") && (await reader.GetAsync(run.Id)).Minute == run.Minute &&
            provider.Calls == 3, "the generated text, its local memory and return are reused without a second composition");
    }
}
