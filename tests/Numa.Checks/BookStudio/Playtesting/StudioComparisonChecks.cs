using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StudioComparisonChecks
{
    internal static async Task RunAsync()
    {
        ChoiceCard[] menu = [new("north", "Turn left"), new("south", "Turn right")];
        Check.That(ComparisonTrace.CompareMenus(menu, [new("other", "Turn left"), menu[1]]) == MenuDifference.None &&
            ComparisonTrace.CompareMenus(menu, [menu[1], menu[0]]) == MenuDifference.Reordered &&
            ComparisonTrace.CompareMenus(menu, [menu[1], menu[1]]) == MenuDifference.Contents &&
            ComparisonTrace.CompareMenus(menu, [menu[0]]) == MenuDifference.Contents,
            "compare only the displayed labels, including order and repetitions");
        MatchedStep[] trace = [
            new(0, 1, []), new(1, 1, ["access"]), new(2, 1, ["wording", "knowledge"]), new(3, 1, []),
            new(4, 2, []), new(5, 2, ["access"]), new(6, 2, []), new(7, 3, ["suggestions"])
        ];
        Check.That(ComparisonTrace.Inspect(trace) == new ComparisonTrace(4, 2, 2) &&
            ComparisonTrace.Inspect(trace[..3]) == new ComparisonTrace(2, 2, 0) &&
            ComparisonTrace.Inspect(trace[..1]) == default,
            "a delayed first change is not a return and simultaneous changes count once");

        var book = new BookEdition
        {
            Id = "studio-fork", Edition = "1.0", FormatVersion = 12, Title = "The gate", Author = "Fixture",
            Description = "A canal journey.", Cover = "cover.png", StartScene = "pier", IncidentalPolicy = new(),
            NarrativeStyle = new() { Tense = "Past", Perspective = "First person", Tone = "Plain" },
            Facts = [new() { Id = "paid", Kind = "event", Label = "Private receipt", ReaderVisible = false }],
            Scenes = [
                new() { Id = "pier", Title = "Dock", Location = "Pier", Chapter = 1, Passage = "The gate opens.",
                    Actions = [new() { Id = "arrive", Label = "Approach the gate", Passage = "I walk over.", Minutes = 10, To = "gate" }] },
                new() { Id = "gate", Title = "Gate", Location = "Gate", Chapter = 2, Passage = "A ticket costs a pound.",
                    Actions = [
                        new() { Id = "buy", Label = "Buy a ticket", Passage = "I pay.", Minutes = 5, Add = ["paid"], To = "landing" },
                        new() { Id = "pass", Label = "Pass the booth", Passage = "I walk past.", Minutes = 2, To = "landing" }] },
                new() { Id = "landing", Title = "Landing", Location = "Landing", Chapter = 3, Passage = "A boat comes in.",
                    Actions = [
                        new() { Id = "leave", Label = "Leave the landing", Passage = "I turn away.", Minutes = 3, To = "end" },
                        new() { Id = "board", Label = "Board the boat", Passage = "I step aboard.", Requires = ["paid"], To = "end" },
                        new() { Id = "return", Label = "Return the ticket", Passage = "I get my pound back.", Requires = ["paid"], To = "end" },
                        new() { Id = "request", Label = "Ask for a pass", Passage = "I call out.", Forbids = ["paid"], To = "end" }] },
                new() { Id = "end", Title = "Done", Location = "Pier", Chapter = 4, Passage = "The sun sets.", Ending = true }
            ]
        };
        book.Validate();
        var published = new PublishedBook(book, new(), "gate", new Dictionary<string, string>());
        var comparison = await MatchedHistory.TryRouteAsync(published, "protagonist", "buy", "pass", default);
        Check.That(comparison is { ApproachSteps: 1, Result.Reloaded: true, Result.Elapsed: { First: 8, Second: 5 } } &&
            comparison.Result.Steps is [{ Menu: MenuDifference.Contents, ExclusiveActions: { First: 2, Second: 1 } },
                { ExclusiveActions: { First: 0, Second: 0 } }] &&
            comparison.Result.VerifiedChoices.Count == 2,
            "exclude the shared approach and probe durations, count all eligible actions separately from verified actions");
        var json = JsonSerializer.Serialize(comparison!.Result);
        Check.That(!json.Contains("ExclusiveActions") && !json.Contains("Elapsed") && !json.Contains("Private receipt") &&
            !json.Contains("Board the boat"), "keep Studio trace fields and labels out of the report contract");
        await DetourReplayAsync();
        Console.WriteLine("Passed Studio elapsed times, exclusive actions, menu changes and recurring differences.");
    }

    internal static async Task GoldRushAsync(BookCatalog current)
    {
        var edition = current.Current(Program.NikaId);
        // Richard's penultimate scene is within the bounded Studio approach.
        // Use the reader's actual pair. Continue and legacy memories are controls.
        var richard = edition.Book.Characters.Single(c => c.Name == NikaPlaytest.Richard);
        var targetChapter = edition.TotalChapters - 1;
        var late = await MatchedHistory.SearchRouteAsync(edition, richard.Id, null, null, default, chapter: targetChapter);
        Check.That(late.Comparison is { Result: { Reloaded: true, Elapsed: { } } result } pair && pair.Chapter == targetChapter &&
            pair.Options.Count >= 2 && pair.First.Id != pair.Second.Id &&
            pair.Options.Contains(pair.First) && pair.Options.Contains(pair.Second) && pair.Approach.Count > 0 &&
            result.Steps.Any(step => step.Chapter == edition.TotalChapters) && pair.Approach.All(step => step.Label.Length > 0),
            "compare both options at Richard's late decision through the final chapter");
        var gate = edition.Book.Scenes.Single(s => s.Actions.Any(a => a.Label == "Show him how little lift it needs"));
        var show = gate.Actions.Single(a => a.Label == "Show him how little lift it needs");
        var feel = gate.Actions.Single(a => a.Label == "Have Max feel where the latch catches");
        var callback = edition.Book.Scenes.Where(s => s.ViewpointId == gate.ViewpointId && s.Chapter > gate.Chapter)
            .SelectMany(s => s.Actions.Where(a => a.Requires.Intersect(show.Add).Any()).Select(a => (Scene: s, Action: a)))
            .Single();
        var graham = await MatchedHistory.SearchRouteAsync(edition, gate.ViewpointId, show.Id, feel.Id,
            default, targetScene: gate.Id);
        Check.That(graham.Comparison is { Result: { Reloaded: true, Elapsed: { } } later } &&
            later.VerifiedChoices.Any(c => c.ActionId == callback.Action.Id && c.Step > 0 &&
                c.Branch == "control" && later.Steps[c.Step].Chapter == callback.Scene.Chapter) &&
            ComparisonTrace.Inspect(later.Steps).Changed > 0,
            "only Graham's demonstration at the gate makes the later roadside gesture available");
        foreach (var route in new[] { late.Comparison!, graham.Comparison! })
        {
            var replay = await ReplayAsync(edition, route);
            Check.That(replay.Passed && replay.Checkpoints == route.Result.Steps.Count &&
                replay.VerifiedChoices == route.Result.VerifiedChoices.Count,
                $"Nika evidence reproduces each checkpoint and exclusive choice: {replay.Failure}");
        }
        Console.WriteLine($"Passed Studio comparisons of Richard's chapter {targetChapter} decision and Graham's chapter {callback.Scene.Chapter} callback.");
    }

    private static async Task DetourReplayAsync()
    {
        var book = StudioRouteChecks.Edition();
        book.Rules.Add(new() { Scenes = ["entrance"], Action = new()
            { Id = "visit-hut", Label = "Visit the hut", To = "hut", Passage = "I crossed to the hut." } });
        book.Scenes.Add(new()
        {
            Id = "hut", Chapter = 1, Title = "The hut", Location = "Station", ViewpointName = "Kit",
            Passage = "A line hung by the signal box.",
            Actions = [
                new() { Id = "check-line", Label = "Check the line", To = "steps", Passage = "I tested it.", Minutes = 3 },
                new() { Id = "leave-line", Label = "Leave the line", To = "steps", Passage = "I left it.", Minutes = 1 }
            ]
        });
        book.Scenes.Add(new()
        {
            Id = "steps", Chapter = 1, Title = "The steps", Location = "Station", ViewpointName = "Kit",
            Passage = "The station was close.",
            Actions = [new() { Id = "head-back", Label = "Head back to the station", To = "entrance", Passage = "I went back." }]
        });
        book.Validate();
        var edition = new PublishedBook(book, new(), "detour", new Dictionary<string, string>());
        var route = (await MatchedHistory.SearchRouteAsync(edition, "protagonist", "check-line", "leave-line",
            default, targetScene: "hut")).Comparison!;
        Check.That(route is { Approach: [{ ActionId: "visit-hut" }], FirstReturn: [{ ActionId: "head-back" }],
            SecondReturn: [{ ActionId: "head-back" }], ReturnedFromDetour: true },
            "capture the actual shared trip and both return paths");
        Check.That((await ReplayAsync(edition, route)).Passed, "replay both recorded detour returns before the first checkpoint");
    }

    private static async Task<RouteReplayResult> ReplayAsync(PublishedBook edition, RouteComparison comparison)
    {
        using var evidence = new MemoryStream(RouteEvidence.Write(edition.Book.Id, edition.Book.Title, edition.Book.Edition, comparison));
        return await RouteEvidence.ReplayAsync(edition, evidence, default);
    }
}
