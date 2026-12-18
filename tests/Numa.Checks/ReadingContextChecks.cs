using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingContextChecks
{
    internal static async Task RunAsync()
    {
        await WeatherOutlookChecks.RunAsync();
        var catalog = new BookCatalog(Program.LatestBookPath("gold-rush"));
        var book = catalog.Current("gold-rush");
        var store = new MemoryStore();
        const string owner = "context-check";
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        await store.GrantBookAsync(owner, book.Book.Id, CancellationToken.None);
        var library = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus);

        Task<ReadingView> Start(string? scenario) => library.StartAsync(book.Book.Id, scenario);
        WeatherOutlook WeatherAt(string scene) => book.Metadata.WeatherByScene?.GetValueOrDefault(scene) ?? new();

        var max = book.Book.Characters.Single(person => person.Name == "Max Morrow");
        var karla = book.Book.Characters.Single(person => person.Name == "Karla");
        var start = book.Book.Scenarios.Single(s => s.Id == "as-" + max.Id);
        var opening = await Start(start.Id);
        Check.That(opening.Context is { Time: "Day 1 · 00:00" } && opening.Context.Changes.Value.Count == 0,
            "the relative story clock starts at the book's minute and the opening has no change badge");
        var arrival = WeatherAt(start.Scene);
        var beforeMidnight = await library.CustomAsync(opening.Id, opening.Revision, "wait 1439 minutes");
        var midnight = await library.CustomAsync(opening.Id, beforeMidnight.Revision, "wait 1 minute");
        Check.That(opening.Context!.Weather == arrival &&
            beforeMidnight.Context is { Time: "Day 1 · 23:59" } && beforeMidnight.Context.Weather == arrival &&
            midnight.Context is { Time: "Day 2 · 00:00" } && midnight.Context.Weather == new WeatherOutlook(arrival.Tomorrow),
            "Gold Rush uses only the arrival day's authored outlook until story midnight");
        opening = await library.ForkAsync(opening.Id, 0);
        var sum = book.Scene(start.Scene).Actions.Single(a => a.Id == start.Scene + ".choice.1");
        var calculated = opening.Choices.Any(c => c.Id == sum.Id)
            ? await library.ChooseAsync(opening.Id, opening.Revision, sum.Id)
            : await library.CustomAsync(opening.Id, opening.Revision, sum.Id);
        Check.That(opening.Minute == start.StartMinute && opening.Context!.Weather == arrival &&
            calculated.Context!.Weather == WeatherAt(sum.To!),
            "an earlier fork restores the opening clock and each scene has its own outlook");
        var rate = book.Book.Facts.Single(f => f.Id == sum.Id + ".knowledge").Label;
        Check.That(calculated.Context!.Changes.Value.Any(change => change.Detail == rate) &&
            calculated.Context.Decisions.Value.Single().Choice == calculated.History[^1].Title,
            "new visible knowledge and the chosen action belong to the saved path");
        var row = await store.GetAsync(owner, calculated.Id);
        var prior = row.Save;
        var actor = calculated.ViewpointId!;
        var hidden = book.Book.Facts.Single(f => f.Id == start.Scene + ".explored" && !f.ReaderVisible);
        var token = new PersonalItem(Guid.NewGuid(), "Blue token", actor, prior.State.SceneId);
        var altered = prior with { State = prior.State with
        {
            PersonalItems = [..prior.State.PersonalItems, token],
            Facts = [..prior.State.Facts, hidden.Id],
            CharacterMemories = [..prior.State.CharacterMemories,
                new(karla.Id, actor, "observed-detail", "Private observation", prior.State.SceneId, prior.State.Revision)]
        }};
        await store.WriteAsync(owner, book, altered, row.Revision);
        var after = await library.GetAsync(calculated.Id);
        var changed = after.Context!.Changes.Value;
        Check.That(changed.Any(c => c.Detail == token.Name && c.Group == "Acquired") &&
            !changed.Any(c => c.Detail == "Private observation" || c.Detail == hidden.Label),
            "inventory additions, hidden facts and other viewpoints' memories remain distinct");

        // Keep the original reading in place while testing a decision older than
        // the first journal page. Neither elapsed time nor navigation replaces it.
        var later = await library.ForkAsync(calculated.Id, 1);
        later = await library.ChooseAsync(later.Id, later.Revision, later.ContinueReading!.Id);
        later = await library.CustomAsync(later.Id, later.Revision, "recall: the sum");
        for (int i = 0; i < 10; i++)
            later = await library.CustomAsync(later.Id, later.Revision, "wait 1 minute");
        Check.That(later.History.Count == 14 && later.Context!.Decisions.Value is [{ Turn: 1 } original] &&
            original.Choice == calculated.History[1].Title,
            "the last decision survives time, memory and navigation controls on later pages");

        var picker = await Start(null);
        Check.That(picker.Context!.Weather == new WeatherOutlook(), "the picker discloses no scene weather");
        Check.That(picker.Context!.Checkpoints.Value.Count == 0, "the viewpoint picker is not a chapter checkpoint");
        var selected = await library.ChoosePersonaAsync(picker.Id, picker.Revision,
            picker.Personas.Single(p => p.Name == karla.Name).ActionId);
        Check.That(selected.ViewpointId == karla.Id && selected.Context!.Changes.Value.Count == 0 &&
            selected.Context.Decisions.Value.Count == 0 &&
            selected.Context.Checkpoints.Value.Single() == new ChapterCheckpoint(selected.Chapter, 1),
            "a newly selected viewpoint inherits no prior actor changes or decisions");
        var maxPicker = await Start(null);
        var party = await library.ChoosePersonaAsync(maxPicker.Id, maxPicker.Revision,
            maxPicker.Personas.Single(p => p.Name == "Max").ActionId);

        var manuscript = await Start("as-source-narrator");
        Check.That(manuscript.Context!.Weather == WeatherAt("role.source-narrator.1"),
            "the manuscript has its own forecast, independent of Max's route");
        var chapter = await library.ChooseAsync(manuscript.Id, manuscript.Revision, manuscript.ContinueReading!.Id);
        Check.That(chapter.Context!.Decisions.Value.Count == 0 &&
            chapter.Context.Checkpoints.Value.SequenceEqual([new ChapterCheckpoint(2, 1), new(1, 0)]),
            "chapter checkpoints use the arrival counter, including the opening");
        var fork = await library.ForkAsync(chapter.Id, chapter.Context.Checkpoints.Value[^1].Turn);
        Check.That(fork.Chapter == 1 && fork.Context!.Checkpoints.Value.Count == 1 &&
            (await library.GetAsync(chapter.Id)).Chapter == 2, "forking a checkpoint preserves the original chapter");
        await using var services = new ServiceCollection().AddLogging().AddSingleton(library)
            .AddSingleton<IJSRuntime>(new NoScript()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await CheckShortcutsAsync(renderer, party);
            var component = await renderer.RenderComponentAsync<ChapterCheckpoints>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ChapterCheckpoints.View)] = chapter }));
            var html = component.ToHtmlString();
            Check.That(html.Contains("Chapter 2") && html.Contains("Opening") && !html.Contains(chapter.History.Last().Text),
                "checkpoint previews reveal reached chapters without copying passage prose");
            var profile = await renderer.RenderComponentAsync<ViewpointProfile>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ViewpointProfile.View)] = calculated, [nameof(ViewpointProfile.Actor)] = calculated.Viewpoint }));
            var card = profile.ToHtmlString();
            Check.That(card.Contains("What changed") && card.Contains("Open calendar") && card.Contains("Open map") &&
                !card.Contains("Current environment") && !card.Contains(rate),
                "the portrait offers a change indicator and clock links without inventing weather or revealing closed details");
            var returning = calculated with { Context = calculated.Context with { SavedAt = DateTimeOffset.UtcNow.AddDays(-3) } };
            var recap = await renderer.RenderComponentAsync<ReaderRecap>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ReaderRecap.View)] = returning }));
            Check.That(recap.ToHtmlString().Contains("3 days ago") && !recap.ToHtmlString().Contains("Recent decisions"),
                "a returning reader can opt into a recap without opening it automatically");
            async Task<string> Details(ReadingView view, bool complete)
            {
                var content = await renderer.RenderComponentAsync<RecapDecisions>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { [nameof(RecapDecisions.View)] = view, [nameof(RecapDecisions.Complete)] = complete }));
                return System.Net.WebUtility.HtmlDecode(content.ToHtmlString());
            }
            var disclosed = await Details(after, true);
            Check.That(disclosed.Contains("What changed on turn 1") && disclosed.Contains(token.Name) &&
                disclosed.Contains("Open turn 1 in journal") && !disclosed.Contains("Private observation") &&
                !disclosed.Contains(hidden.Label), "the recap groups visible changes and links the current decision");
            var clipped = await Details(after, false);
            Check.That(!clipped.Contains(token.Name) && !clipped.Contains("What changed") && !clipped.Contains("Open turn") &&
                !clipped.Contains(rate), "a partial passage discloses neither current changes nor the latest decision");
            var previous = await Details(later, false);
            Check.That(previous.Contains("Open turn 1 in journal") && !previous.Contains("Open turn 13"),
                "an earlier decision stays reachable while a later passage is incomplete");
            var journal = await renderer.RenderComponentAsync<ReadingJournal>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ReadingJournal.View)] = later, [nameof(ReadingJournal.InitialTurn)] = 1 }));
            var expanded = journal.ToHtmlString();
            Check.That(expanded.Contains("Page 2 of 2") && expanded.Contains("aria-expanded=\"true\"") &&
                expanded.Contains("id=\"journal-passage-1\">") && expanded.Contains("Start a new path") &&
                !expanded.Contains("id=\"journal-passage-13\""), "recap navigation opens the exact decision on its journal page");
        });
        Check.That((await library.GetAsync(later.Id)).Revision == later.Revision, "recap and journal navigation leave the story untouched");
        Check.That(provider.Calls == 0, "context, recaps and checkpoints work offline");
        Console.WriteLine("Passed story clock, changes, viewpoint isolation, recap and chapter checkpoint checks.");
    }

    private static async Task CheckShortcutsAsync(HtmlRenderer renderer, ReadingView opening)
    {
        async Task<string> Shortcuts(SourceSegment? segment)
        {
            var component = await renderer.RenderComponentAsync<ReadingShortcuts>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ReadingShortcuts.View)] = opening, [nameof(ReadingShortcuts.Segment)] = segment }));
            return System.Net.WebUtility.HtmlDecode(component.ToHtmlString());
        }

        var full = await Shortcuts(null);
        var cut = await Shortcuts(new([], 20, []));
        var switchable = await Shortcuts(new([], 20, []) { Viewpoints = [new("enter-role.ada", "Ada")] });
        Check.That(switchable.Contains("value=\"enter-role.ada\">Ada</option>") && !switchable.Contains("Karla"),
            "The dropdown offers only the role attached to the visible marker.");
        const string forward = "Read chapter 2", rejoin = "Rejoin the complete book in the next section";
        foreach (var html in new[] { full, cut })
            Check.That(html.Contains("aria-label=\"Remember this page\"") && html.Contains("aria-label=\"Recall saved passages\"") &&
                html.Contains("data-personal-open=\"Remember\"") && html.Contains("data-personal-open=\"Recall\"") &&
                html.Contains("<select") && html.Contains("aria-label=\"Reading as\""),
                "Max's bookmark, recall and character selector remain accessible throughout the passage.");
        var karla = opening.SectionPersonas.Single(p => p.Name == "Karla");
        Check.That(!full.Contains("Continue as Max") && !full.Contains($"value=\"{opening.ContinueReading!.Id}\""),
            "The character list contains only viewpoints. The chapter button is separate.");
        Check.That(Read.DraftScope(opening, 0) != Read.DraftScope(opening with { ViewpointId = "karla" }, 0) &&
            Read.DraftScope(opening, 0) != Read.DraftScope(opening, 1) &&
            Read.DraftScope(opening, 0) == Read.DraftScope(opening with { Revision = opening.Revision + 1 }, 0),
            "Drafts follow a single viewpoint and passage across bookmark-only revisions.");
        Check.That(full.Contains($"aria-label=\"{forward}\"") && full.Contains($"aria-label=\"{rejoin}\"") &&
            full.Contains($"value=\"{karla.ActionId}\"") && !full.Contains("aria-label=\"Keep reading\""),
            "The complete opening offers chapter navigation, a return to the novel and Karla's viewpoint.");
        Check.That(cut.Contains("aria-label=\"Keep reading\"") && !cut.Contains("data-scene-request") &&
            !cut.Contains(forward) && !cut.Contains(rejoin) &&
            !cut.Contains(opening.ContinueReading!.Id) && !cut.Contains(opening.RejoinBook!.Id) && !cut.Contains(karla.ActionId),
            "At an interruption the local page control cannot dispatch a chapter or character change.");

        var decisions = await renderer.RenderComponentAsync<ReaderDecisions>(ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(ReaderDecisions.View)] = opening }));
        var choices = System.Net.WebUtility.HtmlDecode(decisions.ToHtmlString());
        string[] controls = ["Continue as ", "Recall the earlier encounter", "Commit this moment to memory",
            "Remember this page", "Recall saved passages", "Reading as", forward, rejoin];
        Check.That(opening.Choices.Count is >= 2 and <= 4 && !controls.Any(choices.Contains) &&
            opening.Choices.All(c => choices.Contains($"aria-label=\"{c.Label}\"")) &&
            choices.Contains("Let the offer hang for a moment") && choices.Contains("coffee", StringComparison.OrdinalIgnoreCase),
            $"Expected the drink and coffee decisions without controls. Saw {string.Join(" | ", opening.Choices.Select(c => c.Label))}.");

        var question = await renderer.RenderComponentAsync<ReaderDecisions>(ParameterView.FromDictionary(
            new Dictionary<string, object?>
            {
                [nameof(ReaderDecisions.View)] = opening,
                [nameof(ReaderDecisions.Alternatives)] = new ReaderDecisions.Responses(
                    "Which letter?", ["Read the blue letter", "Read the red letter"], "Read the letter")
            }));
        var options = System.Net.WebUtility.HtmlDecode(question.ToHtmlString());
        Check.That(new[] { "Which letter?", "Read the blue letter", "Read the red letter", "Revise request", "Cancel" }
                .All(options.Contains) && !opening.Choices.Any(c => options.Contains(c.Label)),
            "Clarification replaces the current choices and lets the reader revise or cancel the request.");
        var marker = await renderer.RenderComponentAsync<ReaderDecisions>(ParameterView.FromDictionary(
            new Dictionary<string, object?>
            {
                [nameof(ReaderDecisions.View)] = opening,
                [nameof(ReaderDecisions.Segment)] = new SourceSegment([], 42, [new("chart","Check the chart")])
            }));
        var reached = System.Net.WebUtility.HtmlDecode(marker.ToHtmlString());
        Check.That(reached.Contains("Check the chart") && !reached.Contains("Follow-up actions") &&
            !opening.Choices.Any(c => reached.Contains(c.Label)),
            "At a passage break only decisions from the reached text are available.");
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new NotSupportedException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new NotSupportedException();
    }
}
