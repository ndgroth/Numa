using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class OpportunityChecks
{
    private static readonly OpportunityWindow Ticket = new("board", "The sailing", "Tickets expire in five minutes.")
    {
        DeterioratesAfter = 3, ExpiresAfter = 5, ReopensAfter = 10,
        ReserveAction = "reserve", HoldMinutes = 8, WithdrawAction = "cancel", ReopenAction = "recheck",
        Alternatives = ["walk"]
    };

    private static BookEdition Edition(int format = 16, OpportunityWindow? window = null,
        IReadOnlyList<OpportunityWindow>? windows = null, StoryCalendar? calendar = null,
        IReadOnlyList<SpatialRoute>? routes = null) => new()
    {
        Id = "boat", Edition = "1.0", Title = "The boat", Description = "A return journey.", Author = "Writer",
        FormatVersion = format, Cover = "cover.png", StartScene = "dock", IncidentalPolicy = new(), Calendar = calendar,
        NarrativeStyle = new() { Tense = "Past", Perspective = "First person", Tone = "Quiet" },
        PhysicalItems = [new("vase") { Fragile = true }, new("pencil") { Functions = [new("write")] }],
        Scenes = [
            new()
            {
                Id = "dock", Title = "The pier", Location = "Dock", ViewpointName = "Kit",
                Passage = "Tickets expire in five minutes. I need one hand for the rail and one for the form.",
                AllowIncidentalItems = true, Containers = ["bag"], Surfaces = ["desk"],
                InitialPlacements = [new("vase","vase","desk"), new("pencil","pencil","desk")],
                Communication = new() { ["protagonist"] = new() { Speaks = [], Understands = ["English"] } },
                World = new()
                {
                    Opportunities = windows ?? [window ?? Ticket],
                    Routes = routes ?? [],
                    Contexts = [
                        new("call","Answer the phone") { NeedsSpeech = true, Alternatives = ["write","walk"] },
                        new("stairs","hand for the rail") { SecureFragile = true, Alternatives = ["walk"] },
                        new("write","one for the form") { Alternatives = ["walk"] }
                    ],
                    Body = new("body","standing",2,4,[
                        new("stairs") { FreeGrips = 1 }, new("write") { FreeGrips = 1 }
                    ]),
                    Laws = [new("writing","The form needs a writing tool.") { RequiresFunction = "write", Governs = ["write"] }]
                },
                Actions = [
                    new() { Id = "board", Label = "Board the boat", Passage = "I boarded.", To = "end" },
                    new() { Id = "reserve", Label = "Reserve a seat", Passage = "I held a ticket.", Minutes = 1 },
                    new() { Id = "cancel", Label = "Withdraw my request", Passage = "I cancelled." },
                    new() { Id = "recheck", Label = "Check the next sailing", Passage = "Another boat arrived." },
                    new() { Id = "walk", Label = "Walk home", Passage = "I walked.", To = "end" },
                    new() { Id = "call", Label = "Answer the phone", Passage = "I spoke." },
                    new() { Id = "stairs", Label = "Climb the stairs", Passage = "I climbed.", To = "end" },
                    new() { Id = "write", Label = "Write the question", Passage = "I wrote it." }
                ]
            },
            new() { Id = "end", Title = "Home", Location = "Home", Passage = "I arrived.", Ending = true }
        ]
    };

    internal static async Task RunAsync()
    {
        Check.Throws<BookValidationException>(() => Edition(15).Validate(), "opportunities need format 16");
        Check.Throws<BookValidationException>(() => Edition(window: Ticket with { DeterioratesAfter = 6 }).Validate(),
            "a warning must precede expiry");
        Check.Throws<BookValidationException>(() => Edition(window: Ticket with { Evidence = "absent phrase" }).Validate(),
            "opportunities cite the current scene or method");
        Check.Throws<BookValidationException>(() => Edition(window: Ticket with { Alternatives = ["missing"] }).Validate(),
            "an alternative must bind to an actual local decision");
        var book = Edition();
        var published = new PublishedBook(book, new WorldGuide(), "checks", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(published, StoryEngine.Start(book));
        Task<SavedRun> Submit(SavedRun state, string input) =>
            PreviewNavigation.AdvanceAsync(published, state, null, input, () => null);
        static SavedRun Reload(SavedRun run) => JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(run))!;
        bool Offers(SavedRun run, string id) => StoryEngine.Available(book, run.State).Any(a => a.Id == id);
        OpportunityStatus? Status(SavedRun run) => OpportunityWindows.Status(book.Scenes[0], run.State, "board");
        Check.That(Status(start) == OpportunityStatus.Available && Offers(start,"reserve") && !Offers(start,"recheck") &&
            StoryTime.Visible(book, book.Scenes[0], start.State).Any(t => t.Contains("last call in 3 min")),
            "the initial opportunity exposes its known decision time");
        var warning = Reload(await Submit(start, "wait 24 hours"));
        var expired = await Submit(warning, "wait 15 minutes");
        var renewed = await Submit(expired, "wait 15 minutes");
        Check.That(Status(warning) == OpportunityStatus.Deteriorating && warning.State.Minute == 3 &&
            Status(expired) == OpportunityStatus.Expired && expired.State.Minute == 5 && !Offers(expired,"board") &&
            Status(renewed) == OpportunityStatus.Reopened && renewed.State.Minute == 15 && Offers(renewed,"board"),
            "ordinary wait stops at the warning, expiry and next known opening");
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, expired.State, "board"),
            "a stale choice cannot redeem the expired offer");
        var held = Reload(await Submit(warning, "Reserve a seat"));
        var six = await Submit(held, "wait 2 minutes");
        var withdrawn = await Submit(six, "Withdraw my request");
        var checkedAgain = await Submit(withdrawn, "Check the next sailing");
        Check.That(Status(six) == OpportunityStatus.Reserved && Offers(six,"board") && !Offers(six,"reserve") &&
            Status(withdrawn) == OpportunityStatus.Withdrawn && !Offers(withdrawn,"board") &&
            Status(checkedAgain) == OpportunityStatus.Reopened && Offers(checkedAgain,"board") &&
            Status(expired) == OpportunityStatus.Expired, "reservation, withdrawal and explicit renewal survive independent branches");

        var carrying = await Submit(start, "Take the vase");
        var busy = await Submit(carrying, "Take the pencil");
        Check.That(!Offers(carrying, "stairs") && !Offers(carrying, "write") && !Offers(busy, "write"),
            "a loose fragile item blocks travel while the tool and a free grip are jointly required for writing");
        var storage = await Alternatives(published, busy, "Climb the stairs");
        Check.That(storage.Options.Contains("Put the vase in the bag") && !storage.Options.Contains("Board the boat") &&
            (await Alternatives(published, busy, "Answer the phone")).Options.SequenceEqual(["Walk home"]),
            "blocked requests only suggest relevant eligible actions");
        var ready = Reload(await Submit(busy, "Put the vase in the bag"));
        Check.That(Offers(ready, "stairs") && Offers(ready, "write") && !Offers(ready, "call") &&
            (await Alternatives(published, ready, "Answer the phone")).Options.Contains("Write the question") &&
            (await Submit(ready, "Write the question")).State.Turns[^1].ActionId == "write",
            "the alternative is offered only after securing the load and freeing a grip");
        await TestEdition("gold-rush", Program.GoldRushEdition, "away-desk", "away-dependent",
            "ask-for-return", "ask-for-phone", "rest-in-private");
        await TestEdition("the-last-beacon", "1.2.1", "ticket-window", null,
            "give-time", "press-for-name", "step-outside");
        Studio();
        Console.WriteLine("Passed changing opportunities and contextual responses in Gold Rush and The Last Beacon.");
    }

    private static void Studio()
    {
        const string text = "The ferry sails in five minutes. I can call the clerk or go home.";
        var source = new ImportedBook("Ferry.pdf", "ferry", 1, [new(1, "The wharf", [new("pier", 1, 1, text)])], []);
        var citation = new StudioEvidence("pier", text);
        var window = new OpportunityWindow("Board the ferry", "Ferry", "The ferry sails in five minutes.")
            { ExpiresAfter = 5, Alternatives = ["Go home"] };
        var call = new ContextDemand("Call the clerk", "call the clerk") { NeedsSpeech = true, Alternatives = ["Go home"] };
        var scene = new AdaptedScene(1, 1, "ari", "The wharf", "Dock", text, [], [], [citation], [],
            [new("Call the clerk", "I call.", "", null, null, "", ""),
                new("Board the ferry", "I step aboard.", "", null, null, "", ""),
                new("Go home", "I leave.", "", null, null, "", "")])
        {
            World = new() { Opportunities = [new(window,"source",citation)], Contexts = [new(call,"source",citation)] }
        };
        var draft = new StudioDraft(new("A summer", "Dock", ["Follow the timetable."], [], [citation]),
            [new("ari", "Ari", [], "A traveller.", "", "", [citation])], [scene]);
        var temp = Directory.CreateTempSubdirectory("numa-opportunity-");
        try
        {
            var directory = Path.Combine(temp.FullName, "edition");
            EditionCompiler.Write(directory, "ferry", "1.0", "The wharf", "Writer", draft, source, ["ari"]);
            var package = StoryPackage.Load(directory);
            var opening = package.StartReading("as-ari");
            var published = package.Book.FindScene(opening.SceneId)!;
            var later = PhysicalItems.Wait(package.Book, opening, "wait 20 minutes")!.Value.State;
            Check.That(package.Book.FormatVersion == 16 &&
                published.World!.Contexts!.Single().ActionId == published.Actions.Single(a => a.Label == call.ActionId).Id &&
                StoryEngine.ResolveCustom(package.Book, opening, window.ActionId) != null &&
                StoryEngine.ResolveCustom(package.Book, later, window.ActionId) == null &&
                StoryEngine.ResolveCustom(package.Book, later, "Go home") != null,
                "Studio compiles cited labels to stable IDs and rechecks the published opportunity at expiry");
        }
        finally { temp.Delete(true); }
    }

    private static async Task<ClarificationNeeded> Alternatives(PublishedBook book, SavedRun reading, string request)
    {
        try
        {
            await PreviewNavigation.AdvanceAsync(book, reading, null, request, () => null);
            throw new InvalidOperationException("The blocked request was committed.");
        }
        catch (ClarificationNeeded question) { return question; }
    }

    // Exercise the existing choices and passages with temporary constraints.
    // These are branch probes, never proposed changes to either source book.
    private static async Task TestEdition(string id, string edition, string entry, string? scenario,
        string offer, string voice, string alternative)
    {
        var path = Program.TestEditionPath(Program.FindBooks(), id, edition);
        var source = JsonNode.Parse(await File.ReadAllBytesAsync(Path.Combine(path, "book.json")))!;
        var scene = source["scenes"]!.AsArray().Single(s => s!["id"]!.GetValue<string>() == entry)!;
        string Label(string actionId) => scene["actions"]!.AsArray()
            .Single(a => a!["id"]!.GetValue<string>() == actionId)!["label"]!.GetValue<string>();
        var window = new OpportunityWindow(offer, Label(offer), Label(offer)) { UntilWait = true, Alternatives = [alternative] };
        var context = new ContextDemand(voice, Label(voice)) { NeedsSpeech = true, Alternatives = [alternative] };
        source["formatVersion"] = Math.Max(16, source["formatVersion"]?.GetValue<int>() ?? 0);
        scene["world"] = JsonSerializer.SerializeToNode(new SceneWorld { Opportunities = [window], Contexts = [context] },
            JsonSerializerOptions.Web);
        scene["communication"] = JsonNode.Parse("""{"protagonist":{"speaks":[]}}""");
        var modules = Path.Combine(path, "world");
        var fragments = Directory.Exists(modules) ? Directory.GetFiles(modules, "*.json")
            .Select(file => (Path.GetFileName(file), File.ReadAllBytes(file))).ToArray() : [];
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(source),
            await File.ReadAllBytesAsync(Path.Combine(path, "world.json")), fragments);
        var book = new PublishedBook(package.Book, package.Guide, "checks", new Dictionary<string,string>());
        var start = PreviewNavigation.Open(book, package.StartReading(scenario));
        var waited = await PreviewNavigation.AdvanceAsync(book, start, null, "wait 24 hours", () => null);
        Check.That(StoryEngine.ResolveCustom(package.Book, start.State, Label(offer)) == offer &&
            StoryEngine.ResolveCustom(package.Book, waited.State, Label(offer)) == null && waited.State.Minute == start.State.Minute + 1440 &&
            (await Alternatives(book, waited, Label(offer))).Options.SequenceEqual([Label(alternative)]) &&
            (await Alternatives(book, start, Label(voice))).Options.SequenceEqual([Label(alternative)]),
            $"{id} respects the uncertain availability after a real wait and uses its available alternative during a speech restriction");
        if (id == "gold-rush")
        {
            var choice = await PreviewNavigation.AdvanceAsync(book, start, null, "wait", () => null);
            Check.That(choice.State.Turns[^1].ActionId == alternative, "an authored wait alias remains an ordinary action");
        }
    }
}
