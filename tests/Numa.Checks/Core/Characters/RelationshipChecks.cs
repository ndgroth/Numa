using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RelationshipChecks
{
    internal static void RunGoldRush(PublishedBook edition)
    {
        var book = edition.Book;
        var optional = new Dictionary<int, string[]>
        {
            [16] = ["copy-old-number"], [25] = ["remember-bus-edge"], [26] = ["replay-kitchen-message"],
            [28] = ["sketch-gate-note", "write-gate-note"], [31] = ["use-gate-sketch", "use-gate-words"],
            [39] = ["talk-about-cuff-pin", "thank-mavis-quietly"], [50] = ["fill-in-numbering-note"],
            [53] = ["ask-about-paint", "listen-to-mavis-today"]
        };
        // Walk both variations and a third reading that skips them all.
        for (int path = 0; path < 3; path++)
        {
            var state = edition.StartReading(null) with { SceneId = "baseline-16" };
            for (int chapter = 16; chapter <= 53; chapter++)
            {
                var next = StoryEngine.Available(book, state).First(a => a.To == $"baseline-{chapter:D2}-after");
                state = StoryEngine.Apply(book, state, next.Id);
                if (optional.TryGetValue(chapter, out var variants) && path < 2)
                {
                    if (variants.Length == 2 && chapter is 31 or 53)
                        Check.That(!StoryEngine.Available(book, state).Any(a => a.Id == variants[1 - path]),
                            "the response from the other relationship path is unavailable");
                    state = StoryEngine.Apply(book, state, variants[Math.Min(variants.Length - 1, path)]);
                    Check.That(state.SceneId == next.To, "the relationship choice preserves its place in the manuscript");
                }
                state = StoryEngine.Apply(book, state, $"continue-{chapter:D2}");
                if (state.SceneId == "silk-blouse") state = StoryEngine.Apply(book, state, "silk-blouse-1");
                if (state.SceneId == "julian-coat") state = StoryEngine.Apply(book, state, "julian-coat-1");
            }
            Check.That(state.SceneId == "baseline-54", "taking or skipping each handover and cleaner's counter choice keeps the main path open");
        }
    }

    internal static async Task RunAsync()
    {
        EmotionalContinuityChecks.Run();
        var catalog = new BookCatalog(Program.Fixture());
        var published = catalog.Current("station-at-dawn");
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var library = new ReaderLibrary(catalog, store, await store.BookOwnerAsync("station-reader", published.Book.Id), writer, menus);

        var run = await library.StartAsync(published.Book.Id);
        run = await library.CustomAsync(run.Id, run.Revision, "Let the handover call go unanswered");
        var beforeRepair = run.History.Count - 1;
        var state = (await store.GetAsync("station-reader", run.Id)).Save.State;
        Check.That(!FactVisibility.ForPrompt(published.Book, published.Scene(state.SceneId), state).Any(f => f.Relationship is not null),
            "Vega cannot read Chen's private assessment in provider context");
        run = await library.CustomAsync(run.Id, run.Revision, "Read the handover back to Chen");
        run = await library.CustomAsync(run.Id, run.Revision, "follow Chen");
        const string trust = "I trust Vega to cover the console while I am away.";
        const string doubt = "I want to hear Vega confirm the transfer before I leave the console.";
        Check.That(run.KnownFacts.Contains(trust) && !run.KnownFacts.Contains(doubt), "a new disposition replaces the earlier state");
        await Check.ThrowsAsync<InvalidOperationException>(() => library.CustomAsync(run.Id, run.Revision, "step away"),
            "an internal identifier cannot decide whom to leave in charge");
        run = await library.CustomAsync(run.Id, run.Revision, "Leave the console in Vega's hands");
        Check.That(!run.KnownFacts.Contains(trust), "returning to Vega conceals Chen's private assessment");

        var fork = await library.ForkAsync(run.Id, beforeRepair);
        fork = await library.CustomAsync(fork.Id, fork.Revision, "follow Chen");
        Check.That(fork.KnownFacts.Contains(doubt) && !fork.KnownFacts.Contains(trust), "a fork recovers the relationship at that turn");
        await Check.ThrowsAsync<InvalidOperationException>(() => library.CustomAsync(fork.Id, fork.Revision, "Leave the console in Vega's hands"),
            "the earlier relationship has a different playable outcome");
        var fixture = Program.Fixture("station");
        var invalid = StoryPackage.Load(fixture).Book;
        invalid.Scenarios[0].InitialFacts.AddRange(["chen-doubts-handover", "chen-trusts-handover"]);
        Check.Throws<BookValidationException>(invalid.Validate, "a scenario cannot open with conflicting relationship states");
        Console.WriteLine("Passed changing relationships, viewpoint disclosure, conditional actions and forked history.");
    }
}
