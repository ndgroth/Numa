using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class BookReviewChecks
{
    internal static async Task RoutesAsync(string folder)
    {
        var catalog = new BookCatalog(folder);
        var edition = catalog.Latest.Single();
        var book = edition.Book;
        await RouteComparisonChecks.RunAsync(edition);
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Numa:Studio:PlaytestBook"] = book.Id;
        await using var app = builder.Build();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var workspace = new StudioWorkspace(builder.Configuration, app.Services, app.Lifetime);
        var playtest = new PlaytestEdition(builder.Configuration, new StoredEditorial(new Dictionary<string, byte[]>()));
        playtest.Load(CatalogStorageChecks.ReadPackages(folder, catalog));
        ReviewModel Page() => new(workspace, cache, playtest);
        var profiles = RouteReview.Profiles(book).ToArray();
        var index = Page();
        Check.That(await index.OnGetAsync(book.Id, "routes", null, null) is PageResult && index.CanPlay &&
            index.Total == profiles.Length && index.Records.Count == Math.Min(index.Total, ReviewModel.PageSize),
            "Book Review lists every character in the stored edition with bounded rendering");
        var last = Page();
        await last.OnGetAsync(book.Id, "routes", null, null, int.MaxValue);
        Check.That(last.Batch == index.Batches && last.Records.Count + (last.Batch - 1) * ReviewModel.PageSize == index.Total,
            "the last page contains the remainder of the route list");
        var missing = Page();
        await missing.OnGetAsync(book.Id, "routes", "No scene choices", null);
        Check.That(missing.Total == profiles.Count(p => p.DistinctChoices == 0),
            "the no-choice filter agrees with the full compiled inventory");

        var candidates = profiles.Where(p => p.PairedScenes > 0).Take(256).ToArray();
        var review = new List<(string Role, string Name, int Scenes, int Chapter, int Steps)>();
        int played = 0, distinct = 0, earned = 0;
        foreach (var route in candidates)
        {
            var pair = await MatchedHistory.TryRouteAsync(edition, route.Id, null, null, default);
            if (pair == null)
            {
                Console.WriteLine($"No eligible pair in opening window for {route.Id}. Scene count {route.Scenes.Length}.");
                continue;
            }
            Check.That(pair.Role == route.Id && pair.Result.Reloaded && pair.First.Id != pair.Second.Id &&
                pair.Result.Steps.Count <= MatchedHistory.CallbackDepth + 1,
                $"Comparison for {route.Id} returned {pair.Role}, restored {pair.Result.Reloaded}, " +
                $"separate actions {pair.First.Id != pair.Second.Id}, shared steps {pair.Result.Steps.Count - 1}.");
            if (played++ == 0)
            {
                var compare = Page();
                compare.CompareRole = route.Id;
                await compare.OnGetAsync(book.Id, "routes", route.Id, pair.Chapter);
                Check.That(compare.ComparisonMessage == null && compare.Records.Any(record => record.Id == route.Id),
                    "the stored edition can compare a filtered route");
            }
            if (pair.Result.FirstVisible != null) distinct++;
            else review.Add((route.Id, route.Name, route.Scenes.Length, pair.Chapter, pair.Result.Steps.Count - 1));
            if (pair.Result.Opportunity is { Applied: true, Rejected: true }) earned++;
        }
        foreach (var row in review.OrderByDescending(row => row.Steps).ThenByDescending(row => row.Scenes)
            .ThenBy(row => row.Role, StringComparer.Ordinal).Take(5))
            Console.WriteLine($"Review {row.Name} ({row.Role}) in chapter {row.Chapter}. " +
                $"No measured difference across {row.Steps} common steps on a route with {row.Scenes} scenes.");
        Console.WriteLine($"Passed {book.Title} {book.Edition} route review. {profiles.Length} routes, " +
            $"{missing.Total} without scene choices, {played}/{candidates.Length} first pairs played, " +
            $"{distinct} visible differences and {earned} verified exclusive opportunities.");
    }

    internal static async Task RunAsync(string books)
    {
        var root = Directory.CreateTempSubdirectory("numa-book-review-");
        try
        {
            var builder = WebApplication.CreateBuilder();
            builder.Configuration["Numa:Studio:Path"] = root.FullName;
            builder.Configuration["Numa:Studio:PlaytestBook"] = "gold-rush";
            builder.Services.AddSingleton<SpeechReview>();
            await using var app = builder.Build();
            using var cache = new MemoryCache(new MemoryCacheOptions());
            var gate = Program.IncludeGateChecks("BookReviewChecks gate event and original notes");
            var rootEdition = gate ? Program.HistoricalGoldRushPath(books) : Program.LatestBookPath("gold-rush", books);
            var authored = new BookCatalog(rootEdition);
            var editorial = new StoredEditorial(new Dictionary<string,byte[]>
            {
                ["arc.json"] = gate ? File.ReadAllBytes(Path.Combine(rootEdition,"arc.json"))
                    : System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        edition = authored.Current("gold-rush").Book.Edition,
                        chapters = new[] { new { chapter = 64, title = "Stored chapter notes" } }
                    }),
                ["references.json"] = File.ReadAllBytes(Path.Combine(rootEdition,"references.json")),
                ["manuscript.md"] = "### Chapter 74: Stored source\nA paragraph kept in the source snapshot."u8.ToArray()
            });
            var playtest = new PlaytestEdition(builder.Configuration,editorial);
            playtest.Load(CatalogStorageChecks.ReadPackages(rootEdition,authored));
            var workspace = new StudioWorkspace(builder.Configuration, app.Services, app.Lifetime);
            ReviewModel Review() => new(workspace, cache, playtest)
            {
                PageContext = new PageContext { HttpContext = new DefaultHttpContext { RequestServices = app.Services } }
            };

            var overview = Review();
            Check.That(await overview.OnGetAsync("gold-rush", "overview", null, null) is PageResult && overview.CanPlay &&
                overview.Edition == playtest.Current?.Book.Edition, "review uses the same validated edition as the primary playtest");

            if (gate)
            {
                var events = Review();
                Check.That(await events.OnGetAsync("gold-rush", "events", "graham-seats-gate-catch", null) is PageResult &&
                    events.Records.Any(record => record.Id == "graham-seats-gate-catch" && record.Fields.Any(field => field.Label == "Delay in story minutes" && field.Value == "3")),
                    "review exposes the authored event and its engine timing");
            }

            var progression = Review();
            Check.That(await progression.OnGetAsync("gold-rush", "progression", null, 64) is PageResult &&
                progression.Records.All(record => record.Chapters.Contains(64)) &&
                progression.Records.Any(record => record.Kind.StartsWith("Manuscript notes", StringComparison.Ordinal)) &&
                progression.Records.Any(record => record.Kind == "Playable scene"), "chapter filters preserve both source notes and playable scenes");

            var lastPage = Review();
            await lastPage.OnGetAsync("gold-rush", "progression", null, null, int.MaxValue);
            Check.That(lastPage.Batches > 1 && lastPage.Batch == lastPage.Batches &&
                lastPage.Records.Count is > 0 and <= ReviewModel.PageSize, "review pagination clamps out-of-range requests");
            Check.That(await Review().OnGetAsync("../gold-rush", null, null, null) is NotFoundResult,
                "only a configured book or editorial project resolves in Book Review");
            var speech = Review();
            Check.That(await speech.OnGetAsync("gold-rush", "speech", null, null) is PageResult &&
                speech.Total > 0 && speech.Records.Count <= ReviewModel.PageSize && !speech.UsesSpeechModel &&
                speech.Records.All(record => record.Evidence.Any(evidence => evidence.Quote!.Contains(record.Summary!))),
                "published Nika speaker review displays bounded source evidence with baseline ordering");
            var fromSnapshot = Review();
            await fromSnapshot.OnGetAsync("gold-rush","overview",null,null,sourceChapter:74);
            Check.That(fromSnapshot.SourceText?.Text == "A paragraph kept in the source snapshot.",
                "source review reads the stored manuscript rather than following the original path");
        }
        finally { root.Delete(recursive: false); }
    }

    internal sealed class StoredEditorial(IReadOnlyDictionary<string,byte[]> files) : IEditionEditorialFiles
    {
        public Task<byte[]?> EditorialFileAsync(string bookId,string edition,string name,CancellationToken token) =>
            Task.FromResult(files.GetValueOrDefault(name));
    }
}
