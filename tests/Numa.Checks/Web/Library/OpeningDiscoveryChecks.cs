using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class OpeningDiscoveryChecks
{
    internal static async Task RunAsync()
    {
        await CheckImpactAsync();
        await CheckSectionRoutesAsync();
        var navigator = new PersonaCard("start-north", "Rosa", ["Lola"], null, 4)
        {
            RouteLabel = "North", StartingChapter = 2, Depth="Supporting",
            Introduction = new("Chef d’équipe", "The private test phrase should not match a role."),
            Coverage = new(4, 7, [new(2, 3), new(6, 7)])
        };
        var engineer = new PersonaCard("start-engineer", "Sol", [], null, 5)
        {
            StartingChapter = 1, Coverage = new(5, 7, [new(1, 2), new(4, 6)])
        };
        var captain = navigator with
        {
            ActionId = "start-south", RouteLabel = "South", StartingChapter = 1, Depth="Principal",
            Scenes = 8, Coverage = new(8, 7, [new(1, 1)]), Introduction = new("Captain", "")
        };
        var view = new ReadingView(Guid.NewGuid(), 0, "harbour", "The harbour", "Opening", "", 0, 0,
            null, false, [], [], [], [], [], [])
        {
            TotalChapters = 7, ChapterLabels = ["A", "B", "C", "D", "E", "F", "G"],
            Personas = [navigator, engineer, captain]
        };
        var routes = new OpeningRoutes(view) { Depth="Principal" };
        routes.Filter();
        Check.That(routes.Matches.SequenceEqual([captain]),"Depth filters identify the route even for two roles with the same name.");
        routes.Clear();
        Check.That(!routes.Filtered && routes.Matches.Count==3,"Clear removes the role filter.");
        routes.Query="d'equipe";
        routes.Filter();
        Check.That(routes.Matches.SequenceEqual([navigator]), "search the public role with plain accents and apostrophes");
        routes.Query = "test phrase";
        routes.Filter();
        Check.That(routes.Matches.Count == 0, "the route search only uses public labels, names and aliases");
        routes.Query = "LOLA";
        routes.Chapter = "f";
        routes.Filter();
        Check.That(routes.Matches.SequenceEqual([navigator]), "combine alias and exact published chapter label");
        routes.Toggle(navigator);
        routes.Query = "";
        routes.Chapter = "D";
        routes.Filter();
        Check.That(routes.Matches.SequenceEqual([engineer]), "a gap in a route does not count as a covered chapter");
        routes.Toggle(engineer);
        routes.Clear();
        routes.Toggle(captain);
        Check.That(routes.Selected.SequenceEqual([navigator, engineer]) && routes.Overlap() == (2, "B, F"),
            "two selections survive filtering and show their actual shared chapter labels in book order");
        routes.Toggle(engineer);
        routes.Toggle(captain);
        Check.That(routes.Overlap().Count == 0, "routes with the same name can be compared even without shared chapters");
        routes.ClearComparison();
        routes.Sort = OpeningRoutes.Order.FirstChapter;
        routes.Filter();
        Check.That(routes.Matches.SequenceEqual([engineer, captain, navigator]), "earliest first preserves ties");
        routes.Sort = OpeningRoutes.Order.Coverage;
        routes.Filter();
        Check.That(routes.Matches.SequenceEqual([engineer, navigator, captain]),
            "order by distinct playable chapters rather than the number of scenes");
        routes.FirstOnly = true;
        routes.Chapter = "B";
        routes.Filter();
        Check.That(routes.Matches.SequenceEqual([engineer]), "first chapter start and chapter coverage are independent");
        routes.Clear();
        Check.That(routes.Matches.SequenceEqual(view.Personas) && !routes.Filtered, "restore the default order");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        async Task<string> Render(ReadingView opening,bool hideArt=false) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var picker = await renderer.RenderComponentAsync<ReaderOpening>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ReaderOpening.View)] = opening,[nameof(ReaderOpening.HideArt)]=hideArt }));
            return picker.ToHtmlString();
        });
        var html = await Render(view);
        var pictured=view with {Personas=[navigator with { PortraitUrl="/portraits/test.jpg" },engineer,captain]};
        Check.That((await Render(pictured)).Contains("/portraits/test.jpg") &&
            !(await Render(pictured,true)).Contains("/portraits/test.jpg"),"an explicit media preference suppresses the opening portrait");
        Check.That(html.Contains("Name, alias or role") && html.Contains("Appears in chapter") &&
            html.Contains("value=\"F\"") && html.Contains("Earliest start") && html.Contains("Most chapters") &&
            html.Contains("Compare routes") && !html.Contains(navigator.ActionId),
            "the opening offers route tools without exposing action IDs");
        var longView = view with
        {
            TotalChapters = 5000, ChapterLabels = null,
            Personas = Enumerable.Range(1, 30).Select(i => navigator with { ActionId = $"role-{i}", Name = $"Navigator {i}" }).ToArray()
        };
        var large = await Render(longView);
        Check.That(large.Split("class=\"coverage-row numa-row\"").Length == OpeningRoutes.PageSize + 1 &&
            large.Contains("More characters") && large.Split("<option").Length < 10, "bound long chapter menus and large casts");
        Console.WriteLine("Passed public role search, exact chapter coverage, stable route sorting and comparison.");
    }

    internal static async Task CheckSectionRoutesAsync()
    {
        var book = StudioPickerChecks.Edition();
        var ada = book.FindScene("ada")!;
        book.Scenes.Add(new Scene
        {
            Id = "window", Chapter = 1, ViewpointId = "ben", ViewpointName = "Ben",
            Title = "A destination still unseen", Location = "Station", Passage = "The window rattles.", Ending = true
        });
        foreach (var (id, target) in new[] { ("aisle", "ben"), ("pane", "window"), ("aisle-again", "ben") })
            ada.Actions.Add(new StoryAction
            {
                Id = "switch-role-" + id, Label = "Follow Ben " + id, To = target, Passage = "The train moves."
            });
        var folder = Directory.CreateTempSubdirectory("numa-section-");
        try
        {
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(folder.FullName, book);
            using var http = new HttpClient(new ProviderStub());
            var (writer, menus) = ProviderStub.Services(http, false);
            var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("rail-reader"), writer, menus);
            foreach (var (index, passage) in new[] { "The train whistles.", "The window rattles." }.Index())
            {
                var view = await reader.StartAsync(book.Id, "as-ada");
                var options = view.SectionPersonas.Where(p => p.Name == "Ben").ToArray();
                Check.That(options.Length == 2 && options[0].DisplayName != options[1].DisplayName &&
                    options.All(p => !p.DisplayName.Contains("unseen", StringComparison.Ordinal)),
                    "distinct encounters stay selectable without exposing the destination title or duplicating a link");
                var selected = await reader.ChoosePersonaAsync(view.Id, view.Revision, options[index].ActionId, view.SubmissionId);
                var again = await reader.GetAsync(selected.Id);
                Check.That(again.Passage.Any(p => p.Text == passage), "each encounter survives a reader reload");
            }
        }
        finally { folder.Delete(true); }
    }

    private static async Task CheckImpactAsync()
    {
        var book = StudioPickerChecks.Edition();
        var picker = book.Scenes[0];
        var ada = picker.Actions.Single(a => a.Id == "follow-ada");
        picker.Actions.Remove(ada);
        Check.That(new ViewpointImpact(book).Openings.Count == picker.Actions.Count,
            "a book made entirely of short encounters keeps its cast");
        picker.Actions.Add(ada);

        // Two short roles have genuine alternate endings. A third has the
        // same number of buttons, but both lead to the same closing passage.
        foreach (var id in new[] { "west", "dan", "kay" })
        {
            var scene = book.FindScene(id)!;
            if (id != "west")
                book.Scenes.Add(new Scene
                {
                    Id = id + "-leave", Title = "The platform", Location = "Station", Chapter = 1,
                    ViewpointId = id, ViewpointName = scene.ViewpointName, Passage = "The train left.", Ending = true
                });
            scene.Actions.Add(new StoryAction
            {
                Id = id + "-stop", Label = "Step off", Passage = "I stand on the platform.",
                To = id == "west" ? "west-end" : id + "-leave"
            });
        }
        var folder = Directory.CreateTempSubdirectory("numa-impact-");
        try
        {
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(folder.FullName, book);
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, false);
            var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("rail-reader"), writer, menus);
            var view = await reader.StartAsync(book.Id);
            Check.That(view.Personas.Select(p => p.ActionId).SequenceEqual(["follow-dan", "follow-kay", "follow-ada"]),
                "branching roles can outrank a passive longer route, with ties in original order");
            Check.That(!view.Choices.Any(c => c.Id == "follow-west"), "no incidental role in the saved menu projection");
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.StartAsync(book.Id, "as-west"),
                "direct starts cannot reintroduce a filtered encounter");
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseAsync(view.Id, view.Revision, "follow-west"),
                "an ordinary click cannot reintroduce a filtered encounter");
            var selected = await reader.ChoosePersonaAsync(view.Id, view.Revision, "follow-dan");
            Check.That(selected.ViewpointId == "dan" && selected.Choices.Count == 2 && provider.Calls == 0,
                "a one-scene decision that changes the ending is playable offline");
        }
        finally { folder.Delete(true); }
    }

    internal static async Task GoldRushAsync(BookCatalog catalog)
    {
        var book = catalog.Current(Program.NikaId);
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        await store.GrantBookAsync("picker", book.Book.Id, CancellationToken.None);
        var reader = new ReaderLibrary(catalog, store, new TestIdentity("picker", registered: true), writer, menus);
        var view = await reader.StartAsync(book.Book.Id, PovChoices.PickerScenario(book.Book));
        const string ninaName = "Nina Da Lima";
        var ninaStart = book.Scene(NikaPlaytest.Opening(book, ninaName).Scene);
        var chapters = book.Book.Scenes.Where(s => s.ViewpointId == ninaStart.ViewpointId && !s.Ending && s.HistoryScope == null)
            .Select(s => s.Chapter).Distinct().Order().ToArray();
        var routes = new OpeningRoutes(view) { Chapter = view.ChapterLabel(ninaStart.Chapter), Query = ninaName };
        routes.Filter();
        var nina = routes.Matches.Single();
        Check.That(nina.Name == ninaName && nina.StartingChapter == ninaStart.Chapter &&
            nina.StartingChapter > view.TotalChapters / 2 && chapters.Length >= 6 &&
            nina.Coverage.Runs.SelectMany(run => Enumerable.Range(run.First, run.Length)).SequenceEqual(chapters),
            "Nina's late opening covers exactly her distinct published chapters, including gaps");
        routes.Toggle(nina);
        Check.That(view.Personas.Count(p => p.Name is "Max" or NikaPlaytest.Max) == 1 &&
            !view.Personas.Any(p => p.Name is "Sample" or "Acquisition" or "The glove"),
            "one opening per identity, without routes for labels or objects");
        routes.Query = NikaPlaytest.Max;
        routes.Chapter = view.ChapterLabel(1);
        routes.Filter();
        Check.That(routes.Matches.Single() is { Name: NikaPlaytest.Max, StartingChapter: 1 } max &&
            max.Coverage.Count > 90, "the full name finds Max's long route from the first chapter");
        routes.Clear();
        routes.Toggle(view.Personas.Single(p => p.IsManuscript));
        Check.That(routes.Overlap().Count == nina.Coverage.Count &&
            (await reader.GetAsync(view.Id)).Revision == view.Revision && provider.Calls == 0,
            "comparing a late route with the full book leaves the live opening untouched");
        Console.WriteLine("Passed Nika filtered route comparison without taking a turn.");

        var cast = new OpeningRoutes(view);
        var adriana = cast.Matches.Single(p => p.Name == "Dr. Adriana Keane");
        Check.That(cast.Matches.Take(cast.Limit).Contains(adriana),
            "Adriana appears on the first page before searching or changing the sort order");
        cast.Query = "Adriana";
        cast.Filter();
        Check.That(cast.Matches.Contains(adriana), "search finds Adriana's playable route");
        cast.Toggle(adriana);
        cast.Sort = OpeningRoutes.Order.FirstChapter;
        cast.Filter();
        cast.Clear();
        cast.Toggle(nina);
        Check.That(!cast.Filtered && cast.Matches.Take(cast.Limit).Contains(adriana) &&
            cast.Selected.SequenceEqual([adriana, nina]), "reset restores impact order and retains the comparison");

        var picker = book.Book.Scenes.Single(s => PovChoices.IsPicker(book.Book, s));
        var cameo = PovChoices.ForOpening(book.Book, picker).First(role =>
        {
            var actions = book.Scene(role.Action.To!).Actions;
            return book.Coverage(role.Person.Id).Scenes == 1 && actions.Any(ReadingControls.Rejoin) &&
                actions.Where(a => !ReadingControls.Rejoin(a)).Select(a => a.To).Distinct().ToArray() is [string end] &&
                book.Scene(end).Ending;
        });
        Check.That(!cast.Matches.Any(p => p.ActionId == cameo.Action.Id), "a one-off encounter stays out of the cast");
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            reader.ChoosePersonaAsync(view.Id, view.Revision, cameo.Action.Id, view.SubmissionId),
            "a stale opening cannot select the incidental role");
        Check.That((await reader.GetAsync(view.Id)).Revision == view.Revision, "rejecting an incidental role costs no turn");

        Task<ReadingView> Choose(ReadingView at, ChoiceCard choice) =>
            reader.ChooseAsync(at.Id, at.Revision, choice.Id, at.SubmissionId);
        var start = await reader.ChoosePersonaAsync(view.Id, view.Revision, adriana.ActionId, view.SubmissionId);
        var encounter = start;
        const string pause = "Consider the exact words";
        while (encounter.Choices.All(c => c.Label != pause) && encounter.ContinueReading is { } next &&
            encounter.History.Count <= adriana.Scenes)
            encounter = await Choose(encounter, next);
        var paused = await Choose(encounter, encounter.Choices.Single(c => c.Label == pause));
        var fork = await reader.ForkAsync(paused.Id, paused.History.Count - 1);
        var noticed = await Choose(paused, paused.Choices.Single(c => c.Label == "Keep the exact words in mind and continue"));
        var skipped = await Choose(fork, fork.ContinueReading!);
        var recall = $"Recall the moment from chapter {encounter.Chapter}";
        Check.That(start.Viewpoint?.Name == adriana.Name && noticed.ViewpointId == start.ViewpointId &&
            skipped.ViewpointId == start.ViewpointId && noticed.Chapter == skipped.Chapter &&
            noticed.Chapter > encounter.Chapter && noticed.Choices.Any(c => c.Label == recall) &&
            skipped.Choices.All(c => c.Label != recall) && provider.Calls == 0,
            "only Adriana's decision to keep the exact words unlocks a later recollection");
        var people = cast.Matches.Where(p => !p.IsManuscript).ToList();
        Console.WriteLine($"Passed Nika ranking with {people.Count} characters. Adriana is #{people.IndexOf(adriana) + 1}. " +
            $"First five: {string.Join(", ", people.Take(5).Select(p => p.Name))}. Passed incidental role rejection and Adriana's later choice.");
    }
}
