using System.Security.Cryptography;
using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class StoryChecks
{
    internal static void RunEnriched(PublishedBook published, string directory)
    {
        var modular = StoryPackage.Load(directory);
        var bookDigest = SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, "book.json")));
        var baseWorldDigest = SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, "world.json")));
        Check.That(modular.BookDigest.Span.SequenceEqual(bookDigest) && !modular.WorldDigest.Span.SequenceEqual(baseWorldDigest),
            "world modules are included in the edition digest without changing the base book");
        var book = published.Book;
        var arrival = StoryEngine.Start(book);
        Check.That(StoryEngine.ResolveCustom(book, arrival, "look at the sky") == "examine-arrival-weather" &&
            !Offers(book, arrival, "examine-scan-display"), "opening details are available without revealing later rooms");
        var looked = StoryEngine.Apply(book, arrival, "examine-arrival-weather");
        Check.That(Offers(book, looked, "examine-arrival-weather") && looked.Facts.Contains("examined-arrival-weather"),
            "scene details can be revisited and are recorded");
        var hall = Walk(book, arrival, "open-gate");
        Check.That(StoryEngine.ResolveCustom(book, hall, "phone the gardener") == "call-gardener-from-hall",
            "a custom prompt can use the number in the folder");
        var called = Walk(book, hall, "call-gardener-from-hall", "take-room");
        Check.That(Offers(book, called, "mention-gardener-call"), "the call offers a later conversation");
        var path = Walk(book, called, "mention-gardener-call", "consider-household-wages", "plan-weekly-budget", "return-to-garden-path");
        var letter = Walk(book, path, "reach-thursday", "read-letter");
        Check.That(Offers(book, letter, "compare-wages-with-promise") &&
            !Offers(book, letter with { Facts = letter.Facts.Where(f => f != "planned-weekly-budget").ToList() }, "compare-wages-with-promise"),
            "the earlier budget detour creates a later choice without becoming assumed knowledge");
        var outcome = Walk(book, letter, "compare-wages-with-promise");
        Check.That(outcome.Facts.Contains("compared-gold-to-wages") && outcome.Minute > arrival.Minute,
            "the detour records its consequences and time");
        Check.That(StoryEngine.ResolveCustom(book, arrival, "open the vault with a new master key") is null,
            "unsupported actions do not acquire invented outcomes");
        Console.WriteLine("Passed modular world observations and the opening detours.");
    }

    internal static void Run(PublishedBook published)
    {
        var book = published.Book;
        var opening = StoryEngine.Start(book);
        Check.That(opening.ScenarioId == "opening" && opening.Facts.Contains("phone") && opening.Facts.Contains("house-keys"),
            "default opening seeds Max’s actual inventory");
        Check.That(StoryEngine.ResolveCustom(book, opening, "inspect the labels on my keys") == "examine-eight-keys" &&
            !Offers(book, opening with { Facts = opening.Facts.Where(f => f != "house-keys").ToList() }, "examine-eight-keys") &&
            !Offers(book, opening, "examine-fan-panel"), "key inspection needs the keys; the fan is not visible at the gate");
        CheckInspection(book, opening, "eight-keys");
        Check.That(StoryEngine.ResolveCustom(book, opening, " OPEN: the gate! ") == "open-gate", "authored paraphrase");
        Check.That(StoryEngine.ResolveCustom(book, opening, "open the vault with a new master key") is null,
            "unsupported intention cannot introduce a prop or outcome");
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, opening, "use-dark-key"), "later action at the gate");
        var hall = Walk(book, opening, "open-gate");
        var path = Walk(book, hall, "take-room");
        Check.That(StoryEngine.ResolveCustom(book, path, "put the kettle on") == "make-tea", "visited hall unlocks tea on the service path");
        var charts = Walk(book, path, "reach-thursday");
        Check.That(!Offers(book, charts, "recognise-circuit"), "visiting the grounds alone conveys no pump knowledge");
        var withGraham = Walk(book, path, "follow-graham", "reach-thursday");
        Check.That(Offers(book, withGraham, "recognise-circuit"), "Graham's observation unlocks the circuit action");
        var letter = Walk(book, charts, "read-letter");
        Check.That(!Offers(book, charts, "examine-blue-ink") && Offers(book, letter, "examine-blue-ink") &&
            !Offers(book, letter with { Revision = 0, Turns = [] }, "examine-blue-ink"),
            "letter folds become observable only with the letter and actual chart-room history");
        CheckInspection(book, letter, "blue-ink");
        var key = Walk(book, letter, "photograph-letter", "turn-globe", "open-globe");
        var shelves = Walk(book, key, "search-shelves");
        Check.That(StoryEngine.ResolveCustom(book, shelves, "reread my photograph") == "compare-recess-photo",
            "the reader carries the photograph and key back to the shelves");
        var plain = Walk(book, letter, "turn-globe", "open-globe", "search-shelves");
        Check.That(!Offers(book, plain, "compare-recess-photo"), "a fork without the photo cannot compare it");
        Check.That(!StoryEngine.Visited(letter).Contains("globe") && !letter.Facts.Contains("globe-key"),
            "an earlier branch snapshot contains no future visit or item");
        var seen = Walk(book, shelves, "compare-recess-photo");
        Check.That(!Offers(book, seen, "compare-recess-photo") && Offers(book, shelves, "compare-recess-photo"),
            "a one-time action remains available on the untouched branch");
        var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(seen))!;
        var finish = Walk(book, restored, "use-dark-key", "listen", "take-key-back");
        var scanned = Walk(book, restored, "use-dark-key", "listen");
        Check.That(Offers(book, scanned, "examine-fan-panel") &&
            !Offers(book, scanned with { Facts = scanned.Facts.Where(f => f != "heard-name").ToList() }, "examine-fan-panel") &&
            !Offers(book, scanned with { Revision = 0, Turns = [] }, "examine-fan-panel"),
            "the fan depends on observation and an actual visit to the threshold");
        CheckInspection(book, scanned, "fan-panel");
        Check.That(restored.Turns.Count == seen.Turns.Count &&
            JsonSerializer.Serialize(restored.Turns) == JsonSerializer.Serialize(seen.Turns),
            "restoring the journal preserves the choices and passages");
        Check.That(finish.SceneId == "opening-ended" && Walk(book, finish, "open-the-ledger").SceneId == "baseline-04",
            "the opening rejoins the current novel at the ledger");

        var late = StoryEngine.Start(book, "away-dependent");
        Check.That(Offers(book, late, "steady-at-chair") && !Offers(book, opening, "steady-at-chair"), "situational rule");
        Check.That(Walk(book, late, "ask-for-return").SceneId == "house-return", "return outcome");
        Check.That(Walk(book, late, "ask-for-phone", "wait-with-help").SceneId == "help-ending", "outside-help outcome");
        Check.That(!Offers(book, late, "confirm-unsupported"), "late fatal option is gated by the on-page warning");
        var choice = Walk(book, late, "rest-in-private", "refuse-contact");
        var fatal = Walk(book, choice, "confirm-unsupported");
        Check.That(book.Scenes.Single(s => s.Id == fatal.SceneId).Ending && fatal.SceneId == "fatal-alternate" &&
            StoryEngine.Suggest(book, fatal).Count == 0, "deliberately confirmed alternate ending");
        Check.That(Walk(book, choice, "ride-from-door").SceneId == "house-return" &&
            Walk(book, choice, "call-from-door", "request-escort").SceneId == "help-ending", "returning to the decision preserves other outcomes");
        Check.That(!StoryEngine.Start(book).Facts.Contains("warning"), "a fresh opening does not inherit the late scenario");

        var gated = published.Guide.Entries.Single(e => e.Id == "booth-strip");
        Check.That(!published.ContextFor(published.Scene(hall.SceneId), hall).Any(s => s.Contains(gated.Description)),
            "same scene without the remembered photograph omits that observation");
        var recalled = Walk(book, opening, "recall-photo", "open-gate");
        Check.That(published.ContextFor(published.Scene(recalled.SceneId), recalled).Any(s => s.Contains(gated.Description)),
            "remembering the photograph unlocks its public description");
        Check.That(!published.Guide.ForChapter(33).Any(e => e.Id == "private-recognition") &&
            published.Guide.ForChapter(33, author: true).Any(e => e.Id == "private-recognition"), "Karla's private recognition stays author-facing");
        CheckChoicePool();
        CheckDelayedDiscoveries();
        Console.WriteLine("Passed story routes, rule gates, published world disclosure and menu generation.");
    }

    private static Reading Walk(BookEdition book, Reading current, params string[] actions)
    {
        foreach (var id in actions)
        {
            var offered = StoryEngine.Suggest(book, current);
            Check.That(offered.Count == Math.Min(StoryEngine.Available(book, current).Count, 4), $"menu bounds at {current.SceneId}");
            current = StoryEngine.Apply(book, current, id);
        }
        return current;
    }

    private static bool Offers(BookEdition book, Reading current, string id) =>
        StoryEngine.Available(book, current).Any(a => a.Id == id);

    private static void CheckInspection(BookEdition book, Reading reading, string entryId)
    {
        var actionId = "examine-" + entryId;
        var recorded = StoryEngine.Apply(book, reading, actionId);
        Check.That(recorded.Facts.Contains("examined-" + entryId) && recorded.Minute == reading.Minute + 1 &&
            !Offers(book, recorded, actionId) && Offers(book, reading, actionId), "once-only observation of " + entryId);
    }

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
