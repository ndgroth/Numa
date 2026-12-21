using Numa.Core;

namespace Numa.Checks;

internal static class ChapterReplayChecks
{
    internal static void Run()
    {
        var book = StudioRouteChecks.Edition();
        var entrance = book.Scenes.Single(s => s.Id == "entrance");
        entrance.Actions.Add(new()
        {
            Id = "role.rail.continue", Label = "Continue reading", To = "booth",
            Passage = "The queue moves.", Minutes = 3
        });
        var booth = book.Scenes.Single(s => s.Id == "booth");
        booth.Actions.Clear();
        booth.Actions.Add(new() { Id = "stamp", Label = "Present the pass", Passage = "The clerk stamps it.",
            Minutes = 4, Add = ["stamp"], Forbids = ["stamp"] });
        book.Rules.Add(new()
        {
            Scenes = ["booth"], Visited = ["entrance"],
            Action = new() { Id = "cross", Label = "Cross the barrier", Passage = "I cross the barrier.",
                Minutes = 2, Requires = ["stamp"], To = "platform" }
        });
        book.Validate();
        var opening = new EditionOpening(book);
        Reading Start(string? scenario) => opening.Start(scenario);
        var chapters = ChapterReplay.Targets(book).ToArray();
        Check.That(chapters.Length == 16 && chapters[0] == entrance && chapters[^1].Ending,
            "one entrance per viewpoint and chapter, including a numbered ending");
        Check.That(ChapterReplay.Plan(book, 1, "protagonist", Start, default) is { Actions.Count: 0 },
            "an opening chapter needs no invented turns");
        var route = ChapterReplay.Plan(book, 2, "protagonist", Start, default);
        Check.That(route is { Actions: ["role.rail.continue", "stamp", "cross"] },
            "prefer ordinary continuation over earlier alternatives and play an eligible prerequisite");
        var reached = route!.Actions.Aggregate(Start(route.ScenarioId), (state, id) => StoryEngine.Apply(book, state, id));
        Check.That(reached.SceneId == "platform" && reached.Minute == 9 && reached.Facts.Contains("stamp") &&
            StoryEngine.Available(book, reached).Any(a => a.Id == "upgrade"),
            "the reader clock, facts and consequential choices follow from real turns");
        Check.That(ChapterReplay.Plan(book, 16, "protagonist", Start, default) is { Actions.Count: 17 } &&
            ChapterReplay.Plan(book, 2, "absent", Start, default) == null &&
            ChapterReplay.Plan(book, 2, "protagonist", Start, default, (_, _) => ["cross"]) == null,
            "follow a route to its ending but never force a missing role or a decision outside the menu");
        using var cancellation = new CancellationTokenSource();
        Check.Throws<OperationCanceledException>(() => ChapterReplay.Plan(book, 2, "protagonist", Start,
            cancellation.Token, (_, _) => { cancellation.Cancel(); return []; }),
            "cancel between simulated turns");
        Console.WriteLine("Passed chapter replay, continuation priority, prerequisites, missing routes and cancellation.");
    }
}
