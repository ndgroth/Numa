using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ActionDiscoveryChecks
{
    internal static async Task GoldRushAsync(PublishedBook published)
    {
        const string label = "Test the barrow’s balance";
        var book = published.Book;
        var registered = book.Scenes.Single(s => s.Possessions.Any(item => item.Name == "barrow" &&
            item.HolderId == s.ViewpointId) && s.ItemUses?.Any(u => u.Label == label) == true);
        Reading AtWork(Scene scene)
        {
            var scenario = NikaPlaytest.Opening(published, scene.ViewpointName!);
            var state = published.StartReading(scenario.Id);
            for (int i = 0; i < published.TotalChapters && state.SceneId != scene.Id; i++)
            {
                var onward = StoryEngine.Available(book, state).FirstOrDefault(ReadingControls.Continue) ??
                    StoryEngine.Suggest(book, state).First(a => a.To is { } to && to != state.SceneId &&
                        published.Scene(to).ViewpointId == scene.ViewpointId);
                state = StoryEngine.Apply(book, state, onward.Id);
            }
            Check.That(state.SceneId == scene.Id, $"reach {scene.ViewpointName} in chapter {scene.Chapter}");
            return state;
        }
        var original = AtWork(registered);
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
        // The text uses the actor's short name, while the viewpoint uses their full name.
        sample.Characters.Add(book.Characters.Single(c => c.Id == registered.ViewpointId));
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

        var room = book.Scenes.Single(s => s.ViewpointName == NikaPlaytest.Karla &&
            s.InitialPlacements.Any(p => p.Surface == "dressing table"));
        var state = AtWork(room);
        var method = StoryEngine.Suggest(book, state).Single(a => a.SourceUse?.Discovered == true);
        var placed = room.InitialPlacements.Single(p => p.Id == method.SourceUse!.ItemId);
        var view = PreviewNavigation.Open(published, state);
        var local = await PreviewNavigation.AdvanceAsync(published, view, null, method.Label, () => null);
        var inspected = local.State.PersonalItems.Single(i => i.SourceId == placed.Id);
        Check.That(method.Label.Contains(placed.Surface, StringComparison.Ordinal) && local.State.Turns[^1].ActionId == method.Id &&
            inspected.HolderId == null && inspected.Placement?.Surface == placed.Surface &&
            local.State.PersonalItems.Where(i => i.SourceId != placed.Id).SequenceEqual(state.PersonalItems) &&
            StoryEngine.ResolveCustom(book, original, method.Label) == null,
            "Karla can inspect the placed item without picking it up, and Graham cannot use her method");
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
        var wheel = Book(new Scene
        {
            Id = "lane", Title = "The crossing", Location = "Lane", ViewpointId = "nora", ViewpointName = "Nora",
            Passage = "Nora pushed the pram and felt its front wheel catch.", Possessions = [new("carriage", "pram", "nora")],
            Actions = [new() { Id = "cross", Label = "Cross the lane", Passage = "Across.", To = "end" }]
        });
        var lane = StoryEngine.Start(wheel);
        var check = StoryEngine.Suggest(wheel, lane).Single(a => a.SourceUse?.Discovered == true);
        Check.That(check.Label.Contains("front wheel", StringComparison.Ordinal) &&
            StoryEngine.ResolveCustom(wheel, lane, "Check the front wheel of the pram") == check.Id &&
            StoryEngine.Apply(wheel, lane, check.Id).PersonalItems.SequenceEqual(lane.PersonalItems),
            "a felt obstruction identifies the particular part of a held object without changing custody");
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
