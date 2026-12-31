using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class JournalPathChecks
{
    internal static async Task RunAsync()
    {
        static ReadingPathHead PathAt(int turns, ReadingPathHead? parent = null, int? cut = null) =>
            new(Guid.NewGuid(), parent?.Id, cut, turns, "Scene", "Action");
        var root = PathAt(23);
        var first = PathAt(17, root, 12);
        var sibling = PathAt(20, root, 8);
        var earlier = PathAt(5, first, 3);
        var independent = PathAt(8);
        var orphan = PathAt(4, PathAt(12), 1);
        var all = new[] { first, earlier, root, sibling, independent, orphan };
        var map = ReadingPaths.Arrange(first.Id, all);
        JournalPath Node(ReadingPathHead head) => map.Nodes.Single(node => node.Id == head.Id);
        Check.That(Node(root).SharedTurn == 12 && Node(first).ParentNumber == Node(root).Number &&
            Node(sibling).SharedTurn == 8 && Node(earlier).SharedTurn == 3 && Node(earlier).Depth == 2,
            "a branch can split before its own parent's split and compare with a sibling");
        Check.That(Node(independent).SharedTurn == null && Node(orphan).ParentNumber == null,
            "separate starts and missing parents do not create imaginary links");
        map = ReadingPaths.Arrange(earlier.Id, all);
        Check.That(Node(root).SharedTurn == 3 && Node(sibling).SharedTurn == 3,
            "the first cut along both paths bounds their shared turns");
        Check.Throws<KeyNotFoundException>(() => ReadingPaths.Arrange(Guid.NewGuid(), all),
            "a missing or unowned anchor returns no tree");
        var view = new ReadingView(first.Id, 0, "book", "Title", "Chapter", "Place", 1, 0, null,
            false, [], [], [], [new(0, "Opening", "Public then private", 0)], [], [])
        {
            SourceSegments = [new([new("Public", 0)], 1, []), new([new("Private", 1)], null, [])],
            Passages = [new(() => throw new InvalidOperationException("Unfiltered passage requested."))]
        };
        Check.That(ReadingPaths.VisiblePassage(view, 0).Single().Text == "Public" &&
            ReadingPaths.VisiblePassage(view, 0, 1).Count == 2,
            "comparison reveals only the active passage segments and defaults another path to its first");
        if (Environment.GetEnvironmentVariable("NUMA_CHECK_LOCAL_POSTGRES") == "1")
            await CheckStorageAsync();
        Console.WriteLine("Passed journal branch relationships, shared turns and passage disclosure.");
    }

    private static async Task CheckStorageAsync()
    {
        var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(), Environment.CurrentDirectory);
        await using var db = new PostgresReadingStore(connection);
        var catalog = new BookCatalog(Program.LatestBookPath(Program.NikaId));
        var book = catalog.Current(Program.NikaId);
        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var (writer, menus) = ProviderStub.Services(http, false);
        var owner = "journal-paths-" + Guid.NewGuid().ToString("N");
        var library = new ReaderLibrary(catalog, db, new TestIdentity(owner), writer, menus);
        var max = book.Book.Characters.Single(person => person.Name == "Max Morrow");
        var initial = PreviewNavigation.Open(book, book.StartReading("as-" + max.Id));
        var ids = new List<Guid>();
        try
        {
            await db.WriteAsync(owner, book, initial, null);
            ids.Add(initial.State.Id);
            var original = await library.GetAsync(initial.State.Id);
            for (int i = 0; i < 16; i++)
                original = await library.CustomAsync(original.Id, original.Revision, "wait 1 minute", original.SubmissionId);
            var branch = await library.ForkAsync(original.Id, 2);
            ids.Add(branch.Id);
            branch = await library.CustomAsync(branch.Id, branch.Revision, "wait 2 minutes", branch.SubmissionId);
            var tree = await library.PathsAsync(branch.Id, CancellationToken.None);
            var parent = tree.Nodes.Single(node => node.Id == original.Id);
            var child = tree.Nodes.Single(node => node.Id == branch.Id);
            Check.That(tree.Nodes.Count == 2 && parent.Turns == 16 && child.Turns == 3 &&
                child.ForkTurn == 2 && child.ParentNumber == parent.Number && parent.SharedTurn == 2 &&
                child.Action == branch.History[3].Title && parent.Action == original.History[16].Title,
                "inline and segmented Nika saves share one branch map and public action labels");
            Check.That((await db.PathHeadsAsync(owner + "-else", original.Id, 10, CancellationToken.None)).Count == 0,
                "another owner cannot see the map");
            await using var services = new ServiceCollection().AddLogging().AddSingleton(library).BuildServiceProvider();
            await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var component = await renderer.RenderComponentAsync<JournalPaths>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { [nameof(JournalPaths.View)] = branch }));
                var html = component.ToHtmlString();
                Check.That(html.Contains("From path 1") && html.Contains("Turn 2") &&
                    html.Contains("aria-current=\"true\"") && html.Contains("Compare paths"),
                    "the journal renders nested links, the split turn and the current reading");
            });
            var reread = await library.GetAsync(original.Id);
            Check.That(reread.Revision == original.Revision && reread.History.SequenceEqual(original.History) &&
                reread.Minute != branch.Minute && stub.Calls == 0,
                "forking and comparing keep the original journal and clock and never call a provider");
        }
        finally
        {
            foreach (var id in ids) await db.DeleteAsync(owner, id);
        }
        Console.WriteLine("Passed PostgreSQL branch map, independent outcomes and owner checks.");
    }
}
