using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ActionBrowserChecks
{
    internal static async Task RunAsync()
    {
        await GoldRushAsync();
        var temp = Directory.CreateTempSubdirectory("numa-action-browser-");
        try
        {
            var book = SocialDynamicsChecks.Edition(23);
            var scene = book.Scenes[0];
            for (int i = 1; i <= 10; i++)
                scene.Actions.Add(new()
                {
                    Id = $"district-{i}", Label = $"Review district {i} with {(i % 2 == 0 ? "Vela" : "Tam")}",
                    Minutes = i, Passage = $"Ori studies the papers from district {i}."
                });
            const string privateGoal = "Vela privately wants the council seat.";
            scene.Actions.Add(new() { Id = "private-goal", Label = privateGoal, Passage = "The chamber falls silent." });
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName, book);
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, true);
            var reader = new ReaderLibrary(catalog, store, new TestIdentity("browser"), writer, menus);
            var view = await reader.StartAsync(book.Id);
            var original = view.Choices.ToArray();
            var browser = ActionBrowser.Open(view)!;
            var pages = Enumerable.Range(0, browser.PageCount).Select(browser.Move).ToArray();
            var choices = pages.SelectMany(p => p.Choices).ToArray();
            Check.That(pages.Length >= 3 && pages.All(p => p.Choices.Count is > 0 and <= 4) &&
                choices.Distinct().Count() == browser.Total && !choices.Intersect(original).Any() &&
                !choices.Any(c => c.Id is "entrust" or "private-goal") &&
                browser.Move(int.MaxValue).Page == pages.Length - 1 && browser.Move(-1).Page == 0,
                "extra decisions are distinct, bounded, safe, eligible and separate from saved suggestions");
            Check.That(!ActionBrowser.CanOpen(view with { Ended = true }) &&
                !ActionBrowser.CanOpen(view with { SourceSegments = [new([], 1, [])] }) &&
                !ActionBrowser.CanOpen(view with { Plans = view.Plans! with { Freedom = NarrativeFreedom.Faithful } }),
                "the browser stays closed at endings, source cuts and faithful readings");
            var filtered = pages[^1].Filter("DISTRICT   review", "Vela", 6);
            Check.That(filtered.Page == 0 && filtered.People.Contains("Vela") &&
                filtered.Choices.Select(c => c.Id).SequenceEqual(["district-2", "district-4", "district-6"]) &&
                filtered.Hint(filtered.Choices[^1]) is { Minutes: 6, Estimate: not null } &&
                filtered.Filter("district", "Vela", 1).Total == 0 && filtered.Filter("", "", null).Total == browser.Total &&
                filtered.Filter("district-2", "", null).Total == 0 && filtered.Filter("", "Unknown", null).Total == 0,
                "filters use only public words, known contacts and full durations, with an inclusive time limit");
            var ambiguous = view with { Contacts = [..view.Contacts, new("second", "Vela", [])] };
            Check.That(!ActionBrowser.Open(ambiguous)!.People.Contains("Vela") &&
                !browser.BelongsTo(ambiguous), "a shared display name cannot select a different contact");
            var selected = filtered.Choices[^1];
            Check.That(ReaderActions.SpokenChoice(filtered.Choices, 2, selected.Label) == selected &&
                ReaderActions.SpokenChoice(filtered.Choices, 1, selected.Label) == null,
                "spoken numbering is relative to the displayed page");
            CheckTiming(view);
            var ordered = browser.Filter(new(ShortestFirst: true, ExcludePauses: true, ExcludeCautions: true))
                .Filter("district", "", 9).Move(1);
            Check.That(ordered.Page == 1 && ordered.Time.ShortestFirst && ordered.Time.ExcludePauses &&
                ordered.Time.ExcludeCautions && ordered.Choices.Select(c => c.Id)
                    .SequenceEqual(["district-5", "district-6", "district-7", "district-8"]) &&
                ordered.Filter("district", "Vela", 6).Choices.SequenceEqual(filtered.Choices) &&
                ordered.Clear() is { Filtered:false, Page:0 } reset && reset.Choices.SequenceEqual(browser.Choices),
                "changing text or person and paging retain time controls while clearing restores the original order");
            Check.That(view.ActionChoices().SequenceEqual(original.Concat(choices)) &&
                reader.ReviewMenuRequest(view, "The last choice", 0)?.Choice == choices[^1],
                "the inline list preserves the saved order and includes all public additional actions");
            var pageChoices = new ChoicePage(0, 10) { VisibleMask = 0b10100000 };
            Check.That(reader.ReviewMenuRequest(view, "The first choice", 0, page: pageChoices)?.Choice == view.ActionChoices()[5] &&
                reader.ReviewMenuRequest(view, "The last choice", 0, page: pageChoices)?.Choice == view.ActionChoices()[7] &&
                reader.ReviewMenuRequest(view, "Choice 3", 0, page: pageChoices) is { Label: null },
                "screen numbers skip hidden choices while retaining the original command identities");
            await RenderAsync(view, selected);
            MenuReferenceChecks.CheckPage(reader, view, ordered);
            MenuReferenceChecks.CheckPage(reader, view, pages[1]);
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseAsync(view.Id, view.Revision, selected.Id),
                "a browsed action cannot masquerade as an original suggestion");
            foreach (var invalid in new[] { selected with { Label = "Changed label" }, original[0],
                new ChoiceCard("entrust", "Trust Vela"), new ChoiceCard("private-goal", privateGoal) })
                await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseRelatedAsync(view.Id, view.Revision, invalid),
                    "the prepared channel rechecks eligibility, disclosure and exact identity");
            var unchanged = await reader.GetAsync(view.Id);
            Check.That(unchanged.Revision == view.Revision && unchanged.Choices.SequenceEqual(original) &&
                unchanged.Minute == view.Minute, "browsing and invalid requests leave the saved reading untouched");
            var next = await reader.ChooseRelatedAsync(view.Id, view.Revision, selected, view.SubmissionId);
            var decision = reader.ReviewDecisions(next).Search("").Single();
            Check.That(decision.Title == selected.Label && decision.Minutes == 6 &&
                decision.OtherSuggestions.SequenceEqual(original.Select(c => c.Label)),
                "the decision journal keeps the complete original menu after choosing an extra action");
            var retry = await reader.ChooseRelatedAsync(view.Id, view.Revision, selected, view.SubmissionId);
            var save = (await store.GetAsync("browser", view.Id)).Save;
            Check.That(next.Minute == view.Minute + 6 && retry.Revision == next.Revision && provider.Calls == 0 &&
                save.State.Turns.Single().ActionId == selected.Id &&
                save.State.Turns.Single().Offered!.SequenceEqual(original.Select(c => c.Id)) &&
                save.Moments[0].Menu!.SequenceEqual(original) && save.Moments[^1].Request == null,
                "a browsed choice advances once as a prepared turn and preserves the saved menu");
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseRelatedAsync(view.Id, view.Revision,
                filtered.Choices[0], view.SubmissionId), "a stale selection cannot reuse another action's token");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed action browsing, label search, time and contact filters, numbering and prepared turn validation.");
    }

    private static void CheckTiming(ReadingView view)
    {
        var book = OpportunityChecks.TimedEdition();
        book.Scenes[0].Actions.Add(new() { Id = "harbour", Label = "Étudier l’avant‑port", Passage = "The harbour was quiet." });
        var edition = new PublishedBook(book, new WorldGuide(), "checks", new Dictionary<string, string>());
        var reading = PreviewNavigation.Open(edition, StoryEngine.Start(book));
        reading.Moments[0] = reading.Moments[0] with { Menu = [] };
        var plans = ReaderPlans.For(edition, reading)!;
        // Simulate one public label without an estimate. It must not be treated as instant.
        var unknown = new ChoiceCard("unknown", "Look at the horizon");
        var browser = ActionBrowser.Open(view with
        {
            Contacts = [], Plans = plans with { RelatedActions = [unknown, ..plans.RelatedActions] }
        })!;
        static ChoiceCard[] All(ActionBrowser source) =>
            Enumerable.Range(0, source.PageCount).SelectMany(page => source.Move(page).Choices).ToArray();
        Check.That(browser.Filter("l'avant-port  ETUDIER", "", null).Choices.Single() is
            { Id:"harbour", Label:"Étudier l’avant‑port" } && browser.Filter("harbour", "", null).Total == 0,
            "accent, apostrophe and hyphen equivalents match the original label without searching ids");
        var instant = All(browser.Filter(new(InstantOnly: true)));
        var ordered = All(browser.Filter(new(ShortestFirst: true)));
        Check.That(instant.Any(c => c.Id == "harbour") && !instant.Contains(unknown) &&
            instant.SequenceEqual(ordered.Take(instant.Length)) && ordered[^1] == unknown &&
            ordered.Where(c => c.Id is "measure" or "walk" or "repair").Select(c => c.Id)
                .SequenceEqual(["measure", "walk", "repair"]),
            "time ordering is stable for instant choices and uses full journey and work durations before unknowns");
        var uninterrupted = All(browser.Filter(new(ExcludePauses: true)));
        var uncautioned = All(browser.Filter(new(ExcludeCautions: true)));
        Check.That(!uninterrupted.Any(c => c.Id == "repair") && uninterrupted.Any(c => c.Id == "walk") &&
            !uncautioned.Any(c => c.Id is "walk" or "repair") && uncautioned.Any(c => c.Id == "reserve") &&
            browser.Filter(new(InstantOnly: true, ExcludePauses: true, ExcludeCautions: true))
                .Filter("measure", "", 2).Total == 0,
            "scheduled pauses and timing warnings filter independently and a booking notice alone is no warning");
    }

    private static async Task GoldRushAsync()
    {
        var catalog = new BookCatalog(Program.LatestBookPath(Program.NikaId));
        var book = catalog.Current(Program.NikaId).Book;
        var store = new MemoryStore();
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, true);
        var reader = new ReaderLibrary(catalog, store, new TestIdentity("reader-a", registered: true), writer, menus);
        var opening = await reader.StartAsync(book.Id);
        Check.That(ActionBrowser.Open(opening) is null, "viewpoint selection stays separate from story actions");
        var max = opening.Personas.Single(p => p.Name == "Max");
        var view = await reader.ChoosePersonaAsync(opening.Id, opening.Revision, max.ActionId, opening.SubmissionId);
        var before = (await store.GetAsync("reader-a", view.Id)).Save.State;
        var action = ActionBrowser.Open(view)!.Filter(new(ShortestFirst: true)).Filter("sígnal lapel", "", null).Choices.Single();
        Check.That(view.Chapter == 1 && view.Choices.Count == 4 && !view.Choices.Contains(action) &&
            StoryEngine.MenuPool(book, before).Any(a => a.Id == action.Id && a.Label == action.Label) &&
            (await reader.GetAsync(view.Id)).Revision == view.Revision,
            "Max can find an eligible opening inspection beyond the four saved choices without advancing");
        await reader.ChooseRelatedAsync(view.Id, view.Revision, action, view.SubmissionId);
        var after = (await store.GetAsync("reader-a", view.Id)).Save.State;
        Check.That(after.Turns[^1].ActionId == action.Id && after.Facts.Except(before.Facts).Any() &&
            after.Turns[^1].Offered!.SequenceEqual(view.Choices.Select(c => c.Id)) && provider.Calls == 0,
            "the inspected detail enters Max's knowledge and keeps the original menu without a provider call");
    }

    private static async Task RenderAsync(ReadingView view, ChoiceCard selected)
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var component = await renderer.RenderComponentAsync<ReaderDecisions>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(ReaderDecisions.View)] = view,
                    [nameof(ReaderDecisions.Selected)] = selected
                }));
            var html = System.Net.WebUtility.HtmlDecode(component.ToHtmlString());
            var choices = view.ActionChoices();
            Check.That(!html.Contains("Browse actions") && !html.Contains("data-scene-request") &&
                !html.Contains("reader-icon") && html.Split("aria-pressed=\"true\"").Length == 2 &&
                html.Split("data-choice-key=").Length == choices.Count + 1 &&
                choices.All(c => html.Contains(c.Label)) && !html.Contains("privately wants"),
                "eligible rows show a single selection and only Next can submit a turn");
        });
    }
}
