using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StoryFormatChecks
{
    internal static async Task RunAsync()
    {
        await StoryArcChecks.RunAsync();
        var directory = Program.Fixture("station");
        var source = File.ReadAllText(Path.Combine(directory, "book.json"));
        var world = File.ReadAllBytes(Path.Combine(directory, "world.json"));
        Check.Throws<BookValidationException>(() => StoryPackage.Load(System.Text.Encoding.UTF8.GetBytes(source.Replace("\"formatVersion\": 2", "\"formatVersion\": 99")), world),
            "unknown book format versions are rejected");
        Check.Throws<BookValidationException>(() => StoryPackage.Load(System.Text.Encoding.UTF8.GetBytes(source.Replace("\"environments\": [\"flight-deck\"]", "\"environments\": [\"missing-environment\"]")), world),
            "scene environments must be declared by the story");
        var package = StoryPackage.Load(directory);
        var catalog = new BookCatalog(Path.GetDirectoryName(directory)!);
        var published = catalog.Current("station-at-dawn");
        var book = package.Book;
        var scene = book.Scenes.Single(s => s.Id == "flight-deck");
        var state = StoryEngine.Start(book);
        Check.That(book.FormatVersion == 2 && book.NarrativeStyle?.Perspective == "First person" &&
            published.Metadata.Genres.Contains("Science fiction") && published.Metadata.PriceCents == 799 &&
            scene.People.Single().Name == "Engineer Chen" && scene.People.Single().Aliases.Contains("Chen") &&
            StoryEngine.Available(book, state).Any(a => a.Id == "examine-station-window"),
            "a different genre loads the same book, character and world-module format");

        var key = IncidentalActions.ParsePickup("pick up the key")!;
        Check.That(!IncidentalActions.IsProtected(book, key) && IncidentalActions.IsProtected(new BookEdition(), key) &&
            IncidentalActions.IsLocallyPlausible(book, scene, key), "the story's policy decides whether a key is an incidental object");
        var pickup = IncidentalActions.PickUp(book, state, key);
        Check.That(pickup.Action.Passage == "I pick up the key.", "incidental prose follows the story's narrative voice");
        var takenKey = pickup.State;
        var crystal = IncidentalActions.ParsePickup("put the data crystal in my tool belt")!;
        var carried = IncidentalActions.PickUp(book, takenKey, crystal).State;
        Check.That(carried.PersonalItems.Any(item => item.Name == "data crystal" && item.Container == "tool belt") &&
            carried.Minute == state.Minute && StoryEngine.CurrentBeats(book, carried).SequenceEqual(StoryEngine.CurrentBeats(book, state)),
            "a story-defined object and container work without advancing the story beat");
        var protectedObject = IncidentalActions.ParsePickup("pick up the beacon")!;
        Check.That(IncidentalActions.IsProtected(book, protectedObject) && !IncidentalActions.CanAttempt(book, scene, carried, protectedObject),
            "the edition protects its own story-critical objects");
        var sensor = IncidentalActions.ParsePickup("pick up the sensor")!;
        var reaction = IncidentalActions.PickUp(book, state, sensor).State;
        var engineerView = new Scene { Id = "engineer-view", ViewpointId = "engineer-chen", ViewpointName = "Engineer Chen" };
        Check.That(reaction.CharacterBeliefs.Any(b => b.Kind == "captain-needs-guidance") &&
            reaction.CharacterTraits.Any(t => t.Kind == "vigilant") &&
            IncidentalActions.BeliefsFor(engineerView, reaction).Single() == "The captain may not know which instruments are connected." &&
            IncidentalActions.TraitsFor(engineerView, reaction).Single() == "More attentive when others handle instruments.",
            "a different story supplies its own character reaction, belief and trait");
        var give = StoryEngine.ResolveCustom(book, carried, "give the data crystal to Chen");
        Check.That(give is not null && StoryEngine.Available(book, carried).Any(a => a.Id == give) &&
            StoryEngine.Suggest(book, carried).Any(a => a.IsIncidental && a.Id.StartsWith("give-", StringComparison.Ordinal)),
            "a carried object can produce a contextual action for a person in a different story");
        var after = StoryEngine.Apply(book, carried, give!);
        Check.That(after.PersonalItems.Single(item => item.Name == "data crystal").HolderId == "engineer-chen" &&
            after.CharacterMemories.Any(m => m.CharacterId == "engineer-chen" && m.Kind == "received-item") &&
            after.Turns[^1].Passage == "I hand the data crystal to Engineer Chen, who takes it.",
            "the shared state model records ownership and a character's memory");

        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var (writer, _) = ProviderStub.Services(http, true);
        stub.Reply = (_, _) => """{"passage":"I watch the station."}""";
        await writer.NarrateAsync(published, state, scene.Actions[0], null, scene.Passage);
        var resolution = stub.LastInput.GetProperty("resolution");
        var style = resolution.GetProperty("style");
        Check.That(style.GetProperty("perspective").GetString() == "First person" &&
            style.GetProperty("tense").GetString() == "Present tense",
            "the prose model receives the edition's narrative style");
        var beats = resolution.GetProperty("storyBeats").EnumerateArray().ToArray();
        Check.That(beats.Length == 1 && beats[0].GetProperty("arcTitle").GetString() == "Approaching the station",
            "the model receives only the current public story beat, not private arc material");
        Check.That(!resolution.GetProperty("traits").EnumerateArray().Any(trait => trait.GetString() == "Privately uneasy about the signal") &&
            resolution.GetProperty("context").EnumerateArray().Any(text => text.GetString()!.Contains("An engineer monitoring", StringComparison.Ordinal)),
            "another character's observable description can be shared without leaking private traits");
        var engineer = StoryEngine.Apply(book, state, "follow-chen");
        var engineerScene = published.Scene(engineer.SceneId);
        await writer.NarrateAsync(published, engineer, engineerScene.Actions[0], null, engineerScene.Passage);
        Check.That(stub.LastInput.GetProperty("resolution").GetProperty("traits").EnumerateArray().Any(trait => trait.GetString() == "Privately uneasy about the signal"),
            "the same character's private traits are available in their own viewpoint");
        var (localWriter, localMenu) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var library = new ReaderLibrary(catalog, store, await store.BookOwnerAsync("station-reader", book.Id), localWriter, localMenu);
        var run = await library.StartAsync(book.Id);
        run = await library.CustomAsync(run.Id, run.Revision, "look around");
        Check.That(run.Paragraphs.Any(p => p.Contains("forward window")) && !run.Paragraphs.Any(p => p.Contains("pencil marks")),
            "looking around uses observations available in this scene without a model");
        run = await library.CustomAsync(run.Id, run.Revision, "take a key");
        var beforeStow = await store.GetAsync("station-reader", run.Id);
        run = await library.CustomAsync(run.Id, run.Revision, "put the key in my tool belt");
        var stowed = await store.GetAsync("station-reader", run.Id);
        Check.That(run.Minute == beforeStow.Save.State.Minute && stowed.Save.State.PersonalItems.Single().Id == beforeStow.Save.State.PersonalItems.Single().Id &&
            stowed.Save.State.PersonalItems.Single().Container == "tool belt", "stowing a carried item preserves its identity and story time");
        run = await library.CustomAsync(run.Id, run.Revision, "follow Chen");
        run = await library.CustomAsync(run.Id, run.Revision, "inspect the signal strip");
        Check.That(run.Paragraphs.SequenceEqual(["The signal strip bears three pencil marks."]), "a named object reveals its public description");
        run = await library.CustomAsync(run.Id, run.Revision, "inspect the amber indicator");
        Check.That(run.KnownFacts.Contains("One amber lamp blinks opposite the window."), "the inspecting character remembers the clue");
        run = await library.CustomAsync(run.Id, run.Revision, "follow the captain again");
        Check.That(!run.KnownFacts.Contains("One amber lamp blinks opposite the window."), "another viewpoint does not inherit the inspection");
        await Check.ThrowsAsync<InvalidOperationException>(() => library.CustomAsync(run.Id, run.Revision, "examine the signal strip"), "a named object cannot be observed across viewpoints");
        run = await library.CustomAsync(run.Id, run.Revision, "inspect the amber indicator");
        Check.That(run.KnownFacts.Contains("One amber lamp blinks opposite the window."), "each viewpoint can discover the same clue independently");
        Console.WriteLine("Passed the shared format with a different genre, style, objects and characters.");
    }
}
