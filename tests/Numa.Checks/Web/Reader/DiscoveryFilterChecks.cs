using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DiscoveryFilterChecks
{
    internal static async Task RunAsync()
    {
        const int current = 69;
        var turns = Enumerable.Range(0, current + 1);
        var visits = turns.Select(i => new RecordedVisit(i, i switch
        {
            4 => "Quay", 5 => "Old quay", 6 => "No discovery here", _ => "Jetty"
        }, i == 6 ? 3 : i is 4 or 5 ? 2 : 1, "The tide", i)).ToArray();
        var notes = new ViewpointNotes(visits, [], visits.Where(v => v.Turn != 6)
            .Select(v => new ReadingNote($"Signal {v.Turn}.", v.Turn)).ToArray(), [], [], [], [], [], [])
        {
            Accounts = [
                new(new("the gate", "The gate is shut.", 4, false, true, false, "Rae"), 4),
                new(new("the gate", "The gate is open.", 5, true, true, false, null), 5),
                new(new("the gate key", "The key is here.", 4, true, false, true, null), 4)],
            OtherObservations = ["No recorded time."]
        };
        var passages = turns.Select(i => new Lazy<IReadOnlyList<PassageBlock>>(() => i switch
        {
            current or 6 => throw new InvalidOperationException("Opened an uncut or unrelated visit."),
            4 => [new("Rae pointed at the gate.", 0)],
            _ => []
        })).ToArray();
        var view = new ReadingView(Guid.NewGuid(), current, "tide", "Tide", "Pier", "Jetty", 1, current, null, false,
            [], [], [], turns.Select(i => new HistoryCard(i, "Tide", "Hidden transition", i)).ToArray(), [], [])
        {
            Notes = new(() => notes), Passages = passages, ChapterLabels = ["I", "II", "III"],
            SourceSegments = [new([new("The horn sounds.", 0)], 2, []), new([new("Unseen signal.", 3)], null, [])]
        };
        var locked = new DiscoveryBrowser(view, 0, int.MaxValue);
        Check.That(!locked.HasVisits && locked.Chapters.Count == 0 && locked.Topics.Count == 0 &&
            locked.Locations.Count == 0, "source intervention suppresses all filter suggestions");
        var browser = new DiscoveryBrowser(view, 1, 4);
        Check.That(browser.Chapters.SequenceEqual([1, 2]) && browser.Locations.Count == 3 &&
            !browser.Locations.Contains("No discovery here") && browser.Topics.Count == 2,
            "derive unique source filters only from disclosed discoveries");
        browser.Chapter = 2;
        browser.Filter();
        Check.That(browser.Matches.Count == 5 && browser.Matches.All(e => e.Visit?.Chapter == 2),
            "a numbered source filter excludes undated notes");
        browser.Topic = "the gate";
        browser.Location = "Quay";
        browser.Query = "rae";
        browser.Kind = "conflict";
        browser.Filter();
        Check.That(browser.Matches.Single() is { Visit.Turn: 4, Topic: "the gate" },
            "combine exact metadata with speaker text and a conflicting account");
        browser.Query = browser.Kind = "";
        browser.Filter();
        Check.That(browser.Matches.Count == 1, "a partial location or topic does not match");
        browser.Clear();
        browser.OldestFirst = true;
        browser.Filter();
        Check.That(browser.Matches[0].Visit?.Turn == 0 && browser.Matches[^2].Visit?.Turn == current &&
            browser.Matches[^1].Visit == null && !passages.Any(p => p.IsValueCreated),
            "story order handles returns to earlier chapters without decoding the passages");
        browser.Clear();
        browser.WithPassage = true;
        browser.Filter();
        Check.That(browser.HasMore && browser.Matches.Single().Visit?.Turn == current &&
            browser.Passage(browser.Matches[0]).Single().Text == "The horn sounds." &&
            passages.Count(p => p.IsValueCreated) == 63, "check only the first 64 visits and clip the current paragraph");
        browser.LoadMore();
        Check.That(!browser.HasMore && browser.Matches.Count == 4 && browser.Matches.Count(e => e.Visit?.Turn == 4) == 3 &&
            browser.Matches.All(e => e.Visit?.Turn is current or 4), "keep every matching entry at the same readable visit");
        var early = new DiscoveryBrowser(view, 1, 2) { WithPassage = true, Query = "Signal 69." };
        early.Filter();
        Check.That(early.Matches.Count == 0, "never carry a later paragraph cutoff into an earlier one");
        browser.Clear();
        Check.That(!browser.Filtered && browser.Matches[0].Visit?.Turn == current && browser.Matches[^1].Visit == null,
            "clear restores the original order and all entry types");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<ReaderDiscoveries>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["View"] = view, ["Segment"] = 1, ["SeenThrough"] = 4 }));
            var html = result.ToHtmlString();
            Check.That(html.Contains("Chapter II") && !html.Contains("Chapter III") && html.Contains("Old quay") &&
                html.Contains("the gate key") && html.Contains("Only entries with a readable passage") &&
                html.Contains("Oldest first") && !html.Contains("Unseen signal") && !html.Contains("Hidden transition"),
                "render the reader's chapter labels and preserve the disclosure boundary");
        });
        Console.WriteLine("Passed discovery filters, source availability, chronology and clipped passages.");
    }
}
