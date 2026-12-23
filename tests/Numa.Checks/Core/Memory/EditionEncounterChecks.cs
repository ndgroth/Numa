using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EditionEncounterChecks
{
    // All identifiers and labels are independent of Studio's usual conventions.
    private const string Detail = "Deux étincelles traversent la verrière.";
    private static StoryPackage Load(string detail = Detail, bool visible = true, bool unlocked = true,
        bool collide = false)
    {
        var scene = new Scene
        {
            Id = "entry", ViewpointId = "guide", ViewpointName = "Ali", Title = "Puits", Location = "Puits", Chapter = 1, Passage = detail,
            Actions = [
                new() { Id = "leave", Label = "Descendre", Passage = "La descente commence.", To = "middle", Quiet = true },
                new() { Id = "retain", Label = "Retenir ce signe", Passage = "Le signe reste en mémoire.", To = "middle",
                    Quiet = true, Add = ["light", "pending"], Requires = unlocked ? [] : ["permit"] }
            ]
        };
        if (collide) scene.Actions.Add(new() { Id = "consider-retain", Label = "Accéder au toit",
            Passage = "La voie est libre.", Requires = ["permit"] });
        var book = new BookEdition
        {
            Id = "glass", Edition = "1.0", Title = "Verre", Author = "Writer", Cover = "cover.png",
            Description = "La traversée.", StartScene = scene.Id,
            Facts = [
                new() { Id = "light", Kind = "knowledge", Label = detail, KnownTo = ["guide"], ReaderVisible = visible },
                new() { Id = "pending", Kind = "event", Label = "Une occasion" },
                new() { Id = "permit", Kind = "event", Label = "Une autorisation" }
            ],
            Scenes = [scene,
                new() { Id = "middle", Chapter = 2, ViewpointId = "guide", ViewpointName = "Ali", Title = "Passage", Location = "Galerie",
                    Passage = "La galerie est sombre.", Actions = [
                        new() { Id = "cross", Label = "Traverser", Passage = "Une lueur.", To = "exit" }
                    ] },
                new() { Id = "exit", Chapter = 3, ViewpointId = "guide", ViewpointName = "Ali", Title = "Sortie", Location = "Quai",
                    Passage = "La cloche sonne.", Actions = [
                        new() { Id = "link", Label = "Revoir le signe", Passage = detail,
                            Requires = ["pending"], Remove = ["pending"], Quiet = true },
                        new() { Id = "finish", Label = "Partir", Passage = "Au revoir.", To = "end", Quiet = true }
                    ] },
                new() { Id = "end", Chapter = 3, ViewpointId = "guide", ViewpointName = "Ali", Title = "Fin", Location = "Quai",
                    Passage = "Fin.", Ending = true }]
        };
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book, JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    internal static void Run()
    {
        var package = Load();
        var book = package.Book;
        var start = package.StartReading();
        var pause = StoryEngine.Suggest(book, start).Single(EncounterMemory.IsReflection);
        Check.That(pause.Passage == Detail && StoryEngine.ResolveCustom(book, start, pause.Label) == pause.Id,
            "a quiet pair uses the current edition's fact, independently of IDs and authored language");
        var paused = Reload(StoryEngine.Apply(book, start, pause.Id));
        var keep = StoryEngine.Suggest(book, paused).Single(EncounterMemory.IsReflection);
        Check.That(keep is { Id: "retain", Label: "Retenir ce signe" } && paused.Facts.Count == 0,
            "the edition's actual choice and its original label survive a pause");
        var kept = StoryEngine.Apply(book, paused, keep.Id);
        var bypass = StoryEngine.Apply(book, paused, "leave");
        var later = Reload(StoryEngine.Apply(book, kept, "cross"));
        var skipped = StoryEngine.Apply(book, bypass, "cross");
        var recall = StoryEngine.Suggest(book, later).Single(EncounterMemory.IsReflection);
        Check.That(recall is { Id: "link", Label: "Revoir le signe", Passage: Detail } &&
            StoryEngine.ResolveCustom(book, later, recall.Label) == recall.Id &&
            StoryEngine.ResolveCustom(book, skipped, recall.Label) == null &&
            StoryEngine.ResolveCustom(book, kept, recall.Label) == null,
            "only the earned decision appears at its actual later destination");
        foreach (var other in new[] { skipped, later with { Facts = ["pending"] }, StoryEngine.Apply(book, later, recall.Id) })
            Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, other, recall.Id),
                "a skipped, incomplete or used invitation cannot be forced");
        var note = StoryEngine.Suggest(book, skipped).Single(a => a.RememberPassage);
        var written = Reload(StoryEngine.Apply(book, skipped, note.Id));
        Check.That(written.CharacterMemories.Single().Item == "La cloche sonne." &&
            !written.Facts.Contains("light") && !StoryEngine.Available(book, written).Any(a => a.RememberPassage) &&
            StoryEngine.Apply(book, written, "finish").SceneId == "end",
            "an opaque final link permits an optional local memory without granting the skipped evidence");
        foreach (var other in new[] { Load(visible: false), Load(unlocked: false), Load(collide: true) })
            Check.That(!StoryEngine.Available(other.Book, other.StartReading()).Any(a => a.Id == pause.Id),
                "an unavailable or ambiguous choice stays unavailable");
        var different = Load("Une corde traverse le puits.");
        Check.That(StoryEngine.Suggest(different.Book, different.StartReading()).Single(EncounterMemory.IsReflection)
            .Passage != Detail, "identical IDs in independent editions never share evidence");
        Console.WriteLine("Passed arbitrary action IDs, cited decisions, blocked choices, later recall and isolated replays.");
    }

    internal static void QuietRoutes(PublishedBook edition)
    {
        var book = edition.Book;
        int routes = 0, offered = 0, recorded = 0;
        foreach (var route in RouteReview.Profiles(book).Where(r => r.DistinctChoices == 0))
        {
            if (book.Scenarios.FirstOrDefault(s => s.Scene == route.Scenes[0].Id) is not { } entry) continue;
            var state = edition.StartReading(entry.Id);
            routes++;
            bool seen = false;
            for (int step = 0; step < route.Scenes.Length; step++)
            {
                var scene = book.FindScene(state.SceneId)!;
                var menu = StoryEngine.Suggest(book, state);
                seen |= menu.Any(EncounterMemory.IsReflection);
                if (menu.FirstOrDefault(a => a.RememberPassage) is { } note)
                {
                    var written = Reload(StoryEngine.Apply(book, state, note.Id));
                    var memory = written.CharacterMemories.Last(m => m.SceneId == scene.Id && m.Kind == "observed-detail");
                    Check.That(memory.CharacterId == scene.ViewpointId && memory.Item == SceneContinuity.Passage(scene, state) &&
                        written.Facts.SequenceEqual(state.Facts) && written.SceneId == state.SceneId && written.Minute == state.Minute &&
                        !StoryEngine.Available(book, written).Any(a => a.RememberPassage) &&
                        StoryEngine.ResolveCustom(book, state, note.Label) == note.Id &&
                        StoryEngine.Available(book, written).Any(ReadingControls.Continue),
                        "recording the current moment preserves navigation without advancing or touching story facts");
                    recorded++;
                }
                var bypass = StoryEngine.Available(book, state).FirstOrDefault(ReadingControls.Continue);
                if (bypass?.To == null || book.FindScene(bypass.To)!.Ending) break;
                state = StoryEngine.Apply(book, state, bypass.Id);
            }
            if (seen) offered++;
        }
        Check.That(routes > 0 && recorded > 0, "exercise independent quiet scenes in the current publication");
        Console.WriteLine($"Passed live decisions on {offered}/{routes} routes without authored choices, including {recorded} final memories.");
    }
}
