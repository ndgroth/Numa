using Numa.Core;

namespace Numa.Checks;

internal static class StoryChecks
{
    internal static void Run()
    {
        CheckChoicePool();
        CheckDelayedDiscoveries();
        Console.WriteLine("Passed forward choices, off-menu actions and delayed discoveries.");
    }

    private static bool Offers(BookEdition book, Reading current, string id) =>
        StoryEngine.Available(book, current).Any(a => a.Id == id);

    private static void CheckChoicePool()
    {
        StoryAction Action(string id, string? to = null) => new() { Id = id, Label = id, Passage = id, To = to };
        var hub = new Scene { Id = "hub", Title = "Hub", Location = "Hall", Passage = "A hallway.",
            Actions = [Action("go", "end"), Action("look"), Action("call"), Action("sit"), Action("wait"),
                new() { Id = "unlock", Label = "Use key", Passage = "Open.", Requires = ["key"] }] };
        var book = new BookEdition { Id = "fixture", Edition = "1.0", Title = "Fixture", Author = "Checks",
            Description = "An action pool", Cover = "cover.jpg", StartScene = "hub",
            Facts = [new() { Id = "key", Kind = "item", Label = "Key" }],
            Scenes = [hub, new() { Id = "end", Title = "End", Location = "Road", Passage = "End.", Ending = true }],
            Rules = [new() { Locations = ["Hall"], Visited = ["hub"], Unvisited = ["end"], Action = Action("consider") }] };
        var reading = StoryEngine.Start(book);
        var menu = StoryEngine.Suggest(book, reading);
        var legal = StoryEngine.Available(book, reading);
        Check.That(legal.Count == 6 && menu.Count == 4 && menu.Any(a => a.To == "end"), "crowded state keeps a forward choice");
        Check.That(!Offers(book, reading, "unlock") && !reading.Facts.Contains("key"), "empty default cannot acquire a gated action");
        var offMenu = legal.First(a => !menu.Contains(a));
        Check.That(StoryEngine.ResolveCustom(book, reading, offMenu.Label) == offMenu.Id &&
            StoryEngine.Apply(book, reading, offMenu.Id).Turns[^1].ActionId == offMenu.Id, "legal action outside generated menu");
        var first = menu.First(a => a.To is null);
        Check.That(!StoryEngine.Suggest(book, StoryEngine.Apply(book, reading, first.Id)).Contains(first),
            "recently used action yields a menu place");
        book.Rules.Add(new ActionRule { Visited = ["end"], Action = Action("impossible") });
        Check.Throws<BookValidationException>(book.Validate, "a rule can never be used after the only ending");
    }

    private static void CheckDelayedDiscoveries()
    {
        const int last = 160;
        BookEdition Novel() => new()
        {
            Id = "long-walk", Edition = "1.0", Title = "A Long Walk", Author = "Checks",
            Description = "A walk past a series of signposts.", Cover = "cover.jpg", StartScene = "stop-0",
            Scenes = Enumerable.Range(0, last + 1).Select(i => new Scene
            {
                Id = $"stop-{i}", Title = "Signpost", Location = "Footpath", Passage = "The path continues.", Ending = i == last,
                Actions = i == last ? [] : [new() { Id = "walk", Label = "Walk on", Passage = "Onward.", To = $"stop-{i + 1}" }]
            }).ToList()
        };
        void PostSign(BookEdition book, int stop, string name, params string[] excludes)
        {
            book.Facts.Add(new() { Id = name, Kind = "knowledge", Label = name });
            book.Scenes[stop].Actions.Add(new() { Id = $"learn-{name}", Label = name, Passage = name, Forbids = [name, ..excludes], Add = [name] });
        }
        void Recall(BookEdition book, string name, params string[] requires) =>
            book.Rules.Add(new() { Scenes = [$"stop-{last - 1}"], Action = new() { Id = name, Label = name, Passage = name, Requires = [..requires] } });

        var many = Novel();
        for (var i = 0; i < 18; i++)
        {
            PostSign(many, i, $"sign-{i}");
            Recall(many, $"recall-{i}", $"sign-{i}");
        }
        many.Validate();

        // Either account is possible; no reader can remember both on the same journey.
        var exclusive = Novel();
        PostSign(exclusive, 0, "red", "blue");
        PostSign(exclusive, 0, "blue", "red");
        Recall(exclusive, "impossible-combination", "red", "blue");
        try { exclusive.Validate(); }
        catch (BookValidationException ex) when (ex.Message.Contains("No reachable state permits edition-wide rules: impossible-combination")) { return; }
        throw new InvalidOperationException("The validator must reject mutually exclusive delayed evidence.");
    }
}
