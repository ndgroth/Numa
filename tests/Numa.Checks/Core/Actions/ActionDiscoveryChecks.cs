using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ActionDiscoveryChecks
{
    internal static async Task GoldRushAsync(PublishedBook published)
    {
        const string label = "Test the barrow’s balance";
        var registered = published.Book.Scenes.Single(s => s.Chapter == 14 && s.ViewpointName == "Graham" &&
            s.Possessions.Any(item => item.Name == "barrow"));
        var actual = published.StartReading("as-" + registered.ViewpointId);
        static Reading AtWork(BookEdition book, Reading state, Scene scene)
        {
            for (int i = 0; i < 6 && state.SceneId != scene.Id; i++)
            {
                var moves = StoryEngine.Available(book, state);
                var onward = moves.FirstOrDefault(ReadingControls.Continue) ??
                    moves.First(a => a.To != null && book.FindScene(a.To)?.ViewpointId == scene.ViewpointId);
                state = StoryEngine.Apply(book, state, onward.Id);
            }
            Check.That(state.SceneId == scene.Id, "reach the active character in the chapter");
            return state;
        }
        var original = AtWork(published.Book, actual, registered);
        var authored = StoryEngine.Available(published.Book, original).Single(a => a.Label == label);
        Check.That(authored.SourceUse is { Discovered: false }, "an existing method stays authoritative and occurs once");

        // Only this scene's evidence and custody go into the isolated test.
        // Leave out all authored item methods and capability labels.
        var sample = Book(new Scene
        {
            Id = "work", Title = registered.Title, Location = registered.Location, Passage = registered.Passage,
            ViewpointId = registered.ViewpointId, ViewpointName = registered.ViewpointName,
            Possessions = [..registered.Possessions],
            Actions = [new() { Id = "onward", Label = "Continue", Passage = "Onward.", To = "end" }]
        });
        var at = StoryEngine.Start(sample);
        var automatic = StoryEngine.Suggest(sample, at).Single(a => a.Label == label);
        Check.That(automatic.SourceUse is { Discovered: true } && automatic.SourceUse.ItemId == authored.SourceUse!.ItemId &&
            StoryEngine.ResolveCustom(sample, at, "Test the balance of the barrow") == automatic.Id,
            "the barrow action can be discovered from the actual passage and custody alone");
        var tried = StoryEngine.Apply(sample, at, automatic.Id);
        Check.That(tried.Minute == at.Minute + 1 && tried.Facts.SequenceEqual(at.Facts) &&
            tried.CharacterMemories.Any(m => m.TriggerActionId == automatic.Id && m.Item == automatic.SourceUse!.InferenceEvidence) &&
            !StoryEngine.Available(sample, tried).Any(a => a.Id == automatic.Id) &&
            StoryEngine.Available(sample, at).Any(a => a.Id == automatic.Id), "local observations persist only on the chosen branch");

        var wheel = published.Book.Scenes.Single(s => !s.Ending && s.Chapter == 11 &&
            s.Possessions.Any(p => p.Name == "pram" && p.HolderId == s.ViewpointId));
        var state = published.StartReading("as-" + wheel.ViewpointId);
        var method = StoryEngine.Suggest(published.Book, state).Single(a => a.SourceUse?.Discovered == true);
        var view = PreviewNavigation.Open(published, state);
        var local = await PreviewNavigation.AdvanceAsync(published, view, null, method.Label, () => null);
        Check.That(method.Label.Contains("front wheel") && local.State.Turns[^1].ActionId == method.Id &&
            local.State.PersonalItems.SequenceEqual(state.PersonalItems) &&
            StoryEngine.ResolveCustom(published.Book, original, method.Label) == null, "an unconfigured actor can inspect the particular part she felt catch");
        Console.WriteLine("Passed Nika discovery from Graham’s unconfigured scene, authored precedence and a second live viewpoint.");
    }

    private static BookEdition Book(Scene scene) => new()
    {
        FormatVersion = 7, Id = "studio-test", Edition = "1.0", Title = "The Crossing", Author = "Author",
        Description = "A workbench.", Cover = "cover.png", StartScene = scene.Id, IncidentalPolicy = new(),
        NarrativeStyle = new() { Tense = "Past", Tone = "Quiet", Perspective = "Third person" },
        Scenes = [scene,new() { Id = "end", Title = "Outside", Location = "Ridge", Passage = "Outside.", Ending = true }]
    };

    internal static void Run()
    {
        const string line = "Yori rested the mint axel on its runners.";
        Scene SceneFor(string text = line, string holder = "yori", bool blocked = false, bool sparse = false) => new()
        {
            Id = "studio", Title = "Studio", Location = "Dome", Passage = text,
            ViewpointId = "yori", ViewpointName = "Yori", Possessions = sparse ? [] : [new("axel", "mint axel", holder)],
            Capabilities = blocked ? new() { Limits = ["Cannot manipulate the mint axel."] } : null,
            Actions = [new() { Id = "leave", Label = "Leave", Passage = "Leaving.", To = "end" }]
        };
        var book = Book(SceneFor());
        var state = StoryEngine.Start(book);
        var test = StoryEngine.Suggest(book,state).Single(a => a.SourceUse?.Discovered == true);
        var plain = Book(SceneFor(sparse: true));
        var first = StoryEngine.Start(plain);
        var local = StoryEngine.Suggest(plain, first).Single(a => a.Label == test.Label);
        var after = StoryEngine.Apply(plain, first, local.Id);
        Check.That(after.PersonalItems.Count == 0 && after.Facts.Count == 0 &&
            after.CharacterMemories.Single().Item == line && StoryEngine.ResolveCustom(plain, after, local.Label) == null,
            "a self-contained unregistered placement allows a local observation without creating an inventory item");
        foreach (var observation in new[] { "The mint axel was steady.", "The mint axel was lopsided." })
        {
            var report = Book(SceneFor(line + " " + observation));
            var initial = StoryEngine.Start(report);
            var method = StoryEngine.Suggest(report, initial).Single(a => a.Label == test.Label);
            var observed = StoryEngine.Apply(report, initial, method.Id);
            Check.That(observed.Turns.Single().Passage.EndsWith(observation, StringComparison.Ordinal) &&
                observed.CharacterMemories.Single().Item == observation &&
                !ReadingConcepts.CanInfer(report, report.Scenes[0], initial, method),
                "the same check can establish different source observations without consulting a model");
        }
        var held = state.PersonalItems.Single();
        foreach (var unavailable in new[] {
            state with { PersonalItems = [] }, state with { PersonalItems = [held with { HolderId = "someone" }] },
            state with { PersonalItems = [held with { Container = "pack" }] },
            state with { PersonalItems = [held with { Consumed = true, HolderId = null }] },
            state with { PersonalItems = [held, held with { Id = Guid.NewGuid() }] },
            state with { Directives = [new(0, "yori", "freedom", "faithful")] },
            state with { ItemConditions = new Dictionary<string,string> { ["axel"] = "fractured" } }
        })
        {
            Check.That(StoryEngine.ResolveCustom(book, unavailable, test.Label) == null, "cannot act on a stale object");
            Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, unavailable, test.Id),
                "a once-valid action must be checked again");
        }
        foreach (var scene in new[] { SceneFor(blocked: true), SceneFor(line + " " + line),
            SceneFor("Yori never rested the mint axel on its runners."), SceneFor("“" + line + "”"),
            SceneFor("If Yori rested the mint axel on its runners, it might slip."),
            SceneFor("Mira rested the mint axel on its runners."), SceneFor("Yori saw the mint axel.") })
        {
            var other = Book(scene);
            Check.That(StoryEngine.ResolveCustom(other, StoryEngine.Start(other), test.Label) == null,
                "no inference from negation, quotation, ambiguity or another actor");
        }
        Console.WriteLine("Passed unconfigured methods, loss of custody, invalidation, ambiguity and privacy.");
    }
}
