using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class VisitHistoryChecks
{
    internal static async Task RunAsync()
    {
        const string quay = "King\u2019s Quay";
        string?[] names = ["Harbour", "Harbour", "Harbour", "Long way", "Bridge", quay,
            "Harbour", "Arch", quay, "Harbour", null, "Loft", "Grotto", "Harbour"];
        var view = Fixture(names);
        var history = new VisitHistory(view, 1);
        var harbour = history.Here!;
        Check.That(history.Selected == harbour && harbour.First.Turn == 0 && harbour.Last.Turn == 13 &&
            harbour.Stays.Count == 4 && harbour.Stays[0].Last.Turn == 2 &&
            harbour.Observations is [{ Turn: 1 }] && history.Chapters.SequenceEqual([1, 2, 3]) &&
            history.Search("", 2).Single() == harbour && !history.Search("", 99).Any(),
            "a chapter inside a continuous stay counts for filtering, without turning idle turns into visits");
        Check.That(history.Search("").ElementAt(1).Name == "Grotto" &&
            history.Search("", order: VisitHistory.Order.MostVisits).ElementAt(1).Name == quay &&
            history.Search("", order: VisitHistory.Order.Name).First().Name == "Arch",
            "the visited place index supports recent visits, frequency and alphabetical order");
        var destination = history.Search(" KING'S   quay ", 3).Single();
        history.Select(destination);
        Check.That(history.Route.Select(p => p.Name).SequenceEqual(["Harbour", "Arch", quay]) &&
            history.Connections.Single(link => link.Place == harbour) is { Incoming: false, Outgoing: true },
            "the shortest directed chain wins over a longer path and a one-way connection in reverse");
        var arch = history.Route[1];
        history.Select(arch);
        history.Select(arch);
        history.Back();
        Check.That(history.Selected == destination && history.Previous == harbour &&
            history.Route[1] == arch, "Back restores the previous place and route without repeated selections");
        history.Back();
        history.Back();
        Check.That(history.Selected == harbour && history.Previous == null &&
            !history.Connections.Any(link => link.Place.Name == "Loft"), "a missing viewpoint turn cannot draw a connection");
        history.Select(history.Search("loft").Single());
        Check.That(history.Route.Count == 0 && history.Connections.Single().Place.Name == "Grotto",
            "a disconnected place stays available for inspection without inventing a route");
        var another = new VisitHistory(view, 1, "Harbour");
        another.Select(destination);
        Check.That(another.Selected == another.Here && another.Previous == null &&
            new VisitHistory(view, 0).Count == 0 && new VisitHistory(view, 2).Count == 0 &&
            new VisitHistory(view with { Personas = [new("choose", "Reader", [], null, 1)] }, 1).Count == 0,
            "stale selections, intervention boundaries and the viewpoint picker cannot expose visits");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Render(ReadingView reading, string target)
            {
                var result = await renderer.RenderComponentAsync<ReaderMap>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { [nameof(ReaderMap.View)] = reading,
                        [nameof(ReaderMap.Segment)] = 1, [nameof(ReaderMap.InitialPlace)] = target }));
                return System.Net.WebUtility.HtmlDecode(result.ToHtmlString());
            }
            var html = await Render(view, quay);
            Check.That(html.Contains("Historical route from Harbour") && html.Contains("2 steps") &&
                html.Contains("Arch") && html.Contains("2 visits") && html.Contains("First visit") &&
                !html.Contains("data-scene-request") && !html.Contains("Hidden"),
                "the rendered historical route and arrival counts disclose no hidden text or travel actions");
            var corridor = Fixture([.. Enumerable.Range(0, 100).Select(i => $"Stop {i}"), "Stop 0"]);
            var longRoute = await Render(corridor, "Stop 99");
            Check.That(longRoute.Contains("99 steps") && longRoute.Contains("Page 1") &&
                longRoute.Contains("Stop 5") && !longRoute.Contains("Stop 12"),
                "long routes reveal just one page of stops at a time");
        });
        Console.WriteLine("Passed visited chapter filters, place ordering, arrivals, directed historical routes and map navigation.");
    }

    private static ReadingView Fixture(string?[] names)
    {
        var visits = names.Index().Where(pair => pair.Item != null).Select(pair =>
            new RecordedVisit(pair.Index, pair.Item!, Math.Min(pair.Index + 1, 3), "In town", pair.Index)).ToArray();
        var notes = new ViewpointNotes(visits, [], [new("Lamp", 1), new("Hidden observation", 10)], [], [], [], [], [], []);
        return new(Guid.NewGuid(), names.Length - 1, "port", "Port", "Home", names[^1]!, 3, 60, null, false,
            [], [], [], names.Index().Select(pair => new HistoryCard(pair.Index, "Town", "Hidden transition", pair.Index)).ToArray(), [], [])
        {
            Notes = new(() => notes),
            SourceSegments = [new([new("Pause.", 0)], 1, []), new([new("Hidden prose.", 1)], null, [])]
        };
    }
}
