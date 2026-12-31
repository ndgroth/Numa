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
        var catalog = new BookCatalog(Program.LatestBookPath(Program.NikaId));
        var book = catalog.Current(Program.NikaId);
        var store = new MemoryStore();
        const string owner = "context-check";
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        await store.GrantBookAsync(owner, book.Book.Id, CancellationToken.None);
        var library = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus);

        Task<ReadingView> Start(string? scenario) => library.StartAsync(book.Book.Id, scenario);
        WeatherOutlook WeatherAt(string scene) => book.Metadata.WeatherByScene?.GetValueOrDefault(scene) ?? new();

        var karla = book.Book.Characters.Single(person => person.Name == NikaPlaytest.Karla);
        // Bell has an explicit opening decision that grants a visible observation.
        var start = NikaPlaytest.Opening(book, "Dr. Elizabeth Bell");
        var opening = await Start(start.Id);
        var untimed = start.StartMinute == 0;
        Check.That(opening.Context is { } context && context.RelativeTime == untimed &&
            context.Time == (untimed ? "Time unspecified" : "Day 1 · 12:30") && context.Changes.Value.Count == 0,
            "open at the edition's specified time, with no invented midnight for earlier editions");
        var arrival = WeatherAt(start.Scene);
        var beforeMidnight = await library.CustomAsync(opening.Id, opening.Revision, "wait until 23:59");
        var midnight = await library.CustomAsync(opening.Id, beforeMidnight.Revision, "wait 1 minute");
        var late = await library.ForkAsync(opening.Id, 1);
        var nextDay = await library.CustomAsync(late.Id, late.Revision, "J’attends jusqu’à 0 h 04.", late.SubmissionId);
        Check.That(nextDay.Context?.Time == (untimed ? "1 day 4 min elapsed" : "Day 2 · 00:04") &&
            nextDay.Plans?.TimeOfDay == new TimeOnly(0, 4) &&
            nextDay.History.Count == late.History.Count + 1 &&
            (await library.GetAsync(late.Id)).Minute == 1444 && (await library.GetAsync(opening.Id)).Minute == 1440,
            "a clock request rolls into the next story day and reloads without moving the original path");
        foreach (var request in new[] { "Wait until 00:04", "Wait until 23:60", "Attendre jusqu’à 24h" })
            await Check.ThrowsAsync<InvalidOperationException>(
                () => library.CustomAsync(nextDay.Id, nextDay.Revision, request, nextDay.SubmissionId),
                "a same-time or impossible wait does not skip a story day");
        Check.That((await library.GetAsync(late.Id)).Revision == nextDay.Revision, "invalid clock requests add no turn");
        Check.That(opening.Context!.Weather == arrival &&
            beforeMidnight.Context?.Time == (untimed ? "23 h 59 min elapsed" : "Day 1 · 23:59") &&
            beforeMidnight.Context.Weather == arrival &&
            midnight.Context?.Time == (untimed ? "1 day elapsed" : "Day 2 · 00:00") &&
            midnight.Context.Weather == new WeatherOutlook(arrival.Tomorrow),
            "Nika uses only the arrival day's authored outlook until story midnight");
        opening = await library.ForkAsync(opening.Id, 0);
        var decision = book.Scene(start.Scene).Actions.Single(a => a.Label == "Remember the door");
        var remembered = await library.ChooseAsync(opening.Id, opening.Revision, decision.Id);
        Check.That(opening.Minute == start.StartMinute && opening.Context!.Weather == arrival &&
            remembered.Context!.Weather == WeatherAt(decision.To!),
            "an earlier fork restores the opening clock and each scene has its own outlook");
        var observation = book.Book.Facts.Single(f => decision.Add.Contains(f.Id) && f.Kind == "knowledge" && f.ReaderVisible).Label;
        Check.That(remembered.Context!.Changes.Value.Any(change => change.Detail == observation) &&
            remembered.Context.Decisions.Value.Single().Choice == remembered.History[^1].Title,
            "new visible knowledge and the chosen action belong to the saved path");
        var row = await store.GetAsync(owner, remembered.Id);
        var prior = row.Save;
        var actor = remembered.ViewpointId!;
        var hidden = book.Book.Facts.First(f => !f.ReaderVisible && f.Kind == "event" && !prior.State.Facts.Contains(f.Id));
        var token = new PersonalItem(Guid.NewGuid(), "Blue token", actor, prior.State.SceneId);
        var altered = prior with { State = prior.State with
        {
            PersonalItems = [..prior.State.PersonalItems, token],
            Facts = [..prior.State.Facts, hidden.Id],
            CharacterMemories = [..prior.State.CharacterMemories,
                new(karla.Id, actor, "observed-detail", "Private observation", prior.State.SceneId, prior.State.Revision)]
        }};
        await store.WriteAsync(owner, book, altered, row.Revision);
        var after = await library.GetAsync(remembered.Id);
        var changed = after.Context!.Changes.Value;
        Check.That(changed.Any(c => c.Detail == token.Name && c.Group == "Acquired") &&
            !changed.Any(c => c.Detail == "Private observation" || c.Detail == hidden.Label),
            "inventory additions, hidden facts and other viewpoints' memories remain distinct");

        // Keep the original reading in place while testing a decision older than
        // the first journal page. Neither elapsed time nor navigation replaces it.
        var later = await library.ForkAsync(remembered.Id, 1);
        later = await library.ChooseAsync(later.Id, later.Revision, later.ContinueReading!.Id);
        later = await library.CustomAsync(later.Id, later.Revision, "recall: the door");
        for (int i = 0; i < 10; i++)
            later = await library.CustomAsync(later.Id, later.Revision, "wait 1 minute");
        Check.That(later.History.Count == 14 && later.Context!.Decisions.Value is [{ Turn: 1 } original] &&
            original.Choice == remembered.History[1].Title,
            "the last decision survives time, memory and navigation controls on later pages");
        later = await library.BookmarkAsync(later.Id, later.Revision);
        var marked = (await library.GetAsync(later.Id)).Context!.Checkpoints.Value;
        Check.That(marked.Count > 1 && marked[0].Bookmarked && marked[0].Turn < later.History.Count - 1 &&
            marked[0].Viewpoint == later.ViewpointName && !marked.Skip(1).Any(c => c.Bookmarked),
            "a bookmark well after chapter entry belongs to that visit alone after reload");

        var picker = await Start(null);
        Check.That(picker.Context!.Weather == new WeatherOutlook(), "the picker discloses no scene weather");
        Check.That(picker.Context!.Checkpoints.Value.Count == 0, "the viewpoint picker is not a chapter checkpoint");
        var selected = await library.ChoosePersonaAsync(picker.Id, picker.Revision,
            picker.Personas.Single(p => p.Name == karla.Name).ActionId);
        Check.That(selected.ViewpointId == karla.Id && selected.Context!.Changes.Value.Count == 0 &&
            selected.Context.Decisions.Value.Count == 0 &&
            selected.Context.Checkpoints.Value.Single() == new ChapterCheckpoint(selected.Chapter, 1, selected.ViewpointName, false),
            "a newly selected viewpoint inherits no prior actor changes or decisions");
        var maxPicker = await Start(null);
        var party = await library.ChoosePersonaAsync(maxPicker.Id, maxPicker.Revision,
            maxPicker.Personas.Single(p => p.Name == NikaPlaytest.Max).ActionId);

        var manuscript = await Start("as-source-narrator");
        Check.That(manuscript.Context!.Weather == WeatherAt("role.source-narrator.1"),
            "the manuscript has its own forecast, independent of Max's route");
        var chapter = await library.ChooseAsync(manuscript.Id, manuscript.Revision, manuscript.ContinueReading!.Id);
        Check.That(chapter.Context!.Decisions.Value.Count == 0 &&
            chapter.Context.Checkpoints.Value.SequenceEqual([new ChapterCheckpoint(2, 1, chapter.ViewpointName, false),
                new(1, 0, manuscript.ViewpointName, false)]),
            "chapter checkpoints use the arrival counter, including the opening");
        var fork = await library.ForkAsync(chapter.Id, chapter.Context.Checkpoints.Value[^1].Turn);
        Check.That(fork.Chapter == 1 && fork.Context!.Checkpoints.Value.Count == 1 &&
            (await library.GetAsync(chapter.Id)).Chapter == 2, "forking a checkpoint preserves the original chapter");
        await using var services = new ServiceCollection().AddLogging().AddSingleton(library)
            .AddSingleton<IJSRuntime>(new NoScript()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await CheckShortcutsAsync(renderer, party, manuscript);
            await CheckChapterBrowserAsync(renderer);
            var component = await renderer.RenderComponentAsync<ChapterCheckpoints>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ChapterCheckpoints.View)] = chapter }));
            var html = component.ToHtmlString();
            Check.That(html.Contains("Chapter 2") && html.Contains("Opening") && !html.Contains(chapter.History.Last().Text),
                "checkpoint previews reveal reached chapters without copying passage prose");
            var profile = await renderer.RenderComponentAsync<ViewpointProfile>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ViewpointProfile.View)] = remembered, [nameof(ViewpointProfile.Actor)] = remembered.Viewpoint }));
            var card = profile.ToHtmlString();
            Check.That(card.Contains("What changed") && card.Contains("Open calendar") && card.Contains("viewpoint-name") &&
                card.Contains("time-of-day") && card.Contains("numa-story-time") && card.Contains("numa-page-weather") &&
                !card.Contains("<details") && !card.Contains("Open map") &&
                !card.Contains("Current environment") && !card.Contains(observation),
                "the portrait keeps the name, clock, weather and change indicator without a location disclosure");
            var returning = remembered with { Context = remembered.Context with { SavedAt = DateTimeOffset.UtcNow.AddDays(-3) } };
            var recap = await renderer.RenderComponentAsync<ReaderRecap>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ReaderRecap.View)] = returning }));
            Check.That(recap.ToHtmlString().Contains("Last save 3 days ago") && !recap.ToHtmlString().Contains("Recent decisions"),
                "a returning reader can opt into a recap without opening it automatically");
            var engaged=await renderer.RenderComponentAsync<ReaderRecap>(ParameterView.FromDictionary(
                new Dictionary<string,object?> { [nameof(ReaderRecap.View)]=returning,
                    [nameof(ReaderRecap.Reminder)]=new ReadingReminder(5,true,"private excerpt",DateTimeOffset.UtcNow.AddDays(-6)) }));
            var reminderHtml=engaged.ToHtmlString();
            Check.That(reminderHtml.Contains("Listened 6 days ago") && !reminderHtml.Contains("3 days ago") &&
                !reminderHtml.Contains("private excerpt") && !reminderHtml.Contains("Recent decisions"),
                "A later metadata save obscured the last engagement or opened the private recap.");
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
                !clipped.Contains(observation), "a partial passage discloses neither current changes nor the latest decision");
            var previous = await Details(later, false);
            Check.That(previous.Contains("Open turn 1 in journal") && !previous.Contains("Open turn 13"),
                "an earlier decision stays reachable while a later passage is incomplete");
            var journal = await renderer.RenderComponentAsync<ReadingJournal>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ReadingJournal.View)] = later, [nameof(ReadingJournal.InitialTurn)] = 1 }));
            var expanded = journal.ToHtmlString();
            Check.That(expanded.Contains("Page 2 of 2") && expanded.Contains("aria-expanded=\"true\"") &&
                expanded.Contains("id=\"journal-passage-1\">") && expanded.Contains("Start a new path") &&
                expanded.Contains("Bookmark this turn") &&
                !expanded.Contains("id=\"journal-passage-13\""), "recap navigation opens the exact decision on its journal page");
            Check.That(expanded.Contains("Go to turn") && expanded.Contains("Latest turn") &&
                expanded.Contains("Journal order") && expanded.Contains("Earlier turn") && expanded.Contains("Later turn"),
                "readers can navigate from an early turn across pages or jump directly to a later entry");
        });
        Check.That((await library.GetAsync(later.Id)).Revision == later.Revision, "recap and journal navigation leave the story untouched");
        Check.That(provider.Calls == 0, "context, recaps and checkpoints work offline");
        Console.WriteLine("Passed story clock, changes, viewpoint isolation, recap and chapter checkpoint checks.");
    }

    private static async Task CheckChapterBrowserAsync(HtmlRenderer renderer)
    {
        var turns = Enumerable.Range(0, 18);
        var checkpoints = turns.Reverse().Select(i => new ChapterCheckpoint(
            i == 17 ? 1 : i + 1, i, i % 2 == 0 ? "Kit" : "Rae", i is 0 or 14)).ToArray();
        var view = new ReadingView(Guid.NewGuid(), 18, "bay", "Bay", "Home", "Port", 1, 18, null, false,
            [], [], [], turns.Select(i => new HistoryCard(i, "Hidden choice", "Hidden prose", i)).ToArray(),
            [new(0, "Hidden bookmark"), new(14, "Hidden bookmark")], [], "Rae")
        {
            ChapterLabels = ["King’s Quay", .. Enumerable.Range(2, 16).Select(n => $"Part {n}"), "Future chapter"],
            Context = new("Day 1", DateTimeOffset.UtcNow, new(() => []), new(() => []),
                new(() => [new(18, 18, "Unseen", false), .. checkpoints]))
        };
        var browser = new ChapterBrowser(view);
        Check.That(browser.Total == 18 && browser.Pages == 3 && browser.Entries.Count() == 8 &&
            browser.Current?.Turn == 17 && browser.Viewpoints.SequenceEqual(["Kit", "Rae"]),
            "only reached visits supply checkpoint filters and the latest visit identifies the current chapter");
        browser.Query = " KING'S   quay ";
        browser.Filter();
        Check.That(browser.Entries.Select(c => c.Turn).SequenceEqual([17, 0]),
            "search displayed labels while retaining multiple visits to the same chapter");
        browser.Viewpoint = "Kit";
        browser.BookmarksOnly = true;
        browser.Sort = ChapterBrowser.Order.Reading;
        browser.Filter();
        Check.That(browser.Entries.Single().Turn == 0, "combine viewpoint, visit bookmarks and label search");
        browser.Query = "";
        browser.Filter();
        Check.That(browser.Entries.Select(c => c.Turn).SequenceEqual([0, 14]), "bookmarks in reading order");
        browser.Viewpoint = "Rae";
        browser.Filter();
        Check.That(browser.Count == 0 && browser.Page == 0, "no matching visits leave an empty first page");
        browser.ShowCurrent();
        Check.That(!browser.Filtered && browser.Page == 2 && browser.Entries.Last() == browser.Current,
            "returning from no results restores the page of the latest visit, retaining reading order");
        browser.Viewpoint = "Rae";
        browser.Filter();
        browser.ShowCurrent();
        Check.That(browser.Filtered && browser.Page == 1 && browser.Entries.Single().Turn == 17,
            "a filter including the current visit stays active when jumping to it");
        var picker = view with { Personas = [new("choose", "Reader", [], null, 1)] };
        Check.That(new ChapterBrowser(picker).Total == 0, "the viewpoint picker cannot expose chapter navigation");
        var component = await renderer.RenderComponentAsync<ChapterCheckpoints>(ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(ChapterCheckpoints.View)] = view }));
        var html = System.Net.WebUtility.HtmlDecode(component.ToHtmlString());
        Check.That(html.Contains("Chapter King’s Quay · Current") && html.Contains("aria-current=\"step\"") &&
            html.Contains("Turn 14") && html.Contains("Bookmarked visits only") && html.Contains("Show current chapter") &&
            html.Contains("Page 1 of 3") && html.Contains("Viewpoint at entry") && html.Contains("Reading order") &&
            !html.Contains("Turn 9") && !html.Contains("Future chapter") && !html.Contains("Unseen") && !html.Contains("Hidden"),
            "a bounded chapter page renders the controls and reached labels without disclosing prose or bookmark titles");
        Console.WriteLine("Passed chapter labels, viewpoint and bookmark filters, visit order and current chapter navigation.");
    }

    private static async Task CheckShortcutsAsync(HtmlRenderer renderer, ReadingView opening, ReadingView manuscript)
    {
        async Task<string> Shortcuts(SourceSegment? segment, ReadingView? view = null)
        {
            var component = await renderer.RenderComponentAsync<ReadingShortcuts>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ReadingShortcuts.View)] = view ?? opening, [nameof(ReadingShortcuts.Segment)] = segment }));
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
        var karla = manuscript.SectionPersonas.First(p => p.Name == NikaPlaytest.Karla);
        var chapterMenu = await Shortcuts(null, manuscript);
        var beforeMarker = await Shortcuts(manuscript.SourceSegments[0], manuscript);
        Check.That(chapterMenu.Contains($"value=\"{karla.ActionId}\"") && !beforeMarker.Contains(karla.ActionId),
            "The complete chapter offers Karla's viewpoint only past the manuscript interruption.");
        Check.That(!full.Contains("Continue as Max") && !full.Contains($"value=\"{opening.ContinueReading!.Id}\""),
            "The character list contains only viewpoints. The chapter button is separate.");
        Check.That(Read.DraftScope(opening, 0) != Read.DraftScope(opening with { ViewpointId = "karla" }, 0) &&
            Read.DraftScope(opening, 0) != Read.DraftScope(opening, 1) &&
            Read.DraftScope(opening, 0) == Read.DraftScope(opening with { Revision = opening.Revision + 1 }, 0),
            "Drafts follow a single viewpoint and passage across bookmark-only revisions.");
        Check.That(full.Contains($"aria-label=\"{forward}\"") && full.Contains($"aria-label=\"{rejoin}\"") &&
            !full.Contains("aria-label=\"Keep reading\""),
            "The complete opening offers chapter navigation and a return to the novel.");
        Check.That(cut.Contains("aria-label=\"Keep reading\"") && !cut.Contains("data-scene-request") &&
            !cut.Contains(forward) && !cut.Contains(rejoin) &&
            !cut.Contains(opening.ContinueReading!.Id) && !cut.Contains(opening.RejoinBook!.Id) && !cut.Contains(karla.ActionId),
            "At an interruption the local page control cannot dispatch a chapter or character change.");

        async Task<string> Footer(ReadingView view, SourceSegment? segment = null)
        {
            var component = await renderer.RenderComponentAsync<PageContinuation>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(PageContinuation.View)] = view, [nameof(PageContinuation.Segment)] = segment }));
            return System.Net.WebUtility.HtmlDecode(component.ToHtmlString());
        }

        const string arrow = "aria-keyshortcuts=\"ArrowRight\"";
        var page = await Footer(opening);
        var moment = await Footer(opening, new([], 20, []));
        Check.That(page.Contains("aria-label=\"Next chapter\"") && page.Contains("data-scene-request") && page.Contains(arrow) &&
            moment.Contains("aria-label=\"Keep reading\"") && moment.Contains(arrow) && !moment.Contains("data-scene-request"),
            "The last page offers Max's actual chapter link, while a cut can only move to the next local passage.");
        var manual = await Footer(opening with { Generation = opening.Generation with { Mode = GenerationMode.FullyDynamic } });
        var sameChapter = await Footer(opening with
        {
            ContinueReading = new("forward", "Continue reading") { Destination = new(opening.Chapter, false) }
        });
        Check.That(sameChapter.Contains("aria-label=\"Next\"") && sameChapter.Contains(arrow),
            "Continuing within the chapter is a normal page turn.");
        var skip = await Footer(opening with
        {
            ChapterLabels = ["I", "II", "III", "IV", "V"],
            ContinueReading = new("forward", "Read chapter V") { Destination = new(5, false) }
        });
        var memory = await Footer(opening with
        {
            ContinueReading = new("forward", "Continue without keeping this memory") { Destination = new(2, false, true) }
        });
        var finish = await Footer(opening with
        {
            ContinueReading = new("finish", "Finish reading") { Destination = new(1, true) }
        });
        var returnToBook = await Footer(opening with { ContinueReading = null });
        Check.That(skip.Contains("Next · Chapter V") && memory.Contains("Continue without keeping this memory") &&
            finish.Contains("Finish reading") && returnToBook.Contains("Rejoin") &&
            new[] { manual, skip, memory, finish, returnToBook }.All(markup => markup.Contains("data-page-continue") && !markup.Contains(arrow)),
            "Chapter skips disclose the destination. Skips, memory decisions, endings, rejoining and potentially paid turns require an explicit click.");
        Check.That(!(await Footer(opening with { ContinueReading = null, RejoinBook = null })).Contains("data-page-continue") &&
            !(await Footer(opening with { Ended = true })).Contains("data-page-continue"),
            "Neither ordinary choices nor finished readings can supply Next.");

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
