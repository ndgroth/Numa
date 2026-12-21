using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PossessionBrowserChecks
{
    internal static ReadingView Sample()
    {
        var notes = new ViewpointNotes([new(0, "Inn", 1, "Breakfast", 0), new(1, "Station", 2, "Train", 4),
            new(3, "Café", 3, "A stop", 12)], [], [], [],
            [new("Blue ticket · on the table", 3), new("Unseen item", 2), new("Green ticket · in the case", 1)],
            [], [], [], ["The ribbon is on the desk."]);
        return new(Guid.NewGuid(), 3, "journey", "The journey", "A stop", "Café", 3, 12, null, false,
            [], [], [], Enumerable.Range(0, 4).Select(n => new HistoryCard(n, "Journey", "Private branch", n)).ToArray(), [],
            [..Enumerable.Range(1, 34).Select(n => $"Parcel {n}"), "Émilie’s key"])
        {
            Notes = new(() => notes), ChapterLabels = ["I", "II", "III"],
            Passages = [new(() => []), new(() => Enumerable.Range(1, 9)
                .Select(n => new PassageBlock($"Platform {n}.", (n - 1) * 2)).ToArray()),
                new(() => throw new InvalidOperationException("Decoded an unrelated viewpoint.")),
                new(() => throw new InvalidOperationException("Decoded the uncut page."))],
            SourceSegments = [new([new("I leave it.", 0), new("Later surprise.", 3)], null, [])]
        };
    }

    private static async Task PlacementAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-possessions-");
        try
        {
            var book = UnseenIntentHarbour.Edition(false);
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName, book);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, false);
            var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("harbour"), writer, menus);
            var view = await reader.StartAsync(book.Id);
            view = await reader.CustomAsync(view.Id, view.Revision, "Pick up the ribbon from the desk");
            view = await reader.CustomAsync(view.Id, view.Revision, "Leave the ribbon on the shelf");
            var left = view.Notes!.Value;
            Check.That(left.Placements.Single() is { Turn: 2, Text: "ribbon · on the shelf" } &&
                left.Nearby.Contains("The ribbon is on the shelf."), "tie a placement to its observed turn and surface");
            view = await reader.CustomAsync(view.Id, view.Revision, "Retrieve the ribbon from the shelf");
            var taken = (await reader.GetAsync(view.Id)).Notes!.Value;
            Check.That(taken.Placements.Count == 0 && !taken.Nearby.Any(x => x.Contains("ribbon")) &&
                view.Inventory.Contains("ribbon") && provider.Calls == 0,
                "picking the item up clears the placement and current sighting, including on reload");
        }
        finally { temp.Delete(true); }
    }

    internal static async Task RunAsync()
    {
        var view = Sample();
        var browser = new PossessionBrowser(view, 0, 3);
        Check.That(browser.Matches.Length == 38 && browser.PageCount == 4 &&
            browser.Rows.Count() == 12 && browser.Locations.SequenceEqual(["Café", "Station"]) &&
            view.Passages.All(p => !p.IsValueCreated), "collect only viewpoint entries and defer decoding");
        browser.Move(99);
        Check.That(browser.Page == 3 && browser.Rows.Select(e => e.Visit?.Turn).SequenceEqual([3, 1]),
            "the last page keeps both placement visits after the first 32 items");
        browser.Query = "emilie's key";
        browser.Filter();
        Check.That(browser.Page == 0 && browser.Rows.Single().Text == "Émilie’s key",
            "search every item with accents and apostrophe variants");
        browser.Clear();
        browser.Location = "Café";
        browser.Query = "ticket";
        browser.Filter();
        var cafe = browser.Rows.Single();
        browser.Toggle(cafe);
        Check.That(browser.Passage.Single().Text == "I leave it." && !view.Passages[3].IsValueCreated,
            "a placement cannot expose a later paragraph");
        browser.Kind = PossessionBrowser.Group.Visible;
        browser.Query = "";
        browser.Filter();
        browser.Toggle(cafe);
        Check.That(browser.Location == "" && browser.Rows.Single().Text.Contains("ribbon") &&
            browser.Expanded == null && browser.Passage.Count == 0, "switching category clears stale visits");
        browser.Kind = PossessionBrowser.Group.Left;
        browser.Query = "case";
        browser.Filter();
        browser.Toggle(browser.Rows.Single());
        Check.That(browser.Passage.Count == 9 && view.Passages.Count(p => p.IsValueCreated) == 1,
            "open just the recorded source of a remembered placement");
        var cut = view with { SourceSegments = [new([new("Before arrival.", 0)], 1, [])],
            Notes = new(() => throw new InvalidOperationException("Accessed an unfinished scene.")) };
        Check.That(new PossessionBrowser(cut, 0, 3).Matches.Length == 0 &&
            new PossessionBrowser(view, -1, 3).Matches.Length == 0, "unfinished or invalid source sections stay closed");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<ReaderPossessions>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["View"] = view, ["SeenThrough"] = 3, ["InitialItem"] = "Émilie’s key" }));
            var html = WebUtility.HtmlDecode(result.ToHtmlString());
            Check.That(html.Contains("Émilie’s key") && html.Contains("Carried items") && html.Contains("1 entry") &&
                !html.Contains("Unseen item") && !html.Contains("Private branch") && !html.Contains("Parcel 1"),
                "an inventory link from prose focuses the selected item without leaking other placements");
        });
        await PlacementAsync();
        Console.WriteLine("Passed possession search, category and location filters, paging, passage safety and retrieval.");
    }
}
