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
        await Program.LaunchChecksAsync();
        var local = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(), Environment.CurrentDirectory);
        await using var database = new PostgresReadingStore(local);
        var catalogue = new BookCatalog(books);
        await EditionWalkthroughChecks.GoldRushAsync(catalogue);
        var shared = catalogue.Current(Program.NikaId);
        await SharedReadingChecks.CheckRoleChangesAsync(catalogue, shared,
            shared.SharedStories.First(story => story.IsChapterReading && story.Roles.Length >= 3), local);
        await WalkLongReadingAsync(catalogue, books);
        await UpgradeChecks.RunAsync();
        await BookDatabaseChecks.CheckPublishedPackageAsync(database, local);
        await SalesAsync();
        await ReadingWindowChecks.RunAsync(rehearseRollback: true);
        await ReaderLoadChecks.RunAsync(readers: 16, turns: 4);
        await UploadClaimChecks.RunAsync(database, local);
        Console.WriteLine("Passed the release compatibility gate.");
    }

    internal static async Task SalesAsync()
    {
        var local = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(), Environment.CurrentDirectory);
        await using var database = new PostgresReadingStore(local);
        await ProviderAccountingChecks.RunAsync(database, local);
        await ReaderAccessChecks.CheckLoginAsync(database, local);
        await MarketplaceChecks.SettlementAsync(database, local);
        await AiCreditChecks.RunAsync(database, local);
    }

    private static async Task WalkLongReadingAsync(BookCatalog catalog, string books)
    {
        const string owner = "release-walkthrough";
        var book = catalog.Latest.OrderByDescending(b => b.TotalChapters).ThenBy(b => b.Book.Id, StringComparer.Ordinal).First();
        var id = book.Book.Id;
        var package = book.Package ?? StoryPackage.Load(Program.LatestBookPath(id, books));
        var route = (await VirtualReaders.RunAsync(package)).Paths.Single(path => path.Id == "source");
        Check.That(route.Status == "passed" && route.Steps.Count >= Math.Clamp(book.TotalChapters - 1, 2, 129),
            "the longest current publication needs a complete authored route with a reload checkpoint");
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
