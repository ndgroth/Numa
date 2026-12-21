using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GoldRushHistoryChecks
{
    // The numbers in the route IDs are episode keys, not chapter numbers.
    // Except at the fork, both histories take the same ordinary "a" actions.
    private sealed record Pair(string Role, int[] Before, int Fork, string Trigger, int[] After,
        int Later, int Chapter, string Fact, string Callback = "recall", string OtherResponse = "a");

    private static readonly Pair[] Cases =
    [
        new("karla-reich", [], 1, "a", [2, 3], 4, 30, "karla-departure-joke"),
        new("eddie-fenwick", [], 1, "b", [], 2, 6, "eddie-friday"),
        new("graham-pike", [], 1, "b", [2, 3, 4, 5], 6, 28, "pike-second-lift"),
        new("adriana-keane", [1, 2, 45, 49, 52], 3, "b", [4], 5, 58, "keane-copies", OtherResponse: "b"),
        new("nina-da-lima", [61, 63, 67], 68, "b", [79], 84, 88, "noted-view-nina-da-lima-68-b", "remember")
    ];

    internal static async Task RunAsync(BookCatalog catalog)
    {
        var edition = catalog.Latest.FirstOrDefault(b => b.Book.Id == "gold-rush");
        if (edition?.Book.FindScene("view-nina-da-lima-84") is null ||
            edition.Book.FindScene("role.source-narrator.1") is null) return;
        foreach (var pair in Cases) await CheckPairAsync(catalog, edition, pair);
        const string role = "karla-reich", joke = "view-karla-reich-1-a", picture = "view-karla-reich-1-b";
        var trial = await MatchedHistory.TryRouteAsync(edition, role, joke, picture, default);
        Check.That(trial is { Result.Reloaded: true, Result.Opportunity: { Applied: true, Rejected: true,
                Branch: "control", ActionId: "view-karla-reich-4-recall", Label.Length: > 0 } earned } &&
            trial.Result.Steps[earned.Step].Chapter == 30 && trial.Options.Count is >= 2 and <= 4,
            "Studio finds the chapter 30 opportunity from the two airport choices without a hand-entered continuation");
        var reversed = await MatchedHistory.TryRouteAsync(edition, role, picture, joke, default);
        Check.That(reversed?.Result.Opportunity is { Applied: true, Rejected: true, Branch: "alternative" },
            "reversing the comparisons reverses which preview earned the opportunity");
        await Check.ThrowsAsync<InvalidOperationException>(() => MatchedHistory.TryRouteAsync(edition, role, joke, joke, default),
            "a comparison needs two different actions");
        await Check.ThrowsAsync<InvalidOperationException>(() => MatchedHistory.TryRouteAsync(edition, role, joke, "view-karla-reich-4-recall", default),
            "the comparison cannot use a later action at the opening");
        Check.That(await MatchedHistory.TryRouteAsync(edition, "missing-viewpoint", null, null, default) == null,
            "unknown requests never silently play a different character");
        if (edition.Book.FindScene("view-gabriel-rivas-1") != null)
        {
            var gabriel = await MatchedHistory.TryRouteAsync(edition, "gabriel-rivas", null, null, default);
            Check.That(gabriel is { Result.Reloaded: true } && gabriel.Options.Any(c => c.Id == "view-gabriel-rivas-1-b"),
                "a displayed listening choice is compared as an authored click rather than proposed narration");
        }
        Console.WriteLine($"Passed {Cases.Length} matched Gold Rush histories with delayed opportunities, viewpoint checks and reloads.");
    }

    private static async Task CheckPairAsync(BookCatalog catalog, PublishedBook edition, Pair pair)
    {
        var book = edition.Book;
        var scenario = "as-" + pair.Role;
        var prefix = "view-" + pair.Role + "-";
        string Common(int episode) => $"{prefix}{episode}-a";
        var fork = $"{prefix}{pair.Fork}-";
        var before = pair.Before.Select(Common).ToArray();
        var after = pair.After.Select(Common).ToArray();
        var trigger = fork + pair.Trigger;
        var other = fork + (pair.Trigger == "a" ? "b" : "a");
        var meeting = edition.Scene(prefix + pair.Later);
        var callback = meeting.Actions.Single(a => a.Id == $"{meeting.Id}-{pair.Callback}");
        var fallback = meeting.Actions.Single(a => a.Id == $"{meeting.Id}-{pair.OtherResponse}");
        var result = await MatchedHistory.CompareAsync(edition, scenario, [.. before, other],
            [.. before, trigger], after, opportunity: callback.Id);
        Check.That(result.Reloaded && result.FirstVisible is { Step: 0 } first && first.Differences.Contains("knowledge") &&
            result.Steps[^1].Chapter == pair.Chapter && result.Steps[^1].Differences.Contains("access") &&
            result.Opportunity is { Applied: true, Rejected: true, Branch: "alternative" } probe &&
            probe.ActionId == callback.Id && probe.Step == after.Length,
            $"{pair.Role} gains an observation at the fork and an exclusive action in chapter {pair.Chapter}");

        // Verify the exact cause and the authored consequence independently of
        // the comparison's categorical report. Both responses rejoin the route.
        var start = PreviewNavigation.Open(edition, edition.StartReading(scenario));
        foreach (var command in before) start = await MatchedHistory.PlayAsync(edition, start, command, default);
        Check.That(!start.State.Facts.Contains(pair.Fact) && callback.Requires.Contains(pair.Fact),
            $"{pair.Role} has no advance knowledge of the callback");
        var outsider = edition.Scene("role.source-narrator." + pair.Chapter);
        async Task<SavedRun> Replay(string choice, StoryAction response)
        {
            var run = await MatchedHistory.PlayAsync(edition, start, choice, default);
            foreach (var command in after) run = await MatchedHistory.PlayAsync(edition, run, command, default);
            var state = run.State;
            Check.That(state.SceneId == meeting.Id && state.Facts.Contains(pair.Fact) == (choice == trigger) &&
                FactVisibility.ForPrompt(book, meeting, state).Any(f => f.Id == pair.Fact) == (choice == trigger) &&
                !FactVisibility.ForPrompt(book, outsider, state).Any(f => f.Id == pair.Fact),
                $"{pair.Role}'s evidence stays with the correct branch and viewpoint");
            var next = await MatchedHistory.PlayAsync(edition, run, response.Id, default);
            Check.That(next.State.Turns[^1].Passage == response.Passage &&
                next.Moments[^1].Text.Contains(response.Passage, StringComparison.Ordinal),
                $"{pair.Role} sees the authored result of the later decision");
            // Studio removes every moment's fact snapshot. Restore the two exact
            // snapshots that a normal reader saves around this choice.
            var journal = next with
            {
                Moments = [..run.Moments.SkipLast(1), run.Moments[^1] with { Facts = [..state.Facts] },
                    next.Moments[^1] with { Facts = [..next.State.Facts] }]
            };
            const string owner = "callback-journal";
            var store = new MemoryStore();
            using var stub = new ProviderStub();
            using var http = new HttpClient(stub);
            var (writer, menu) = ProviderStub.Services(http, false);
            var library = new ReaderLibrary(catalog, store, new TestIdentity(owner), writer, menu);
            var row = await store.WriteAsync(owner, edition, journal, null);
            var page = await library.JournalPageAsync(next.State.Id, row.Revision, next.State.Revision, 1);
            var full = await library.GetAsync(next.State.Id);
            int? expected = choice == trigger ? before.Length + 1 : null;
            Check.That(page.Single().Turn.EarlierChoiceTurn == expected && page.Single().Turn == full.History[^1] && stub.Calls == 0,
                $"{pair.Role}'s earned callback links only to the earlier choice on that reading " +
                $"(expected {expected}, page {page.Single().Turn.EarlierChoiceTurn}, history {full.History[^1].EarlierChoiceTurn})");
            return next;
        }

        var left = await Replay(other, fallback);
        var right = await Replay(trigger, callback);
        Check.That(left.State.SceneId == right.State.SceneId && left.State.Turns[^1].Passage != right.State.Turns[^1].Passage,
            $"{pair.Role}'s response changes even though the next scene is shared");
    }
}
