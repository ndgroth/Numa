using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ShelfPresentationChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        var book = catalog.Current(Program.NikaId);
        var saved = DateTimeOffset.UtcNow;
        var entry = new RunCard(Guid.NewGuid(), book.Book.Id, book.Book.Title, "The side gate", saved, false)
        {
            Edition = book.Book.Edition, Opened = saved.AddMinutes(2), Turns = 3
        };
        var picker = book.Scene("choose-viewpoint");
        var openings = PovChoices.ForOpening(book.Book,picker).ToArray();
        var lead = openings.First(role => role.Person.Id != "source-narrator");
        var arrival = book.Scene(lead.Action.To!);
        var words = arrival.Passage[..Math.Min(179,arrival.Passage.Length)];
        var start = new ShelfEntry(entry, book.Digest, arrival.Id, arrival.ViewpointId, words);
        var card = start.Describe(catalog);
        Check.That(card is { Chapter: 1, ChapterLabel: "1", Turns: 3 } && card.TotalChapters == book.TotalChapters &&
            card.Viewpoint == lead.Person.Name && card.Preview == words.Split('\n')[0].Trim() &&
            card.LastActive == entry.Opened && card.Updated == saved,
            "an opened reading retains its save time, chapter position, viewpoint and first visible line");
        Check.That((card with { Updated = saved.AddMinutes(3) }).LastActive == saved.AddMinutes(3),
            "committing another turn after opening updates the most recent reading");

        Check.That((start with { SceneId = picker.Id }).Describe(catalog) is { IsPicker: true, Preview: null, Viewpoint: null },
            "an abandoned picker is distinguishable from a reading in progress");
        Check.That((start with { Actor = picker.ViewpointId }).Describe(catalog).Preview == card.Preview,
            "a picker transition can preview the exact authored opening");
        Check.That((start with { Actor = "another-character", Excerpt = "Private words from the previous room." })
            .Describe(catalog).Preview is null, "a different viewpoint cannot preview the previous speaker's outcome");

        var split = book.Book.Scenes.First(s => s.ViewpointId == "source-narrator" && s.Interventions.Count > 0);
        Check.That(split.Interventions.Count > 0 && (start with
        {
            SceneId = split.Id, Actor = split.ViewpointId, Excerpt = split.Passage[..180]
        }).Describe(catalog).Preview is null, "an excerpt cannot cross an unread source boundary");
        Check.That((start with { Digest = "different" }).Describe(catalog).Preview is null &&
            (start with { Run = entry with { Edition = "unavailable" } }).Describe(catalog).Preview is null,
            "an unavailable or replaced edition never supplies preview text");

        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        await store.GrantBookAsync("reader-a", book.Book.Id, CancellationToken.None);
        var reader = new ReaderLibrary(catalog, store, new TestIdentity("reader-a", registered: true), writer, menus);
        Task<ReadingView> Open() => reader.StartAsync(book.Book.Id, PovChoices.PickerScenario(book.Book));
        var view = await Open();
        Check.That(view.Personas.Single(p => p.IsManuscript).StartingChapter == 1 &&
            view.Personas.First(p => !p.IsManuscript) is { Name: "Max" or "Max Morrow", StartingChapter: 1, PortraitUrl: not null } &&
            view.Personas.Single(p => p.Name == "Nina Da Lima" && p.Coverage.Count == 6).StartingChapter == 64,
            "the opening distinguishes manuscript and interactive routes and publishes exact starting chapters");
        var actions = openings.ToDictionary(o => o.Action.Id, o => o.Person.Id);
        var scores = view.Personas.Select(p => book.ViewpointScore(actions[p.ActionId])).ToArray();
        Check.That(scores.SequenceEqual(scores.OrderDescending()) &&
            view.Personas.Select(p => p.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == view.Personas.Count &&
            view.Personas.First(p => !p.IsManuscript).RouteLabel is null,
            "opening labels distinguish the ranked choices without renaming unique characters");
        var routes = new OpeningRoutes(view) { Sort = OpeningRoutes.Order.Authored };
        routes.Filter();
        var offered = view.Personas.Select(p => p.ActionId).ToHashSet(StringComparer.Ordinal);
        Check.That(routes.Matches.Select(p => p.ActionId).SequenceEqual(openings.Select(o => o.Action.Id).Where(offered.Contains)),
            "book order restores the original sequence of eligible routes");
        var celia = view.Personas.Where(p => p.Name == "Celia Marlow").ToArray();
        Check.That(celia.Length > 0, "Celia's recurring route is still available");
        if (celia.Length == 2)
            Check.That(celia.Select(p => p.DisplayName).ToHashSet().SetEquals(["Celia Marlow (Chapter route)", "Celia Marlow (Authored route)"]),
                "the two routes starting in the same chapter use only public cast information");
        await CheckPickerAsync(view);
        await CheckPickerAsync(view with { Personas = celia });
        foreach (var route in celia)
        {
            var fresh = await Open();
            var chosen = await reader.ChoosePersonaAsync(fresh.Id,fresh.Revision,route.ActionId,fresh.SubmissionId);
            var target = openings.Single(role => role.Action.Id == route.ActionId);
            Check.That(chosen.ViewpointId == target.Person.Id && chosen.SceneTitle == book.Scene(target.Action.To!).Title,
                "each identically named character opens the intended viewpoint");
        }
        Check.That(provider.Calls == 0, "browsing these routes works with generation disabled");
    }

    private static async Task CheckPickerAsync(ReadingView view)
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var picker = await renderer.RenderComponentAsync<ReaderOpening>(ParameterView.FromDictionary(
                new Dictionary<string,object?> { [nameof(ReaderOpening.View)] = view }));
            var html = picker.ToHtmlString();
            Check.That(html.Contains("Story impact") && html.Contains("Book order"), "offer both impact and book order");
            foreach (var route in view.Personas.Take(OpeningRoutes.PageSize))
                Check.That(html.Contains($"class=\"profile-name\">{route.DisplayName}</span>",StringComparison.Ordinal) &&
                    html.Contains($"aria-label=\"About {route.DisplayName}\"",StringComparison.Ordinal) &&
                    html.Contains($"aria-label=\"{route.DisplayName}\"",StringComparison.Ordinal) &&
                    !html.Contains(route.ActionId,StringComparison.Ordinal),
                    "the visible name, profile and choose buttons identify the same route without internal IDs");
        });
    }
}
