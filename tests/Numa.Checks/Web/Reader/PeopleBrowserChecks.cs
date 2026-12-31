using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PeopleBrowserChecks
{
    internal static ReadingView Sample()
    {
        var turns = Enumerable.Range(0, 27);
        var visits = turns.Where(i => i != 17).Select(i =>
            new RecordedVisit(i, i switch { 0 => "Gate", 25 => "Pier", 26 => "Tower", _ => "Bay" },
                i switch { 0 => 1, 25 => 3, 26 => 4, _ => 2 }, "Tide", i)).ToArray();
        var notes = new ViewpointNotes(visits,
            [new("André", "The harbour’s pilot", [25, 16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0]),
                new("Kit", "Tide keeper", [23, 18]), new("Lee", "Clerk", [])],
            [], [], [], [], [], [], [])
        {
            ToAnswer = [new("Where is the bell?", 25, "André")],
            AwaitingReply = [new("What time is high water?", 23, "Kit")],
            Outstanding = [new(CommitmentKind.Mine, "Ring the bell", "André", false),
                new(CommitmentKind.Offer, "Repair the pier", "Lee", false)]
        };
        var passages = turns.Select(i => new Lazy<IReadOnlyList<PassageBlock>>(() => i switch
        {
            0 => [new("Welcome.", 0, "Rae")],
            17 or 26 => throw new InvalidOperationException("Decoded an unauthorized visit or uncut chapter."),
            18 => [new("Private report.", 0, "Secret"), new("Hello.", 2, "Kit") { BeginsArrival = true }],
            19 => [new("A letter.", 0, "Writer") { IsCorrespondence = true }],
            25 => [new("Stand by.", 0, "André"), new("Ready.", 2, "André")],
            _ => [new($"Passage {i}.", 0)]
        })).ToArray();
        return new(Guid.NewGuid(), 26, "tide", "Tide", "The horn", "Tower", 4, 26, null, false,
            [], [], [], turns.Select(i => new HistoryCard(i, "Tide", "Hidden branch", i)).ToArray(), [], [])
        {
            Notes = new(() => notes), Passages = passages, ChapterLabels = ["I", "II", "III", "IV"],
            SourceSegments = [new([new("Cast off now.", 0, "Lin"), new("The tower.", 3, "Unseen") { BeginsArrival = true }], null, [])]
        };
    }

    internal static async Task RunAsync()
    {
        var view = Sample();
        var browser = new PeopleBrowser(view, 0, 3);
        var history = browser.History;
        var visits = browser.Encounters("André");
        Check.That(visits.Length == 18 && visits.First().Turn == 25 && visits.Skip(PeopleBrowser.EncounterPageSize).First().Turn == 5 &&
            !view.Passages[0].IsValueCreated && history.HasOlder, "page through distinct recorded encounters before loading older dialogue");
        Check.That(new[] { "Secret", "Unseen", "Writer", "Rae" }.All(n => history.Find(n) == null) &&
            !history.Locations.Contains("Tower") && !view.Passages[17].IsValueCreated,
            "exclude unpublished words, other viewpoints, printed mail and unloaded speakers");
        var departure = browser.Encounters("Lin").Single();
        Check.That(departure.Source.Location == "Pier" && departure.Turn == 26 &&
            history.Passage("Lin", departure).Single().Text == "Cast off now." &&
            history.Passage("Lee", departure).Count == 0 &&
            history.Passage("Kit", browser.Encounters("Kit").Last()).Single().Text == "Hello.",
            "separate a departure reply from arrival prose, including after a viewpoint gap");
        browser.Query = "andre";
        browser.Filter();
        Check.That(browser.Matches.Single().Name == "André", "search names without accents");
        browser.Query = "harbour's pilot";
        browser.Pending = PeopleBrowser.Questions.ToAnswer;
        browser.CommitmentsOnly = true;
        browser.Filter();
        Check.That(browser.Matches.Single().Name == "André", "combine a known description, incoming question and open duty");
        browser.Clear();
        browser.Pending = PeopleBrowser.Questions.AwaitingReply;
        browser.Filter();
        Check.That(browser.Matches.Single().Name == "Kit", "separate the two directions of open questions");
        browser.Clear();
        browser.Chapter = 1;
        browser.Location = "Pier";
        browser.Filter();
        Check.That(browser.Matches.Length == 0, "a person must be in the requested place and chapter on the same visit");
        browser.Location = "Gate";
        browser.Filter();
        Check.That(browser.Matches.Single().Name == "André" && browser.Encounters("André").Single().Turn == 0,
            "open a profile at matching encounters");
        browser.LoadOlder();
        Check.That(history.Find("Rae") == null && history.HasOlder, "scan at most twelve older visits per request");
        browser.LoadOlder();
        Check.That(!history.HasOlder && browser.Matches.Length == 2 && browser.Matches.Any(p => p.Name == "Rae") &&
            !view.Passages[17].IsValueCreated && !view.Passages[26].IsValueCreated, "load earlier dialogue without losing the filters");
        var hidden = view with { SourceSegments = [new([new("Do not disclose.", 0)], 1, [])] };
        Check.That(new PeopleBrowser(hidden, 0, 50).Matches.Length == 0, "suppress the directory at an unfinished source cut");

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            RenderFragment<string> portrait = _ => _ => { };
            var result = await renderer.RenderComponentAsync<ReaderPeople>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["Browser"] = browser, ["View"] = view, ["Portrait"] = portrait }));
            var html = WebUtility.HtmlDecode(result.ToHtmlString());
            Check.That(html.Contains("Chapter I · Gate") && html.Contains("Waiting for your answer") &&
                html.Contains("Rae") && html.Contains("Open commitments") && !html.Contains("Unseen") &&
                !html.Contains("Hidden branch"), "render filtered locations and open threads from the same viewpoint");
        });
        Console.WriteLine("Passed people search, questions, commitments, encounter filters, older visits and disclosure.");
    }

    internal static async Task GoldRushAsync(BookCatalog catalog)
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var reader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("reader-a", registered: true), writer, menus);
        foreach (var name in new[] { NikaPlaytest.Max, NikaPlaytest.Karla })
        {
            var opening = await reader.StartAsync(Program.NikaId);
            var role = opening.Personas.Single(p => p.Name == name);
            var view = await reader.ChoosePersonaAsync(opening.Id, opening.Revision, role.ActionId, opening.SubmissionId);
            var people = new PeopleBrowser(view, Math.Max(0, view.SourceSegments.Count - 1), int.MaxValue);
            Check.That(people.Matches.Length > 0 && view.Contacts.All(c => people.History.Find(c.Name) != null),
                "find the current contacts in " + name + "'s opening");
            var target = people.Matches.First().Name;
            people.Query = target;
            people.Filter();
            var items = new PossessionBrowser(view, Math.Max(0, view.SourceSegments.Count - 1), int.MaxValue)
                { Kind = PossessionBrowser.Group.Carried };
            items.Filter();
            Check.That(items.Matches.Select(e => e.Text).SequenceEqual(view.Inventory.Distinct()),
                "the possession browser agrees with the carried items in " + name + "'s opening");
            if (view.Plans is { } plans)
                Check.That(plans.Waits?.Value.Preview(5) is { Minutes: 5, Finish.Length: > 0 },
                    "preview a short wait in " + name + "'s reading");
            if (view.Geography?.Value is { } map)
            {
                var trips = new JourneyBrowser(map, true) { FastestOnly = true };
                trips.Filter();
                Check.That(trips.Ranked.Select(t => t.PlaceId).Distinct().Count() == trips.Ranked.Length,
                    "compare distinct destinations in " + name + "'s map");
            }
            var saved = await reader.GetAsync(view.Id);
            Check.That(people.Matches.Any(p => p.Name == target) && saved.Minute == view.Minute &&
                saved.Revision == view.Revision && provider.Calls == 0, "lookup keeps the saved viewpoint and story clock");
        }
        Console.WriteLine("Passed Nika notebook and planning checks from Max and Karla without taking a turn.");
    }
}
