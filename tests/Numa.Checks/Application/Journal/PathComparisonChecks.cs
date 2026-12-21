using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PathComparisonChecks
{
    internal static void GoldRush(ReadingView current, ReadingView other, int split)
    {
        var comparison = new PathComparison(current, other, split);
        comparison.Find(PathSearch.FirstDifference);
        Check.That(comparison.Turn == split + 1 && comparison.Current?.Title != comparison.Other?.Title &&
            comparison.Differences.HasFlag(PathDifference.Decision),
            "Karla's two departure decisions are the first divergence");
        comparison.Select(current.History.Count - 1);
        Check.That(comparison.Current?.Chapter == 30 && comparison.Other == null &&
            comparison.Cause(true)?.Turn == split + 1 && comparison.Cause(false) == null &&
            comparison.Passage(true, 0, 0, cause: true).Count > 0 &&
            comparison.Passage(false, 0, int.MaxValue, cause: true).Count == 0,
            "only Karla's recalled message can reopen the originating departure choice after reload");
        Console.WriteLine("Passed Gold Rush split, earlier decision and callback isolation across saved paths.");
    }

    internal static async Task RunAsync()
    {
        static ReadingView Fixture(bool extra)
        {
            int last = extra ? 32 : 31;
            var history = Enumerable.Range(0, last + 1).Select(i =>
            {
                var chapter = i >= last - 1 ? 2 : 1;
                var pov = extra && i == 30 ? "Kit" : "Rae";
                var title = extra && i == 28 ? "Hide the bell" : "Ring the bell";
                return new HistoryCard(i, title, $"Private {extra} {i}", i + (extra && i >= 28 ? 4 : 0),
                    chapter, pov) { EarlierChoiceTurn = i == last - 1 ? extra ? 28 : 27 : null };
            }).ToArray();
            var passages = history.Select(card => new Lazy<IReadOnlyList<PassageBlock>>(() =>
                card.Index == last ? throw new InvalidOperationException("Decoded an incomplete last passage.") :
                [new(extra && card.Index == 26 ? "A gull cries." : $"Bell {card.Index}.", 0)])).ToArray();
            return new(Guid.NewGuid(), last, "tide", "Tide", "A harbour", "Quay", 2, history[^1].Minute,
                null, false, [], [], [], history, [], [])
            {
                Passages = passages,
                SourceSegments = [new([new("The horn sounds.", 0)], 3, []), new([new("Unseen signal.", 3)], null, [])]
            };
        }

        var current = Fixture(false);
        var other = Fixture(true);
        var pair = new PathComparison(current, other, 1);
        pair.Find(PathSearch.FirstDifference);
        Check.That(pair.Pending == PathSearch.FirstDifference && pair.Turn == 2 &&
            !other.Passages[26].IsValueCreated, "bounded comparison pauses before decoding the next window");
        pair.Continue();
        Check.That(pair.Turn == 26 && pair.Pending == null && !current.Passages[27].IsValueCreated &&
            pair.Differences == PathDifference.Passage,
            "identical decisions with different public outcomes count, hidden raw text does not");
        pair.Find(PathSearch.LaterDifference);
        Check.That(pair.Turn == 28 && pair.Current?.ElapsedMinutes == 27 && pair.Other?.ElapsedMinutes == 31,
            "skip a matching turn and compare elapsed time from the actual split");
        pair.Find(PathSearch.EarlierDifference);
        Check.That(pair.Turn == 26, "find the previous different outcome");
        pair.Find(PathSearch.FirstDifference, PathDifference.Time);
        Check.That(pair.Pending == PathSearch.FirstDifference, "a filtered search can span several windows");
        pair.Continue();
        Check.That(pair.Turn == 28 && pair.Differences.HasFlag(PathDifference.Time),
            "continuing a search preserves its filter and skips a passage-only change");
        pair.Select(30);
        pair.Find(PathSearch.MatchChapter);
        Check.That(pair.Turn == 30 && pair.OtherTurn == 31 && pair.Current?.Viewpoint == pair.Other?.Viewpoint &&
            pair.Cause(true)?.Turn == 27 && pair.Cause(false)?.Title == "Hide the bell" &&
            pair.Passage(true, 0, 0, cause: true).Single().Text == "Bell 27." &&
            pair.Passage(false, 0, 0, cause: true).Single().Text == "Bell 28.",
            "match the chapter despite an extra action, preserving each path's own cause");
        await Render(pair, current, other);
        pair.SelectOther(29);
        Check.That(pair.Turn == 30 && pair.OtherTurn == 29 && pair.Status == null,
            "moving one path leaves the active path in place");

        var early = other.History.Select(c => c.Index == 2 ? c with { Chapter = 2, Viewpoint = "Rae" } :
            c with { Chapter = 1 }).ToArray();
        var longMatch = new PathComparison(current, other with { History = early }, 1);
        longMatch.Select(30);
        longMatch.Find(PathSearch.MatchChapter);
        Check.That(longMatch.Pending == PathSearch.MatchChapter, "matching a distant chapter uses bounded windows");
        longMatch.Continue();
        Check.That(longMatch.OtherTurn == 2, "resume finds the nearest remaining choice");

        early[2] = early[2] with { Chapter = 1 };
        early[29] = early[29] with { Chapter = 2 };
        early[31] = early[31] with { Chapter = 2 };
        var tied = new PathComparison(current, other with { History = early }, 1);
        tied.Select(30);
        tied.Find(PathSearch.MatchChapter);
        Check.That(tied.OtherTurn == 29, "equal distances choose the earlier matching decision");

        pair.Select(31);
        Check.That(pair.Passage(true, 1, 3).Single().Text == "The horn sounds." &&
            pair.Passage(true, 0, int.MaxValue).Count == 1 && pair.Passage(true, 1, 2).Count == 0,
            "the active branch respects source cuts and the current page");
        pair.Select(32);
        Check.That(pair.Current == null && pair.Passage(false, 1, int.MaxValue).Count == 0 &&
            !other.Passages[^1].IsValueCreated && !current.Passages[^1].IsValueCreated,
            "an unmatched turn cannot expose the other path's latest unverified prose");
        pair = new(current, other, null);
        Check.That(pair.Turn == 0 && pair.Current?.ElapsedMinutes == null && pair.Other?.ElapsedMinutes == null,
            "independent starts have no shared clock");
        Check.Throws<InvalidOperationException>(() => new PathComparison(current, other with { BookId = "elsewhere" }, 0),
            "block unrelated books");
        Console.WriteLine("Passed path difference navigation, chapter matching, elapsed time, linked choices and disclosure.");
    }

    private static async Task Render(PathComparison comparison, ReadingView current, ReadingView other)
    {
        await using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime>(new NoScript()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<PathComparisonPanel>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(PathComparisonPanel.View)] = current, [nameof(PathComparisonPanel.Other)] = other,
                    [nameof(PathComparisonPanel.CurrentName)] = "Bell", [nameof(PathComparisonPanel.OtherName)] = "Ferry",
                    [nameof(PathComparisonPanel.Comparison)] = comparison
                }));
            var html = result.ToHtmlString();
            Check.That(html.Contains("First difference") && html.Contains("Compare same turn") &&
                html.Contains("Earlier on this path") && html.Contains("Find differences in") && html.Contains("Differences in") &&
                html.Contains("Ferry took 5 min longer") && html.Contains("turn 27") && html.Contains("turn 28") &&
                html.Contains("Bell 30.") && html.Contains("Bell 31.") && !html.Contains("Private") && !html.Contains("Unseen"),
                "render both completed visits with separate choices and a relative clock");
        });
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new NotSupportedException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new NotSupportedException();
    }
}
