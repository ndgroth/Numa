using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReleaseCompatibilityChecks
{
    internal static async Task RunAsync(string books)
    {
        books = Path.GetFullPath(books);
        var local = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(), Environment.CurrentDirectory);
        await using var database = new PostgresReadingStore(local);
        var catalogue = new BookCatalog(books);
        await EditionWalkthroughChecks.GoldRushAsync(catalogue);
        await WalkLongReadingAsync(catalogue, books);
        await UpgradeChecks.RunAsync();
        await BookDatabaseChecks.CheckPublishedPackageAsync(database, local);
        await ProviderAccountingChecks.RunAsync(database);
        await ReadingWindowChecks.RunAsync(rehearseRollback: true);
        await UploadClaimChecks.RunAsync(database, local);
        Console.WriteLine("Passed the release compatibility gate.");
    }

    private static async Task WalkLongReadingAsync(BookCatalog catalog, string books)
    {
        const string id = "war-and-peace";
        const string owner = "release-walkthrough";
        var book = catalog.Current(id);
        var path = Path.Combine(books, id, book.Book.Edition);
        var route = (await VirtualReaders.RunAsync(StoryPackage.Load(path))).Paths.Single(path => path.Id == "source");
        Check.That(route.Status == "passed" && route.Steps.Count > 128, "the release gate needs a complete long authored route");
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        ReaderLibrary Reader() => new(catalog, store, new TestIdentity(owner, registered: true), writer, menus);
        await store.GrantBookAsync(owner, id, default);
        var reader = Reader();
        var view = await reader.StartAsync(id, route.Scenario);
        var checkpoint = route.Steps.Count / 2;
        for (int i = 0; i < route.Steps.Count; i++)
        {
            var step = route.Steps[i];
            var part = Math.Max(0, view.SourceSegments.Count - 1);
            view = step.Kind switch
            {
                "choice" => await reader.ChooseAsync(view.Id, view.Revision, step.Input, view.SubmissionId, part),
                "custom" => await reader.CustomAsync(view.Id, view.Revision, step.Input, view.SubmissionId, sourcePart: part),
                _ => throw new InvalidDataException($"Unsupported source-route step '{step.Kind}'.")
            };
            if (i != checkpoint) continue;
            reader = Reader();
            var reloaded = await reader.GetAsync(view.Id);
            Check.That(reloaded.Revision == view.Revision && reloaded.History[^1] == view.History[^1] &&
                reloaded.Choices.SequenceEqual(view.Choices), "the long route resumes at the same passage and menu");
            view = reloaded;
        }
        Check.That(view.Ended && view.History.Count == route.Steps.Count + 1 && provider.Calls == 0,
            "the long route reaches its ending through the normal reader without provider calls");
        Console.WriteLine($"Passed {book.Book.Title} {book.Book.Edition} through the reader in {route.Steps.Count} turns.");
    }
}
