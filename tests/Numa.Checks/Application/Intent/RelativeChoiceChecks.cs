using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RelativeChoiceChecks
{
    internal static async Task RunAsync()
    {
        var book = IntentCorpus.Edition(false);
        var scene = book.Scenes[0];
        var state = StoryEngine.Start(book);
        var ids = scene.Actions.Select(a => a.Id).ToArray();
        foreach (var (position, phrase) in new (int, string)[]
        {
            (3, "The last choice"), (3, "Last displayed option"), (3, "La dernière, s’il te plaît."),
            (2, "The second to last one"), (2, "Pick the second-to-last choice"), (2, "Penultimate option"),
            (2, "Je prends l’avant-dernière."), (2, "L'avant-dernier choix"), (2, "La pénultième option"),
            (0, "The 1st choice"), (1, "The 2nd option"), (2, "The 3rd one"), (3, "4th choice"),
            (0, "La 1re option"), (0, "Le 1er choix"), (1, "Le 2e choix"), (2, "3ème option"), (3, "La 4e"),
            (0, "I choose the first"), (0, "I'll take the first"), (0, "I’ll take the first."),
            (1, "I pick the second"), (2, "I would like the third one, please."),
            (1, "J’aimerais la deuxième."), (3, "Je voudrais la quatrième, s'il vous plaît.")
        })
        {
            try
            {
                ReaderIntentions.CheckReferences(scene, state, scene.Actions, ReaderIntentions.Normalize(phrase), ids);
                throw new InvalidDataException("A menu request did not ask for confirmation: " + phrase);
            }
            catch (ClarificationNeeded question)
            {
                Check.That(question.Options.SequenceEqual([scene.Actions[position].Label]),
                    "confirm the selected public label for " + phrase);
            }
        }
        foreach (var invalid in new[] { "2", "2nd", "1st option if she agrees", "Only the last one",
            "The 1nd choice", "The 2rd choice", "Le 5e choix", "The last one and the first one",
            "L’avant-dernière si possible", "The penultimate train", "Choose the only", "“The last option”",
            "Take the second\nchoice", "the first" + new string(' ', 160) })
            Check.That(MenuReference.Parse(invalid) == null, "reject ambiguous, conditional or malformed requests");

        var last = MenuReference.Parse("The last one")!.Value;
        var previous = MenuReference.Parse("L’avant-dernière")!.Value;
        Check.That(last.Select(ids[..3]) == ids[2] && previous.Select(ids[..2]) == ids[0] &&
            previous.Select(ids[..1]) == null && last.Select(Array.Empty<string>()) == null &&
            last.Select(ids.Append("hidden").ToArray()) == null,
            "resolve from the end of one bounded page only");
        foreach (var text in new[] { "The only choice", "Only option", "Le seul choix", "Choisir la seule option" })
        {
            var only = MenuReference.Parse(text)!.Value;
            Check.That(only.Select(ids[1..2]) == ids[1] && only.Select(ids) == null && only.Select(ids[..0]) == null,
                "only requires exactly one displayed choice for " + text);
        }
        Check.Throws<InvalidOperationException>(() => ReaderIntentions.ConfirmMenuReference(last,
            [scene.Actions[0]], ids), "a stale last choice cannot substitute an available action");

        var source = IntentCorpus.Edition(false);
        const string first = "Two boxes sit on a table.";
        source.Scenes[0] = new()
        {
            Id = "room", Title = "A table", Location = "Workshop", ViewpointId = "source-narrator",
            ViewpointName = "The workshop", Passage = first + "\n\nA map hangs beside the door.",
            Actions = source.Scenes[0].Actions, Interventions = [new("p1", first.Length, "open-red")]
        };
        var edition = new PublishedBook(source, new(), "relative", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(edition, StoryEngine.Start(source));
        foreach (var phrase in new[] { "The only choice", "La dernière option" })
        {
            try
            {
                await PreviewNavigation.AdvanceAsync(edition, start, null, phrase, () => null, sourcePart: 0);
                throw new InvalidDataException("A relative choice executed without confirmation.");
            }
            catch (ClarificationNeeded question)
            {
                Check.That(question.Options.SequenceEqual(["Open the red box"]) && start.State.Turns.Count == 0,
                    "only the current paragraph's choice can be confirmed");
            }
        }
        Console.WriteLine("Passed relative choices, numeric ordinals, natural requests and source confirmations.");
    }

    internal static async Task GoldRushAsync(BookCatalog catalog)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var identity = new ChapterJumpChecks.Developer("reader-a");
        var reader = new ReaderLibrary(catalog, store, identity, writer, menus);
        var edition = catalog.Current(Program.NikaId);
        var max = NikaPlaytest.Opening(edition, NikaPlaytest.Max);
        var opening = await reader.StartAsync(Program.NikaId, max.Id);
        // The opening has no extra page. Replay Max's first conversation with Karla
        // to exercise a full menu and a separate, paginated list of related actions.
        var karla = edition.Book.Characters.Single(p => p.Name == NikaPlaytest.Karla);
        var conversation = edition.Book.Scenes.Where(s => s.ViewpointId == opening.ViewpointId &&
            CharacterDialogue.Partners(s).Any(p => p.Id == karla.Id)).MinBy(s => s.Chapter)
            ?? throw new InvalidOperationException("No conversation between Max and Karla in this edition.");
        var jump = new ChapterJumpService(reader, store, catalog, identity);
        var view = await reader.OpenAsync(await jump.StartAsync(opening.Id, conversation.Chapter, conversation.ViewpointId, default));
        var browser = ActionBrowser.Open(view) ?? throw new InvalidOperationException("Missing related actions for Max.");
        Check.That(browser.PageCount > 1 && view.Choices.Count >= 3, "the current encounter has multiple pages and distinct menu choices");
        var page = browser.Move(browser.PageCount - 1);
        var single = browser.Filter(page.Choices[^1].Label, "", null);
        var empty = browser.Filter("nothing matching this request", "", null);
        Check.That(reader.ReviewMenuRequest(view, "The last one", 0, page)?.Choice == page.Choices[^1] &&
            reader.ReviewMenuRequest(view, "La seule option", 0, single)?.Choice == single.Choices.Single() &&
            reader.ReviewMenuRequest(view, "The penultimate choice", 0, single) is { Label: null } &&
            reader.ReviewMenuRequest(view, "Le dernier choix", 0, empty) is { Label: null } &&
            reader.ReviewMenuRequest(view, "Only choice", 0) is { Label: null },
            "use the actual visible page, including empty and one-item filters");
        string[] answers = [view.Choices[2].Label, view.Choices[0].Label];
        Check.That(reader.ReviewMenuRequest(view, "The last choice", 0, answers: answers) is { Choice: null } last &&
            last.Label == answers[1] && reader.ReviewMenuRequest(view, "L’avant-dernière", 0, answers: answers)?.Label == answers[0] &&
            reader.ReviewMenuRequest(view, "The only choice", 0, answers: answers) is { Label: null },
            "clarification answers take precedence over the underlying story menu");
        var same = await reader.GetAsync(view.Id);
        Check.That(same.Minute == view.Minute && same.Revision == view.Revision && provider.Calls == 0 &&
            reader.ReviewMenuRequest(same, "The last option", 0, page) is { Label: null },
            "relative requests cost no turn or provider call and a stale page cannot select a choice");
        Console.WriteLine("Passed Nika relative menu, filtered choices and clarification order.");
    }
}
