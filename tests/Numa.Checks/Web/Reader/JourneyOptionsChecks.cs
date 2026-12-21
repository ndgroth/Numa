using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class JourneyOptionsChecks
{
    internal static ReadingMap Sample()
    {
        var home = new MapPoint(48.85, 2.35);
        var east = new MapPoint(48.85, 2.36);
        var west = new MapPoint(48.85, 2.33);
        var abbey = new MapPoint(48.846, 2.35);
        return new("Canal survey", "inn", "Rae", [],
            [
                new("inn", "Inn", "lodging", home, true, "here", null),
                new("east", "East Pier", "waterfront", east, false, "available", null),
                new("abbey", "Abbey Steps", "landmark", abbey, true, "available", null),
                new("west", "West Pier", "waterfront", west, true, "available", null),
                new("lock", "North Lock", "waterfront", new(48.865, 2.35), false, "unavailable", "Closed for repairs.")
            ],
            [
                new("cab", "east", "Take the cab", "car", 1400, 5, [home, east]),
                new("tram", "east", "Board the tram", "rail", 1100, 5, [home, east]) { Timing = ["One minute to spare."] },
                new("bus", "east", "Catch the bus", "bus", 1100, 5, [home, east]),
                new("footbridge", "east", "Cross the footbridge", "walk", 850, 12, [home, east]),
                new("steps", "abbey", "Climb the steps", "walk", 600, 9, [home, abbey]),
                new("express", "west", "Take the express", "rail", 1800, 4, [home, west]),
                new("blocked", "lock", "Closed route", "bike", 10, 1, []),
                new("private", "unseen", "Secret harbour", "ferry", 1, 1, [])
            ], [new(48.84, 2.37)]);
    }

    internal static async Task RunAsync()
    {
        var map = Sample();
        var plan = new JourneyBrowser(map, travel: true);
        Check.That(plan.Kinds.SequenceEqual(["landmark", "lodging", "waterfront"]) &&
            plan.Places.Length == 5 && plan.Ranked.Length == 6 && !plan.Filtered,
            "only use known places and eligible journeys when preparing the map filters");

        plan.Visits = JourneyBrowser.VisitStatus.Unvisited;
        plan.Kind = "waterfront";
        plan.Filter();
        Check.That(plan.Places.Select(p => p.Id).SequenceEqual(["east", "lock"]) && plan.Options.Length == 4,
            "a known but blocked unvisited place remains searchable");
        var slow = plan.Options.Single(j => j.ActionId == "footbridge");
        plan.Preview(slow);
        plan.FastestOnly = true;
        plan.Filter();
        plan.Preview(slow);
        Check.That(plan.Places.Single().Id == "east" && plan.Options.Single().ActionId == "tram" &&
            plan.Selected?.Timing.Single() == "One minute to spare.",
            "break time ties by distance then edition order, keep timing and ignore stale previews");
        plan.DistanceInput = "850";
        plan.Filter();
        Check.That(plan.Selected == slow, "choose the fastest eligible route inside the inclusive distance budget");
        plan.Mode = "walk";
        plan.Minutes = 5;
        plan.Filter();
        Check.That(plan.Places.Length == 0 && plan.Selected == null, "time, mode and distance must match one journey");
        plan.Minutes = 12;
        plan.Filter();
        Check.That(plan.Selected == slow, "both time and distance limits are inclusive");
        foreach (var invalid in new[] { "-1", "1.5", "2147483648", "invalid" })
        {
            plan.DistanceInput = invalid;
            plan.Filter();
            Check.That(plan.InvalidLimit && plan.Selected == null && plan.Ranked.Length == 0,
                "an invalid budget cannot silently remove a limit or retain a travel action");
        }
        plan.DistanceInput = "0";
        plan.Filter();
        Check.That(!plan.InvalidLimit && plan.Ranked.Length == 0, "zero is a valid distance budget");

        plan.Clear();
        plan.Preview(slow);
        plan.Move(1);
        plan.Sort = JourneyBrowser.Order.Distance;
        plan.Filter();
        Check.That(plan.Page == 0 && plan.PageCount == 2 && plan.Selected == slow &&
            plan.Comparison.Select(j => j.ActionId).SequenceEqual(["steps", "footbridge", "tram", "bus"]),
            "distance sort restarts paging and preserves the exact preview");
        plan.FastestOnly = true;
        plan.Filter();
        Check.That(plan.Ranked.Select(j => j.ActionId).SequenceEqual(["steps", "tram", "express"]) && plan.PageCount == 1,
            "distance order still selects the fastest matching route per destination");
        plan.FastestOnly = false;
        plan.Sort = JourneyBrowser.Order.Destination;
        plan.Filter();
        Check.That(plan.Ranked.Select(j => j.PlaceId).SequenceEqual(["abbey", "east", "east", "east", "east", "west"]) &&
            plan.Options.Length == 4, "destination order groups routes and restoring all journeys restores alternatives");
        plan.Clear();
        Check.That(!plan.Filtered && plan.Ranked.First().ActionId == "express" && plan.Destination?.Id == "inn" &&
            plan.Selected == null && plan.Sort == JourneyBrowser.Order.Time, "clear all filters, sorting and preview");

        var shared = new JourneyBrowser(map, travel: false)
            { Visits = JourneyBrowser.VisitStatus.Visited, Kind = "waterfront" };
        shared.Filter();
        shared.Preview(slow);
        Check.That(shared.Places.Single().Id == "west" && shared.Routes.Count == 0 && shared.Selected == null,
            "read-only place filters cannot enable shared travel");
        await RenderAsync(map);
        Console.WriteLine("Passed map visits, place kinds, distance limits, comparison order and fastest eligible journeys.");
    }

    private static async Task RenderAsync(ReadingMap map)
    {
        await using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime>(new NoScript()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            static void Travel(ReadingMapJourney _) => throw new InvalidOperationException("Preview initiated travel.");
            async Task<string> View(bool travel)
            {
                var args = new Dictionary<string, object?>
                {
                    [nameof(ReaderGeography.Map)] = map with { Here = null },
                    [nameof(ReaderGeography.Busy)] = true
                };
                if (travel) args[nameof(ReaderGeography.Travel)] = EventCallback.Factory.Create<ReadingMapJourney>(new object(), Travel);
                return (await renderer.RenderComponentAsync<ReaderGeography>(ParameterView.FromDictionary(args))).ToHtmlString();
            }
            var html = await View(true);
            Check.That(html.Contains("Max distance (metres)") && html.Contains("Sort journeys by") &&
                html.Contains("Fastest per destination") && html.Contains("600 m") &&
                html.Contains("geography-trip\" type=\"button\" disabled") &&
                !html.Contains("Closed route") && !html.Contains("Secret harbour"),
                "render direct route options and disable the travel button while busy");
            var shared = await View(false);
            Check.That(shared.Contains("Visit status") && shared.Contains("Place kind") &&
                !shared.Contains("Max distance") && !shared.Contains("Sort journeys") &&
                !shared.Contains("Fastest per destination") && !shared.Contains("data-scene-request"),
                "only location filters are available on a shared map");
        });
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new NotSupportedException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new NotSupportedException();
    }
}
