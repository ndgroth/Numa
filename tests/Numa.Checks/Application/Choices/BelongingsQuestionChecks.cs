using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class BelongingsQuestionChecks
{
    internal static async Task RunAsync()
    {
        foreach (var french in new[] { false, true })
        {
            string L(string en, string fr) => french ? fr : en;
            var book = UnseenIntentHarbour.Edition(french);
            book.Validate();
            var scene = book.Scenes[0];
            var edition = new PublishedBook(book, new(), "belongings", new Dictionary<string, string>());
            var ribbon = L("ribbon", "ruban");
            var whistle = L("whistle", "sifflet");
            var bag = L("bag", "sac");
            var pocket = L("pocket", "poche");
            var copper = L("copper counter", "jeton de cuivre");
            var ivory = L("ivory counter", "jeton ivoire");
            var state = StoryEngine.Start(book) with
            {
                Minute = 12,
                PersonalItems = [
                    new(Guid.NewGuid(), ribbon, scene.ViewpointId, scene.Id, bag) { SourceId = "ribbon" },
                    new(Guid.NewGuid(), whistle, scene.ViewpointId, scene.Id) { SourceId = "whistle" },
                    new(Guid.NewGuid(), copper, scene.ViewpointId, scene.Id, bag) { SourceId = "copper" },
                    new(Guid.NewGuid(), ivory, scene.ViewpointId, scene.Id, pocket) { SourceId = "ivory" },
                    new(Guid.NewGuid(), "parasol", "ada", scene.Id, "private"),
                    new(Guid.NewGuid(), "envelope", null, scene.Id) { Placement = new("scene:office", "desk", "on") },
                    new(Guid.NewGuid(), "sugar", null, scene.Id) { Consumed = true }
                ]
            };

            var start = PreviewNavigation.Open(edition, state);
            async Task<string> Ask(string question)
            {
                var result = await PreviewNavigation.AdvanceAsync(edition, start, null, question,
                    () => throw new InvalidOperationException($"Unexpected provider for {question}"));
                var text = result.Moments[^1].Text;
                Check.That(result.State.Minute == 12 && result.State.Turns.Single().ActionId == "observe-surroundings" &&
                    result.State.PersonalItems.SequenceEqual(state.PersonalItems) &&
                    !text.Contains("parasol") && !text.Contains("private") && !text.Contains("envelope") && !text.Contains("sugar"),
                    "inventory checks preserve time and custody and report accessible items only for " + question);
                return text;
            }

            var held = await Ask(L("What am I holding?", "Qu’ai-je en main ?"));
            Check.That(held.Contains(whistle) && !held.Contains(ribbon) && !held.Contains(bag),
                "held items exclude stored objects");
            var stored = await Ask(L("What have I stored?", "Qu’ai-je rangé ?"));
            Check.That(stored.Contains($"{bag} · {ribbon}") && stored.Contains($"{pocket} · {ivory}") &&
                !stored.Contains(whistle), "stored items include their personal containers");
            var containers = await Ask(L("Which containers am I using?", "Quels rangements est-ce que j’utilise ?"));
            Check.That(containers.Split(bag).Length == 2 && containers.Contains(pocket) && !containers.Contains(copper) &&
                !containers.Contains(ribbon), "used containers appear once and omit the contents");
            var yes = await Ask(L("Am I carrying the ribbon?", "Ai-je le ruban sur moi ?"));
            Check.That(yes.Contains(L("Yes", "Oui")) && yes.Contains(ribbon) && !yes.Contains(bag),
                "a possession question confirms the matching object");
            var where = await Ask(L("Where am I carrying the ribbon?", "Où ai-je rangé le ruban ?"));
            Check.That(where.Contains($"{bag} · {ribbon}") && !where.Contains(pocket),
                "search within accessible storage");
            var outside = await Ask(L("Where am I carrying my whistle?", "Où ai-je rangé mon sifflet ?"));
            Check.That(outside.Contains(whistle) && !outside.Contains(bag) && !outside.Contains(pocket),
                "an object outside storage gets no invented container");
            var unclear = await Ask(L("Where am I carrying the counter?", "Où ai-je rangé le jeton ?"));
            Check.That(unclear.Contains(copper) && unclear.Contains(ivory) && unclear.Contains(L("Several", "Plusieurs")),
                "an ambiguous noun shows the matches without choosing a location");
            var absent = await Ask(L("Am I carrying a parasol?", "Ai-je un parasol sur moi ?"));
            Check.That(absent.Contains(L("No match", "Aucune correspondance")) &&
                absent == await Ask(L("Am I carrying a striped ribbon?", "Ai-je un ruban rayé sur moi ?")),
                "another person's private item and an unmatched qualifier reveal equally little");
            Check.That((await Ask(L("What am I carrying?", "Qu’ai-je sur moi ?"))).Contains(whistle) &&
                (await Ask(L("What’s in my pocket?", "Qu’y a-t-il dans ma poche ?"))).Contains(ivory),
                "retain whole inventory and single-container checks");
            var faithful = state with { Directives = [new(0, scene.ViewpointId, "freedom", "faithful")] };
            Check.That(SceneObservation.TryObserve(book, new(), faithful, "What am I holding?") == null &&
                SceneObservation.TryObserve(book, new(), state, "Am I carrying the ribbon and whistle?") == null,
                "respect reading freedom and do not silently reduce a compound question to one item");
        }
        await RestrictedStorageAsync();
        Console.WriteLine("Passed bilingual held items, storage, containers, possession and location checks with zero elapsed time.");
    }

    private static async Task RestrictedStorageAsync()
    {
        var book = new BookEdition
        {
            Id = "ridge", Edition = "1.0", FormatVersion = 12, Title = "Ridge", Description = "A climb.",
            Author = "Writer", Cover = "cover.png", StartScene = "cliff", AllowIncidentalItems = true, IncidentalPolicy = new(),
            NarrativeStyle = new() { Perspective = "First person", Tense = "Present", Tone = "Quiet" },
            Scenes = [
                new() { Id = "cliff", Title = "Ledge", Location = "Ridge", ViewpointName = "Sam",
                    Passage = "The ledge is narrow.", Capabilities = new() { CanUseStorage = false },
                    Actions = [new() { Id = "climb", Label = "Climb", Passage = "I reach the top.", To = "summit" }] },
                new() { Id = "summit", Title = "Summit", Location = "Ridge", Passage = "I am safe.", Ending = true }
            ]
        };
        var state = StoryEngine.Start(book) with
        {
            PersonalItems = [
                new(Guid.NewGuid(), "red key", "protagonist", "cliff", "satchel"),
                .. Enumerable.Range(1, 6).Select(i => new PersonalItem(Guid.NewGuid(), $"tag {i} key", "protagonist", "cliff"))
            ]
        };
        var edition = new PublishedBook(book, new(), "ridge", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(edition, state);
        Task<SavedRun> Ask(string question) => PreviewNavigation.AdvanceAsync(edition, start, null, question,
            () => throw new InvalidDataException("A storage restriction reached a provider."));
        var ambiguous = (await Ask("Where am I carrying the key?")).Moments[^1].Text;
        Check.That(!ambiguous.Contains("red key") && !ambiguous.Contains("satchel") &&
            ambiguous.Split("tag ").Length == StoryEngine.MaximumSuggestions + 1,
            "older books can look up held objects without leaking restricted storage or listing too many alternatives");
        var hidden = (await Ask("Am I carrying the red key?")).Moments[^1].Text;
        Check.That(hidden.Contains("No match") && !hidden.Contains("red key"),
            "a restricted item remains undisclosed even when the name is exact");
        await Check.ThrowsAsync<InvalidOperationException>(() => Ask("What have I stored?"), "respect storage access");
        await Check.ThrowsAsync<InvalidOperationException>(() => Ask("Où ai-je rangé mes affaires ?"), "protect container names");
        var temp = Directory.CreateTempSubdirectory("numa-limited-storage-");
        try
        {
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName, book);
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, false);
            var reader = new ReaderLibrary(catalog, store, new TestIdentity("climber"), writer, menus);
            var published = catalog.Current(book.Id);
            await store.WriteAsync("climber", published, PreviewNavigation.Open(published, state), null);
            var view = await reader.GetAsync(state.Id);
            Check.That(view.Inventory.Count == 6 && !view.Inventory.Contains("red key"),
                "the notebook observes the same storage restriction as the action box");
        }
        finally { temp.Delete(true); }
    }
}
