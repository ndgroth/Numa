using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class OpportunityChecks
{
    private static BookEdition Crowded(params OpportunityWindow[] windows)
    {
        var book = Edition(23, windows: windows);
        var actions = book.Scenes[0].Actions;
        actions.InsertRange(0, Enumerable.Range(1, 5).Select(i => new StoryAction
        {
            Id = $"exit-{i}", Label = $"Take path {i}", Passage = "I followed the path.", To = "end"
        }));
        actions.Add(new() { Id = "watch", Label = "Watch the tide", Passage = "The water rose.", Minutes = 1 });
        return book;
    }

    internal static async Task DecisionAwarenessAsync()
    {
        static string[] Menu(BookEdition book, Reading state)
        {
            var menu = StoryEngine.Suggest(book, state);
            var ids = menu.Select(a => a.Id).ToArray();
            var pool = StoryEngine.MenuPool(book, state).Select(a => a.Id).ToHashSet();
            Check.That(ids.Length == 4 && ids.Distinct().Count() == 4 && ids.All(pool.Contains) &&
                menu.Any(a => a.To == "end"), "the crowded menu keeps an eligible route onward and four unique choices");
            return ids;
        }

        var walk = new OpportunityWindow("walk", "The path", "Walk home") { ExpiresAfter = 7 };
        var book = Crowded(walk, Ticket);
        var start = StoryEngine.Start(book);
        Check.That(Menu(book, start).Contains("board"), "the first closing offer beats an earlier-listed later deadline");
        var held = StoryEngine.Apply(book, start, "reserve");
        Check.That(Menu(book, held).Contains("walk") && !Menu(book, held).Contains("reserve"),
            "a hold changes the relative deadlines and cannot be reserved twice");
        var open = Crowded(Ticket);
        var initial = StoryEngine.Start(open);
        Check.That(Menu(open, initial with { Minute = 3 }).Contains("board") &&
            Menu(open, initial with { Minute = 5 }).Contains("recheck"), "last call and reopening survive a crowded menu");
        var uncertain = Crowded(Ticket, walk with { ExpiresAfter = null, UntilWait = true });
        Check.That(Menu(uncertain, StoryEngine.Start(uncertain)).Contains("walk"),
            "an offer that could disappear on any wait stays visible");
        var fallback = Crowded(Ticket with { ReopenAction = null });
        Check.That(Menu(fallback, StoryEngine.Start(fallback) with { Minute = 5 }).Contains("walk"),
            "a closed offer can point to an eligible alternative");
        var published = new PublishedBook(open, new WorldGuide(), "checks", new Dictionary<string, string>());
        var comparison = await MatchedHistory.CompareAsync(published, null, ["watch"], ["reserve"], ["cancel"]);
        Check.That(comparison.Reloaded && comparison.Steps[0].Differences.Contains("time") &&
            !comparison.Steps[1].Differences.Contains("time"),
            "a visible reservation changes the time comparison until both routes withdraw the offer");
        var late = PreviewNavigation.Open(published, initial with { Minute = 4 });
        var response = await Alternatives(published, late, "Reserve a seat");
        Check.That(response.Message.Contains("enough time") && response.Options.First() == "Board the boat" &&
            !Menu(open, late.State).Contains("reserve"), "a reservation finishing at expiry offers the still-possible direct action");
        Console.WriteLine("Passed deadline ordering, reservations, uncertain offers, recovery and eligible fallback checks.");
        await WaitAdviceAsync(open, initial);
    }

    private static async Task WaitAdviceAsync(BookEdition book, Reading initial)
    {
        static string Ask(BookEdition book, Reading state, string question)
        {
            var answer = ReasoningQuestions.Ask(book, state, question);
            Check.That(answer?.State.Minute == state.Minute, "reviewing expected changes does not advance time");
            return answer!.Value.Action.Passage;
        }
        var scene = book.Scenes[0];
        var actor = scene.ViewpointId;
        SocialChange Duty(string worker, string project, int from, int due, string status = "accepted") =>
            new(0, scene.Id, project, worker, "peer", "team")
            {
                Team = new(project, "watch", worker, "peer", project + " · check the tide", status)
                    { AvailableFrom = from, Deadline = due }
            };
        var active = initial with { SocialHistory = [
            Duty("other", "private", 1, 2), Duty(actor, "cancelled", 1, 2),
            Duty(actor, "cancelled", 1, 2, "completed"), Duty(actor, "quay", 2, 4), Duty(actor, "gate", 6, 9)
        ] };
        var published = new PublishedBook(book, new WorldGuide(), "checks", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(published, active);
        async Task<SavedRun> Wait(SavedRun from) =>
            await PreviewNavigation.AdvanceAsync(published, from, null, "wait 15 minutes", () => null);
        var begins = await Wait(start);
        var warning = await Wait(begins);
        var due = await Wait(warning);
        Check.That(begins.State.Minute == 2 && warning.State.Minute == 3 && due.State.Minute == 4,
            "waits stop in order at the worker's start time, an intervening warning and the task deadline");
        Check.That(StoryTime.Visible(book, scene, active).Any(s => s.Contains("Task opens · quay")) &&
            StoryTime.Visible(book, scene, warning.State).Any(s => s.Contains("Task due · quay")),
            "the reader sees the reason for the next task checkpoint");
        var asked = await PreviewNavigation.AdvanceAsync(published, start, null, "What's due next?", () => null);
        Check.That(asked.State.Minute == active.Minute && asked.Moments[^1].Text.Contains("quay · check the tide"),
            "the ordinary English input path answers a deadline question without spending time");
        var forecast = Ask(book, active, "What if I wait 15 minutes?");
        Check.That(forecast.Contains("known stop is in 2 min") && forecast.Contains("quay · check the tide would be 11 min past") &&
            forecast.Contains("expire in 5 min") && forecast.Contains("available again") && !forecast.Contains("private") &&
            !forecast.Contains("cancelled"), "the first stop and full horizon differ without losing a task name or revealing hidden work");
        Check.That(Ask(book, active, "What's due next?").StartsWith("quay") &&
            Ask(book, active, "What do I still owe?").StartsWith("quay"), "nearest duties precede newer commitments");
        var uncertain = Crowded(Ticket with { UntilWait = true, ExpiresAfter = null, DeterioratesAfter = null });
        var held = StoryEngine.Apply(uncertain, StoryEngine.Start(uncertain), "reserve");
        var advice = Ask(uncertain, held, "What happens if I wait two minutes?");
        Check.That(advice.Contains("still be reserved for 6 min") && !advice.Contains("checking again") &&
            Ask(uncertain, held, "What if I wait 8 minutes?").Contains("expired"),
            "a held offer survives ordinary waiting until its precise expiry");
        Console.WriteLine("Passed assignment checkpoints, wait forecasts and upcoming commitment questions.");
    }
}
