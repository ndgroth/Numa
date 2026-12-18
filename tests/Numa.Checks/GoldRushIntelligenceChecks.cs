using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GoldRushIntelligenceChecks
{
    private sealed record Manifest(Pair[] Pairs);
    private sealed record Pair(string Role, string Scene, string Trigger, string Control, string[] Before,
        string[] After, string LaterScene, string LaterAction, string Fact, string ResultFact, string[] Citations,
        string? ControlAction = null);

    internal static async Task RunAsync(PublishedBook edition, string folder)
    {
        await using var file = File.OpenRead(Path.Combine(folder, "authoring", "intelligence.json"));
        var manifest = await JsonSerializer.DeserializeAsync<Manifest>(file, JsonSerializerOptions.Web);
        var pairs = manifest?.Pairs ?? throw new InvalidDataException("Missing Gold Rush comparison routes.");
        Check.That(pairs.Length >= 5 && pairs.Select(p => p.Role).Distinct().Count() >= 5,
            "The edition includes comparisons for at least five distinct viewpoints");
        var decisions = pairs.DistinctBy(p => (p.Role, p.Scene, p.LaterScene)).ToArray();
        if (edition.Book.Edition == "3.2.0")
            Check.That(pairs.Length == 42, "Gold Rush 3.2.0 retains all 42 comparisons");
        if (edition.Book.Edition == "3.3.0")
        {
            Check.That(pairs.Length == 62 && decisions.Length == 34, "Gold Rush 3.3.0 covers 34 decisions in 62 comparisons");
            await VerifyEnglishCommandsAsync(edition);
            var contact = edition.Book.Scenarios.Select(s => (Scenario: s, Scene: edition.Scene(s.Scene)))
                .First(s => s.Scene.Interventions.Count == 0 && CharacterDialogue.Partners(s.Scene).Any());
            ReplyConsequenceChecks.LiveOffer(edition.Book, edition.StartReading(contact.Scenario.Id),
                CharacterDialogue.Partners(contact.Scene).First().Id);
        }
        Check.That(pairs.Select(p => p.LaterAction).Distinct().Count() == pairs.Length,
            "Each Gold Rush comparison exercises a distinct later action");
        foreach (var decision in decisions.Where(d => d.ControlAction != null))
        {
            var opening = await MatchedHistory.ReplayAsync(edition, "as-" + decision.Role, decision.Before);
            var choices = opening.Moments[^1].Menu ?? [];
            Check.That(opening.State.SceneId == decision.Scene && choices.Count <= StoryEngine.MaximumSuggestions &&
                choices.Any(c => c.Id == decision.Trigger) && choices.Any(c => c.Id == decision.Control),
                $"Both sides of {decision.Trigger} and {decision.Control} are displayed at the same decision");
        }
        foreach (var pair in pairs)
        {
            if (pair.ControlAction is { } control)
                Check.That(pairs.Any(p => p.Role == pair.Role && p.Scene == pair.Scene && p.LaterScene == pair.LaterScene &&
                    p.Trigger == pair.Control && p.Control == pair.Trigger && p.LaterAction == control &&
                    p.ControlAction == pair.LaterAction && p.Before.SequenceEqual(pair.Before) && p.After.SequenceEqual(pair.After)),
                    $"{pair.Role} tests both sides of the same decision");
            await CheckPairAsync(edition, pair);
        }
        Console.WriteLine($"Passed {pairs.Length} Gold Rush comparisons with exclusive choices and saved outcomes.");
    }

    private static async Task CheckPairAsync(PublishedBook edition, Pair pair)
    {
        var scenario = "as-" + pair.Role;
        var fork = edition.Scene(pair.Scene);
        var meeting = edition.Scene(pair.LaterScene);
        var earned = meeting.Actions.Single(a => a.Id == pair.LaterAction);
        Check.That(pair.Citations is { Length: > 0 } && pair.Citations.All(c => !string.IsNullOrWhiteSpace(c)) &&
            fork.ViewpointId == pair.Role && meeting.ViewpointId == pair.Role && meeting.Chapter > fork.Chapter &&
            fork.Actions.Single(a => a.Id == pair.Trigger).Add.Contains(pair.Fact) &&
            fork.Actions.Any(a => a.Id == pair.Control) && earned.Requires.Contains(pair.Fact) &&
            earned.Add.Contains(pair.ResultFact) && !string.IsNullOrWhiteSpace(earned.Passage),
            $"{pair.Role} has a sourced decision and a later consequence in the same viewpoint");

        var comparison = await MatchedHistory.CompareAsync(edition, scenario, [.. pair.Before, pair.Control],
            [.. pair.Before, pair.Trigger], pair.After, opportunity: earned.Id);
        Check.That(comparison.Reloaded && comparison.Steps[0].Differences.Contains("knowledge") &&
            comparison.Steps[^1].Chapter == meeting.Chapter && comparison.Steps[^1].Differences.Contains("access") &&
            comparison.Opportunity is { Applied: true, Rejected: true, OutcomeRestored: true, Branch: "alternative" } probe &&
            probe.ActionId == earned.Id && probe.Step == pair.After.Length,
            $"{pair.Role} can take {earned.Id} only on the alternative route after reload");

        var store = new MemoryStore();
        async Task<SavedRun> FollowAsync(string choice)
        {
            var alternative = choice == pair.Trigger;
            var run = await MatchedHistory.ReplayAsync(edition, scenario, [.. pair.Before, choice, .. pair.After]);
            var menu = run.Moments[^1].Menu ?? [];
            Check.That(run.State.SceneId == meeting.Id && !run.State.Facts.Contains(pair.ResultFact) &&
                run.State.Facts.Contains(pair.Fact) == alternative && menu.Count <= StoryEngine.MaximumSuggestions &&
                menu.Any(c => c.Id == earned.Id && c.Label == earned.Label) == alternative &&
                (pair.ControlAction == null || menu.Any(c => c.Id == pair.ControlAction) != alternative),
                $"{pair.Role} sees the earned choice only with the earlier observation and no premature outcome");

            var action = alternative ? earned : StoryEngine.Available(edition.Book, run.State)
                .First(a => a.To == earned.To && a.Id != earned.Id && !a.IsIncidental && !ReadingControls.Utility(a) &&
                    (pair.ControlAction == null || a.Id == pair.ControlAction));
            var next = await MatchedHistory.PlayAsync(edition, run, action.Id, default);
            await store.WriteAsync(pair.Role, edition, next, null);
            var saved = (await store.GetAsync(pair.Role, next.State.Id)).Save;
            var destination = edition.Scene(saved.State.SceneId);
            var turn = saved.State.Turns[^1];
            Check.That(destination.Id == earned.To && destination.ViewpointId == pair.Role &&
                turn.ActionId == action.Id && turn.Passage == action.Passage && (turn.Speech ?? []).SequenceEqual(action.Speech) &&
                saved.Moments[^1].Text.Contains(action.Passage, StringComparison.Ordinal),
                $"{pair.Role} keeps the chosen words and destination after saving {action.Id}");
            foreach (var id in new[] { pair.Fact, pair.ResultFact })
            {
                var fact = edition.Book.Facts.Single(f => f.Id == id);
                Check.That(fact.KnownTo.SequenceEqual([pair.Role]) && saved.State.Facts.Contains(id) == alternative &&
                    FactVisibility.ForPrompt(edition.Book, destination, saved.State).Any(f => f.Id == id) == alternative,
                    $"{id} belongs only to the correct viewpoint and history");
            }
            return saved;
        }

        var control = await FollowAsync(pair.Control);
        var triggered = await FollowAsync(pair.Trigger);
        Check.That(control.State.Turns[^1].Passage != triggered.State.Turns[^1].Passage,
            $"{pair.Role} receives different prose at the later meeting");
    }

    private static async Task VerifyEnglishCommandsAsync(PublishedBook edition)
    {
        var book = edition.Book;
        var max = edition.StartReading("as-cast-9baf3a40312f");
        var alert = StoryEngine.Apply(book, Reach(max, 6), "max-card-alert-begin");
        await CheckWordsAsync(Reach(alert, 9), Reach(max, 9), "max-card-alert",
            "Compare the card alert to the time of the coat order");
        await CheckWordsAsync(Reach(max, 23), null, "role.cast-9baf3a40312f.23.choice.1",
            "Jot down the instruction", "Write the instruction down");
        var phone = Reach(edition.StartReading("as-source-narrator"), 25);
        await CheckWordsAsync(StoryEngine.Apply(book, phone, "role.source-narrator.25.explored.action"), phone,
            "role.source-narrator.25.followed-up.action", "Put down the phone", "Put the phone down", "Set down the phone");
        var glasses = Reach(phone, 75);
        const string inspect = "role.source-narrator.75.explored.action";
        await CheckWordsAsync(glasses, StoryEngine.Apply(book, glasses, inspect), inspect,
            "Check the arrangement again", "Check the arrangement one more time", "Recheck the arrangement");
        var prints = Reach(glasses, 90);
        await CheckWordsAsync(StoryEngine.Apply(book, prints, "thread-sheet-in-the-case.source-narrator.notice"), prints,
            "thread-sheet-in-the-case.source-narrator.recall", "Look under the stairway prints", "Look underneath the stairway prints");
        Console.WriteLine("Passed 11 English requests in five Gold Rush scenes, including nine eligibility checks.");

        Reading Reach(Reading state, int chapter)
        {
            for (var i = 0; i < 93; i++)
            {
                if (edition.Scene(state.SceneId).Chapter == chapter) return state;
                state = StoryEngine.Apply(book, state, state.SceneId + ".choice.1");
            }
            throw new InvalidDataException($"Unable to reach chapter {chapter}.");
        }

        async Task CheckWordsAsync(Reading allowed, Reading? locked, string action, params string[] aliases)
        {
            var available = StoryEngine.Available(book, allowed);
            var opening = PreviewNavigation.Open(edition, allowed);
            foreach (var words in aliases)
            {
                Check.That(StoryEngine.MatchAction(available, words) == action &&
                    (locked == null || StoryEngine.MatchAction(StoryEngine.Available(book, locked), words) == null),
                    $"The shelf reader matches '{words}' only while its action is eligible.");
                var result = await PreviewNavigation.AdvanceAsync(edition, opening, null, words, () => null);
                Check.That(result.State.Turns[^1].ActionId == action && result.State.Revision == allowed.Revision + 1,
                    $"Entering '{words}' in preview plays exactly one turn.");
            }
        }
    }
}
