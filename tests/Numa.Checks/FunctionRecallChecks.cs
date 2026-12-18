using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class FunctionRecallChecks
{
    private static BookEdition Edition(int version = 15) => new()
    {
        Id = "studio", Edition = "1.0", FormatVersion = version, Title = "The studio", Author = "Writer",
        Description = "An errand.", StartScene = "desk", Cover = "cover.png", IncidentalPolicy = new(),
        NarrativeStyle = new() { Perspective = "Third person", Tense = "Past", Tone = "Quiet" },
        PhysicalItems = [
            new("pencil") { Functions = [new("mark") { DisabledBy = ["broken"], FreeGrips = 1 }, new("point")] },
            new("pen") { Functions = [new("mark") { FreeGrips = 1 }] },
            new("chair") { Portable = false, Functions = [new("support") { InPlace = true }] }
        ],
        Scenes = [new()
        {
            Id = "desk", Title = "The desk", ViewpointName = "Jo", Location = "Studio", Chapter = 1,
            Passage = "A pencil, a pen, a key and a sheet lie on the desk. A chair stands by the desk.",
            Surfaces = ["desk", "floor"], AllowIncidentalItems = true,
            InitialPlacements = [new("paper","sheet","desk"), new("graphite","pencil","desk"),
                new("ink","pen","desk"), new("key","key","desk"), new("seat","chair","floor")],
            World = new()
            {
                Body = new("body","standing",2,4,[]),
                Laws = [
                    new("message","A writing tool can mark the sheet.") { RequiresFunction = "mark",
                        Operation = new(["paper"], "marked", "A question is legible on the {item}.")
                            { Command = "Mark the {item} with the {tool}" } },
                    new("rest","A firm seat bears weight.") { Governs = ["rest"], RequiresFunction = "support" },
                    new("pointer","A pencil can serve as a pointer.") { Governs = ["point"], RequiresFunction = "point" },
                    new("cabinet","The key fits the cabinet.") { Governs = ["open"], RequiresTool = "key" }
                ]
            },
            Actions = [
                new() { Id = "rest", Label = "Sit down", Passage = "Jo sat down." },
                new() { Id = "point", Label = "Indicate the line", Passage = "Jo pointed." },
                new() { Id = "open", Label = "Open the cabinet", Passage = "The door swung open." },
                new() { Id = "leave", Label = "Go home", Passage = "Jo left.", To = "home" }
            ]
        }, new() { Id = "home", Title = "Home", Location = "Home", Passage = "The end.", Ending = true }]
    };

    internal static async Task RunAsync()
    {
        Check.Throws<BookValidationException>(() => Edition(14).Validate(), "functions require format 15");
        var invalid = Edition();
        invalid.PhysicalItems.Clear();
        Check.Throws<BookValidationException>(invalid.Validate, "a missing function cannot enable an action");
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(Edition(), JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        var book = package.Book;
        var published = new PublishedBook(book, package.Guide, "checks", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(published, package.StartReading());
        Task<SavedRun> Submit(SavedRun parent, string input) =>
            PreviewNavigation.AdvanceAsync(published, parent, null, input, () => null);
        bool Offers(Reading state, string action) => StoryEngine.ResolveCustom(book, state, action) != null;
        const string pencil = "Mark the sheet with the pencil";
        const string pen = "Mark the sheet with the pen";
        Check.That(Offers(start.State, "Sit down") && !Offers(start.State, pencil),
            "only explicitly stationary functions work in place");
        var held = await Submit(start, "Take the pencil");
        Check.That(Offers(held.State, pencil) && !Offers(held.State, pen) && !Offers(held.State, "Open the cabinet"),
            "equivalent tools respect custody and unique keys");
        var marked = await Submit(held, pencil);
        var alternative = await Submit(await Submit(start, "Take the pen"), pen);
        var restored = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(marked))!;
        Check.That(restored.State.Turns[^1].Attempt?.ToolId == "graphite" &&
            alternative.State.Turns[^1].Attempt?.ToolId == "ink" &&
            CharacterRecall.Assess(book, restored.State, "pencil").Evidence.Any(line => line.Contains(pencil)) &&
            CharacterRecall.Assess(book, alternative.State, "pencil").Kind == RecollectionKind.Unknown &&
            WorldRules.ItemCondition(restored.State, "paper") == "marked" &&
            WorldRules.ItemCondition(held.State, "paper") == null && !Offers(restored.State, pencil),
            "the chosen tool and actual result survive replay and forks");
        var broken = held.State with { ItemConditions = new Dictionary<string, string> { ["graphite"] = "broken" } };
        Check.That(Offers(broken, "Indicate the line") && !Offers(broken, pencil),
            "damage can disable one property while another survives");
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, broken, marked.State.Turns[^1].ActionId),
            "a stale menu cannot authorize a damaged implement");
        var swapped = held.State with { PersonalItems = [held.State.PersonalItems.Single() with { SourceId = "spare" }] };
        Check.That(Offers(swapped, pencil), "a different serviceable pencil can serve the same purpose");
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, swapped, marked.State.Turns[^1].ActionId),
            "a stale command cannot use another copy of a tool");
        var full = await Submit(held, "Take the pen");
        Check.That(!Offers(full.State, pencil) && !Offers(full.State, pen), "check the free grip required to steady the page");
        var hidden = held.State with { PersonalItems = [..held.State.PersonalItems,
            new(Guid.NewGuid(),"sheet","another","desk") { SourceId = "paper" }] };
        Check.That(!Offers(hidden, pencil), "a missing target prevents substitution");

        await CheckRecall(start, published);
        Console.WriteLine("Passed interchangeable tools, conditional damage, recall uncertainty and corrections.");
    }

    private static async Task CheckRecall(SavedRun start, PublishedBook published)
    {
        var book = published.Book;
        CharacterMemory Account(string text, string kind, string actor = "protagonist") =>
            new(actor,"clerk",kind,text,"desk",0,"the clerk") { Topic = "closing time" };
        var first = Account("The office closes at six.", "account-mistaken");
        var second = Account("The office closes at noon.", "account-heard");
        var parent = start.State with { CharacterMemories = [first, Account("A private message.", "account-observed", "other")] };
        RecollectionKind Recall(Reading state, string subject) => CharacterRecall.Assess(book, state, subject).Kind;
        Check.That(Recall(parent,"office") == RecollectionKind.Tentative &&
            Recall(parent,"private message") == RecollectionKind.Unknown &&
            Recall(parent,"empty beach") == RecollectionKind.Unknown, "preserve uncertainty and abstain on unrelated subjects");
        var disagreement = parent with { CharacterMemories = [first,second] };
        Check.That(Recall(disagreement, "closing time") == RecollectionKind.Disputed &&
            Recall(parent with { CharacterMemories = [second] }, "the clerk") == RecollectionKind.Reported,
            "a public topic or an identified speaker can recall an account");
        var edited = await PreviewNavigation.AdvanceAsync(published, start with { State = parent }, null,
            "correct:memory.0=The office closes at four.", () => null);
        Check.That(Recall(edited.State, "office") == RecollectionKind.Corrected &&
            Recall(parent, "office") == RecollectionKind.Tentative, "an edited inference is a correction on its own branch");
        var response = await PreviewNavigation.AdvanceAsync(published, start with { State = disagreement }, null,
            "Recall the office", () => null);
        Check.That(response.Moments[^1].Text.Contains("accounts disagree") && response.Moments[^1].Text.Contains("six") &&
            response.Moments[^1].Text.Contains("noon") && response.State.Minute == parent.Minute &&
            response.State.Facts.SequenceEqual(parent.Facts) && response.State.CharacterMemories.SequenceEqual(disagreement.CharacterMemories),
            "offline recollection can show conflicting accounts without granting knowledge");
        var correction = Account("The office closes at five.", "account-correction") with { Revision = 1 };
        var updated = response.State with { CharacterMemories = [first,second,correction] };
        Check.That(Recall(updated, "office") == RecollectionKind.Corrected &&
            !CharacterRecall.For(book.Scenes[0], updated, "office").Any(text => text.Contains("noon")) &&
            Recall(disagreement, "office") == RecollectionKind.Disputed, "corrections supersede earlier claims only in their reading");
        var observed = parent with { CharacterMemories = [Account("The office has a desk.", "observed-detail")] };
        Check.That(Recall(observed,"office") == RecollectionKind.Direct &&
            Recall(observed,"office windows") == RecollectionKind.Partial &&
            Recall(parent with { CharacterMemories = [second] }, "office") == RecollectionKind.Reported,
            "direct recollection, missing detail and testimony have distinct support");
    }
}
