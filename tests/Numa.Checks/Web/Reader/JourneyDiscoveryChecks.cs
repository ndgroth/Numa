using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class JourneyDiscoveryChecks
{
    internal static async Task RunAsync()
    {
        var home = new MapPoint(48.85, 2.35);
        var cafe = new MapPoint(48.86, 2.35);
        var dock = new MapPoint(48.85, 2.36);
        var map = new ReadingMap("Harbour survey", "inn", "Rae", [],
            [
                new("dock", "East Pier", "landmark", dock, false, "available", null),
                new("cafe", "Café d’été", "café", cafe, true, "available", null),
                new("inn", "Inn", "lodging", home, true, "here", null),
                new("gate", "Old Gate", "landmark", new(48.87, 2.36), true, "unavailable", "Closed for repairs."),
                new("mill", "Mill", "landmark", new(48.84, 2.36), false, "no-route", null)
            ],
            [
                new("footbridge", "dock", "Cross the bridge", "walk", 850, 12, [home, dock]),
                new("lane", "cafe", "Take the lane", "walk", 1200, 15, [home, cafe]),
                new("taxi", "dock", "Hail a cab", "car", 1450, 5, [home, dock]),
                new("bus", "cafe", "Catch the bus", "bus", 1650, 9, [home, cafe]) { Timing = ["Two minutes to spare."] },
                new("tram", "dock", "Board the tram", "rail", 1050, 7, [home, dock]),
                new("sealed", "gate", "Closed route", "bike", 100, 1, []),
                new("private", "unseen", "Secret harbour", "ferry", 200, 2, [])
            ], [new(48.84, 2.37)]);
        var plan = new JourneyBrowser(map, travel: true);
        Check.That(plan.Places.Length == 5 && plan.Destination?.Id == "inn" && plan.Selected == null &&
            plan.Modes.SequenceEqual(["bus", "car", "rail", "walk"]) &&
            plan.Ranked.Select(j => j.Minutes).SequenceEqual([5, 7, 9, 12, 15]),
            "compare only disclosed, usable journeys across places and modes, fastest first");
        Check.That(plan.Comparison.Count() == StoryEngine.MaximumSuggestions && plan.PageCount == 2,
            "limit the route preview page to the normal suggestion count");
        plan.Move(int.MaxValue);
        var lane = plan.Comparison.Single();
        plan.Preview(lane);
        Check.That(plan.Destination?.Id == "cafe" && plan.Options.Length == 2 && plan.Selected == lane,
            "selecting a slower route previews that exact action at the matching destination");
        plan.Query = "  CAFE  ";
        plan.Filter();
        Check.That(plan.Page == 0 && plan.Places.Single().Id == "cafe" && plan.Selected == lane,
            "name search folds accents and case while preserving a matching preview");
        plan.Mode = "bus";
        plan.Minutes = 9;
        plan.Filter();
        plan.Preview(lane);
        plan.ChoosePlace("dock");
        plan.ChoosePlace("unseen", marker: true);
        Check.That(plan.Selected?.ActionId == "bus" && plan.Selected.Timing.Single() == "Two minutes to spare." &&
            plan.Options.Length == 1 && plan.Ranked.Length == 1,
            "use an inclusive budget, retain timing and reject stale lists, previews and unknown markers");
        plan.Minutes = 8;
        plan.Filter();
        Check.That(plan.Places.Length == 0 && plan.Selected == null && plan.Destination == null,
            "no matching journey clears the previous route");
        plan.ChoosePlace("gate", marker: true);
        Check.That(!plan.Filtered && plan.Destination?.Timing == "Closed for repairs." && plan.Selected == null,
            "a known marker can leave the search but cannot open a blocked journey");
        plan.Reachable = true;
        plan.Filter();
        Check.That(plan.Places.Select(p => p.Id).SequenceEqual(["cafe", "dock"]),
            "reachable destinations exclude current, blocked and disconnected places");
        plan.Mode = "walk";
        plan.Minutes = 12;
        plan.Filter();
        Check.That(plan.Places.Single().Id == "dock" && plan.Selected?.ActionId == "footbridge",
            "mode and duration must match the same route");
        plan.Minutes = 0;
        plan.Filter();
        Check.That(plan.Ranked.Length == 0, "a zero-minute budget is distinct from no limit");
        plan.Clear();
        plan.Query = "Secret";
        plan.Filter();
        Check.That(plan.Places.Length == 0 && !plan.SameMap(map with { Journeys = [] }, true) &&
            !plan.SameMap(map, false) && plan.SameMap(map with { Readers = [new("inn", "Kit", null, false)] }, true),
            "never search unpublished labels, invalidate changed permissions and retain searches on reader updates");

        await Render(map);
        Console.WriteLine("Passed map discovery, reachability, travel filters, route comparison and read-only sharing.");
    }

    private static async Task Render(ReadingMap map)
    {
        await using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime>(new NoScript()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var travels = 0;
            async Task<string> View(ReadingMap model, bool travel)
            {
                var args = new Dictionary<string, object?> { [nameof(ReaderGeography.Map)] = model };
                if (travel) args[nameof(ReaderGeography.Travel)] = EventCallback.Factory.Create<ReadingMapJourney>(
                    new object(), _ => { travels++; });
                return (await renderer.RenderComponentAsync<ReaderGeography>(ParameterView.FromDictionary(args))).ToHtmlString();
            }
            var single = await View(map, true);
            Check.That(single.Contains("Reachable only") && single.Contains("Travel mode") && single.Contains("Max travel minutes") &&
                single.Contains("Compare journeys") && !single.Contains("Secret harbour") && !single.Contains("Closed route") &&
                !single.Contains("geography-trip"), "compare journeys at the origin without revealing hidden or blocked actions");
            var away = await View(map with { Here = null }, true);
            Check.That(away.Contains("Two minutes to spare.") && away.Split("data-scene-request").Length == 2 && travels == 0,
                "multiple previews leave a single explicit travel action and never start a trip");
            var shared = await View(map, false);
            Check.That(shared.Contains("Find a place") && !shared.Contains("Reachable only") && !shared.Contains("Travel mode") &&
                !shared.Contains("Max travel minutes") && !shared.Contains("Compare journeys") && !shared.Contains("data-scene-request"),
                "shared maps offer place search without journey controls");
        });
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new NotSupportedException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new NotSupportedException();
    }
}
