using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SharedHistoryChecks
{
    internal static SharedView Harbour()
    {
        var card = new SharedBook("jetty", "A harbour", "1.0", "Along the pier", ["Iris", "Lee"], "",
            "fixture", ["iris", "lee"], 1);
        var log = Enumerable.Range(1, 13).Select(i =>
            new SharedJournalEntry($"Visit {i}", [$"Landing {i}"], null)).ToArray();
        log[^1] = new("The bell", ["Below deck.", "A pilot’s  horn.", "The pilot's horn again."], "Strike twice")
            { FirstPage = new(1, 12, 0) };
        return new SharedView(card, 0, false, false, false, 17, 13, "Arrival", false, false,
            new(), [], true, 4, "Live passage", ["A distant boat.", "On the quay."],
            ["Uncommitted choice"], log, [new(Guid.NewGuid(), 13, 1, false, "Friend message")], [], true)
        {
            Memories = [new("Old pier · Iris · Page 2", ["The seal was unbroken."], null) { FirstPage = new(0, 4, 1) }],
            MarkVersion = 3
        };
    }

    internal static async Task RunAsync()
    {
        var view = Harbour();
        Check.That(ReaderDiscovery.Contains("  L’entrée    nord", "l'entree nord") &&
            ReaderDiscovery.Contains("Côte‑Bleue", "Cote-Bleue") && !ReaderDiscovery.Contains(null, "jetty"),
            "use the same punctuation and accent matching for public labels");
        var history = new SharedHistoryBrowser(view, false);
        Check.That(history.Count == 14 && history.Batches == 3 && history.Visible.Count() == 6 &&
            history.Visible.First() is { Earlier: true, Page: 1, Target: { Seat: 0, Section: 13, Page: 1 } },
            "newest scenes include just the earlier pages for this role");
        history.Move(50);
        Check.That(history.Batch == 2 && history.Visible.Select(row => row.Entry.Title).SequenceEqual(["Visit 2", "Visit 1"]),
            "page through older scenes without duplicates");
        history.Filter("pilot's HORN", false);
        var hit = history.Visible.Single();
        Check.That(history.Batch == 0 && hit.Page == 1 && hit.Hits.SequenceEqual([1, 2]),
            "open at the first page with a match using the printed wording");
        hit.NextHit();
        Check.That(hit.Page == 2 && hit.Target == new SharedPage(1, 12, 2),
            "a search result identifies the exact page under its historical role");
        hit.NextHit();
        Check.That(hit.Page == 1, "wrap the matching pages");
        hit.Move(-1);
        Check.That(hit.Page == 0, "return to earlier context without moving the group");
        history.Filter("", true);
        Check.That(history.Visible.Single().Entry.Choice == "Strike twice", "only my confirmed choices appear");
        history.Filter("twice", false);
        Check.That(history.Count == 1, "find a scene by choice");
        history.Filter("quay", false);
        Check.That(history.Visible.Single().Earlier, "find earlier words of the current scene");
        foreach (var unavailable in new[] { "Live passage", "Friend message", "Uncommitted choice", "unbroken" })
        {
            history.Filter(unavailable, false);
            Check.That(history.Count == 0, "keep live prose, chat, pending choices and private pins out of the journal");
        }
        var saved = new SharedHistoryBrowser(view, true);
        saved.Filter("unbroken", true);
        Check.That(saved.Count == 1 && !saved.HasChoices && saved.Visible.Single().Entry.Title.Contains("Iris"),
            "pin search keeps the original character");
        var target = saved.Visible.Single().Target!;
        Check.That(target == new SharedPage(0, 4, 1) && view.Saved(target) && !view.Saved(target with { Seat = 1 }) &&
            view.Command(SharedMove.Forget).ExpectedMarkVersion == 3 && view.Command(SharedMove.Next).ExpectedMarkVersion == null,
            "saved pages retain their original coordinates, with change checks independent of story progress");
        saved.Filter("bell", false);
        Check.That(saved.Count == 0 && view.Me.Page == 0 && view.Revision == 17, "filters do not advance a reading");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            async Task<string> Render<T>(Dictionary<string, object?> args) where T : IComponent =>
                (await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(args))).ToHtmlString();
            var journal = await Render<SharedHistory>(new() { ["Reading"] = view });
            var pins = await Render<SharedHistory>(new() { ["Reading"] = view, ["Saved"] = true });
            Check.That(journal.Contains("Earlier in this scene") && journal.Contains("Strike twice") &&
                journal.Contains("Save this page") && pins.Contains("Remove saved page") && pins.Contains("1 of 200 pages saved privately") &&
                journal.Contains("Only scenes where I made a choice") && journal.Contains("Older") &&
                !journal.Contains("Landing 1<") && !journal.Contains("Live passage") && !journal.Contains("unbroken") &&
                pins.Contains("Saved passages") && pins.Contains("unbroken") && !pins.Contains("Strike twice"),
                "render a bounded journal and an independent saved-pages panel");
            var full = view with
            {
                Memories = Enumerable.Range(0, SharedReading.MaximumMarksPerReader)
                    .Select(i => view.Memories[0] with { FirstPage = new(0, i, 1) }).ToArray()
            };
            var atLimit = await Render<SharedHistory>(new() { ["Reading"] = full });
            Check.That(atLimit.Contains("Manage saved pages") && atLimit.Contains("Remove a saved page to make room."),
                "at capacity the private journal offers a way to manage saved pages");
            var marked = await Render<SharedPassage>(new()
            {
                ["Text"] = "<script>Here.\n\nOn the PIER.\n\nPIER.", ["Query"] = "pier"
            });
            Check.That(marked.Split("<mark>PIER</mark>").Length == 3 && marked.Contains("&lt;script&gt;") &&
                !marked.Contains("<script>"), "highlight original, safely encoded text");
            var speech = await Render<SharedPassage>(new()
            {
                ["Text"] = "One.\n\nHer line.", ["Speech"] = new[] { new SpokenSpan(6, 8, "iris") }
            });
            Check.That(speech.Contains("<mark>Her line</mark>"), "keep the active character's speech highlights");
        });
        Console.WriteLine("Passed shared journal search, decision and pin isolation, paging, highlighting and spoken lines.");
    }
}
