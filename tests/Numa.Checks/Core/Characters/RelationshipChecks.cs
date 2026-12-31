using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RelationshipChecks
{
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
