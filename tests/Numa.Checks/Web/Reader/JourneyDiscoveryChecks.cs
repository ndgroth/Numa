using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class JourneyDiscoveryChecks
{
    internal static async Task RunAsync()
    {
        await CheckAtlasAsync();
        var home = new MapPoint(48.85, 2.35);
        var cafe = new MapPoint(48.86, 2.35);
        var dock = new MapPoint(48.85, 2.36);
        var map = new ReadingMap("Harbour survey", "inn", "Rae", [],
            [
                new("dock", "East Pier", "landmark", dock, false, "available", null),
                new("cafe", "Café d’été", "café", cafe, true, "available", null),
                new("inn", "Inn", "lodging", home, true, "here", null),
                new("gate", "Old Gate", "landmark", new(48.87, 2.36), true, "unavailable", "Closed for repairs."),
                new("mill", "Mill", "landmark", new(48.84, 2.36), false, "no-route", null)
            ],
            [
                new("footbridge", "dock", "Cross the bridge", "walk", 850, 12, [home, dock]),
                new("lane", "cafe", "Take the lane", "walk", 1200, 15, [home, cafe]),
                new("taxi", "dock", "Hail a cab", "car", 1450, 5, [home, dock]),
                new("bus", "cafe", "Catch the bus", "bus", 1650, 9, [home, cafe]) { Timing = ["Two minutes to spare."] },
                new("tram", "dock", "Board the tram", "rail", 1050, 7, [home, dock]),
                new("sealed", "gate", "Closed route", "bike", 100, 1, []),
                new("private", "unseen", "Secret harbour", "ferry", 200, 2, [])
            ], [new(48.84, 2.37)]);
        var plan = new JourneyBrowser(map, travel: true);
        Check.That(plan.Places.Length == 5 && plan.Destination?.Id == "inn" && plan.Selected == null &&
            plan.Modes.SequenceEqual(["bus", "car", "rail", "walk"]) &&
            plan.Ranked.Select(j => j.Minutes).SequenceEqual([5, 7, 9, 12, 15]),
            "compare only disclosed, usable journeys across places and modes, fastest first");
        Check.That(plan.Comparison.Count() == StoryEngine.MaximumSuggestions && plan.PageCount == 2,
            "limit the route preview page to the normal suggestion count");
        plan.Move(int.MaxValue);
        var lane = plan.Comparison.Single();
        plan.Preview(lane);
        Check.That(plan.Destination?.Id == "cafe" && plan.Options.Length == 2 && plan.Selected == lane,
            "selecting a slower route previews that exact action at the matching destination");
        plan.Query = "  CAFE  ";
        plan.Filter();
        Check.That(plan.Page == 0 && plan.Places.Single().Id == "cafe" && plan.Selected == lane,
            "name search folds accents and case while preserving a matching preview");
        plan.Mode = "bus";
        plan.Minutes = 9;
        plan.Filter();
        plan.Preview(lane);
        plan.ChoosePlace("dock");
        plan.ChoosePlace("unseen", marker: true);
        Check.That(plan.Selected?.ActionId == "bus" && plan.Selected.Timing.Single() == "Two minutes to spare." &&
            plan.Options.Length == 1 && plan.Ranked.Length == 1,
            "use an inclusive budget, retain timing and reject stale lists, previews and unknown markers");
        plan.Minutes = 8;
        plan.Filter();
        Check.That(plan.Places.Length == 0 && plan.Selected == null && plan.Destination == null,
            "no matching journey clears the previous route");
        plan.ChoosePlace("gate", marker: true);
        Check.That(!plan.Filtered && plan.Destination?.Timing == "Closed for repairs." && plan.Selected == null,
            "a known marker can leave the search but cannot open a blocked journey");
        plan.Reachable = true;
        plan.Filter();
        Check.That(plan.Places.Select(p => p.Id).SequenceEqual(["cafe", "dock"]),
            "reachable destinations exclude current, blocked and disconnected places");
        plan.Mode = "walk";
        plan.Minutes = 12;
        plan.Filter();
        Check.That(plan.Places.Single().Id == "dock" && plan.Selected?.ActionId == "footbridge",
            "mode and duration must match the same route");
        plan.Minutes = 0;
        plan.Filter();
        Check.That(plan.Ranked.Length == 0, "a zero-minute budget is distinct from no limit");
        plan.Clear();
        plan.Query = "Secret";
        plan.Filter();
        Check.That(plan.Places.Length == 0 && !plan.SameMap(map with { Journeys = [] }, true) &&
            !plan.SameMap(map, false) && plan.SameMap(map with { Readers = [new("inn", "Kit", null, false)] }, true),
            "never search unpublished labels, invalidate changed permissions and retain searches on reader updates");

        await Render(map);
        Console.WriteLine("Passed map discovery, reachability, travel filters, route comparison and read-only sharing.");
    }

    private static async Task CheckAtlasAsync()
    {
        const string first = "The bell rang.\n\nAda reached the harbour. She noticed a warehouse.";
        const string second = "The warehouse doors opened.";
        var pier = new Scene { Id = "morning", Chapter = 1, ViewpointId = "ada", Location = "Waterfront", Passage = first,
            People = [new() { Id = "ben", Name = "Ben", ObservesActions = true },
                new() { Id = "voice", Name = "Caller", HearsSpeech = true }] };
        var store = new Scene { Id = "noon", Chapter = 2, ViewpointId = "ada", Location = "Yard", Passage = second };
        var book = new BookEdition { Id = "relay", Edition = "1.0", Scenes = [pier, store] };
        var atlas = new StoryGeography
        {
            Version = 3, Credit = "Illustrative harbour survey",
            Places = [
                new("quay","Harbour","waterfront",new(50.125,-5.51)) { Precision = "fictional",
                    Hierarchy = ["Cornwall","Undisclosed street"] },
                new("yard","Warehouse","landmark",new(50.123,-5.53)) { Precision = "approximate" },
                new("restricted","Undisclosed street","landmark",new(50.122,-5.56))
            ],
            Scenes = [
                new(pier.Id,"quay") { PassageSha256 = StoryGeography.PassageHash(pier),
                    AfterOffset = first.IndexOf(" She", StringComparison.Ordinal), EvidenceLength = "the harbour.".Length, KnownPlaces = ["yard"] },
                new(store.Id,"yard") { PassageSha256 = StoryGeography.PassageHash(store),
                    AfterOffset = second.Length, EvidenceLength = second.Length }
            ],
            Connections = [new("quay","yard","carriage",1640,14), new("yard","restricted","walk",600,8)]
        };
        atlas.Validate(book);
        var edition = new PublishedBook(book,new(),"survey",new Dictionary<string,string>())
        {
            Metadata = new() { ReadingMap = atlas }
        };
        var state = new Reading { Id = Guid.NewGuid(), BookId = book.Id, Edition = book.Edition, SceneId = pier.Id };
        static Moment Page(Scene scene) => new(scene.Title,scene.Id,scene.Location,scene.Chapter,0,[],scene.Passage,
            null,null,"authored",[],scene.ViewpointId);
        var opening = Page(pier);
        ReadingMap? Map(Moment page) => ReadingGeography.For(edition, new(state,edition.Digest,[page],[]),pier,"Ada",
            [new("ben","Ben",[]),new("voice","Caller",[])]);
        var here = Map(opening)!;
        Check.That(here.Through(6,false)==null &&
            here.Through(7,false) is {Here:"quay",Places.Count:1, PeopleHere.Count:0, Connections.Count:0, Journeys.Count:0} &&
            here.Through(11,true) is {Places.Count:1} && ReferenceEquals(here.Through(11,false),here),
            "The first citation releases only the current pin. Late contacts, destinations and travel require the full passage.");
        Check.That(here.AfterWord == 11 && here.Here == "quay" && here.PeopleHere.SequenceEqual(["Ben"]) &&
            here.Places.Count == 2 && here.Places[0].Hierarchy.SequenceEqual(["Cornwall"]) &&
            here.Connections is [{ Mode:"carriage", Minutes:14 }] && here.Journeys.Count == 0 &&
            Map(opening with { ReadThrough = first.IndexOf(" She", StringComparison.Ordinal)-1 }) == null &&
            Map(opening with { SourceOffset = first.Length-4, Text = first[^4..] }) == null &&
            Map(opening with { Text = first.Replace("harbour","pier") }) == null,
            "Unreached or changed evidence, distant voices and secret destinations cannot create a marker or a journey.");
        var clipped = opening with { ReadThrough = first.IndexOf(" She", StringComparison.Ordinal) };
        var reply = opening with { Text = "Ada nodded." };
        Check.That(Map(clipped) is { Here:"quay", Places.Count:1, PeopleHere.Count:0, Connections.Count:0 } &&
            ReadingGeography.For(edition, new(state with { Revision = 1 },edition.Digest,[clipped,reply],[]),
                pier,"Ada",[]) is { Here:"quay", Places.Count:1, Connections.Count:0 },
            "A reply after an interrupted visit cannot establish destinations that had yet to appear.");
        var source = new Scene { Id = "chapter", Chapter = 1, ViewpointId = "source-narrator", Location = "Waterfront",
            Passage = first, Actions = [new() { Id = "enter-crew", To = "crew" }, new() { Id = "enter-morning", To = pier.Id }] };
        var crew = new Scene { Id = "crew", Chapter = 1, ViewpointId = "leo", Location = "Waterfront", Passage = first };
        var linkedBook = new BookEdition
        {
            Id = book.Id, Edition = book.Edition, Scenes = [source,pier,crew],
            Characters = [new() { Id="ada", Name="Ada" }, new() { Id="leo", Name="Leo" }]
        };
        var linkedMap = new StoryGeography { Version=3, Credit=atlas.Credit, Places=atlas.Places, Connections=atlas.Connections,
            Scenes = [atlas.Scenes[0], new(source.Id,"restricted")
                { PassageSha256 = StoryGeography.PassageHash(source), AfterOffset=first.Length, EvidenceLength=first.Length }] };
        linkedMap.Validate(linkedBook);
        var linkedEdition = edition with { Book = linkedBook, Metadata = new() { ReadingMap=linkedMap } };
        var linked = Page(crew) with { Narration=new(source.Id,0),SourceOffset=0 };
        var own = opening with { Narration=new(source.Id,0),SourceOffset=0 };
        Check.That(PassageRepairs.LinkedOpening(linkedBook,crew,linked,0) != null &&
            ReadingGeography.For(linkedEdition,new(state with { SceneId=crew.Id },edition.Digest,[linked],[]),
                crew,"Leo",[]) == null &&
            ReadingGeography.For(linkedEdition,new(state,edition.Digest,[own],[]),pier,"Ada",[]) is {
                Here:"quay",AfterWord:11,Places.Count:2 },
            "Linked prose and identical location labels grant only explicitly cited viewpoint geography.");
        var arrived = state with
        {
            SceneId = store.Id, Revision = 1, CharacterMemories = [
                new("ada","ben","observed-signal","A nod",pier.Id,0,"Ben"),
                new("ada","voice","heard-from","A call",pier.Id,0,"Caller"),
                new("other","stranger","observed-signal","A nod",pier.Id,0,"Stranger")]
        };
        ReadingMap? History(Moment previous) => ReadingGeography.For(edition,
            new(arrived,edition.Digest,[previous,Page(store)],[]),store,"Ada",[]);
        Check.That(History(opening) is { Here:"yard", PeopleHere.Count:0,
            LastSeen:[{ Character:"Ben",PlaceId:"quay",Chapter:1 }] } &&
            History(opening with { ReadThrough = 3 }) is { LastSeen.Count:0, Places.Count:1, Connections.Count:0 },
            "A witnessed character has a historical place only while the original visit remains disclosed.");
        var section = new SharedSection("A crossing",
            [new(["The bell rang.", "Ada reached the harbour. She noticed a warehouse."],[]), new(["A letter arrived."],[])],[])
            { ChapterSceneId = pier.Id };
        var room = new SharedRoom(Guid.NewGuid(),book.Id,book.Edition,"fixture",0,false,false,0,new(false),[],true,false);
        var later = room with { State = new(false) { Positions = [new(1),new()] } };
        Check.That(SharedLibrary.Map(atlas,section,["Ada","Ben"],room,book) == null &&
            SharedLibrary.Map(atlas,section,["Ada","Ben"],later,book) is {
                Here:"quay", Readers.Count:0, PeopleHere.Count:0, Connections.Count:1 },
            "The shared chapter discloses a reached setting without placing every cast member there.");
        var browser = new JourneyBrowser(here,true) { Query = "Cornwall" };
        browser.Filter();
        Check.That(browser.Places.Single().Id == "quay" && !browser.CanPlan,
            "Hierarchy search finds known sites without granting travel.");
        await using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime>(new NoScript()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var args = new Dictionary<string, object?> { [nameof(ReaderGeography.Map)] = here };
            var output = await renderer.RenderComponentAsync<ReaderGeography>(ParameterView.FromDictionary(args));
            var html = System.Net.WebUtility.HtmlDecode(output.ToHtmlString());
            Check.That(html.Contains("Illustrative position") && html.Contains("50.125° N, 5.51° W") &&
                html.Contains("Estimated routes") && html.Contains("By carriage") && html.Contains("14 min") &&
                !html.Contains("Undisclosed") && !html.Contains("data-scene-request"),
                "The offline place list distinguishes a fictional coordinate and a travel estimate from an action.");
        });
    }

    private static async Task Render(ReadingMap map)
    {
        await using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime>(new NoScript()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var travels = 0;
            async Task<string> View(ReadingMap model, bool travel)
            {
                var args = new Dictionary<string, object?> { [nameof(ReaderGeography.Map)] = model };
                if (travel) args[nameof(ReaderGeography.Travel)] = EventCallback.Factory.Create<ReadingMapJourney>(
                    new object(), _ => { travels++; });
                return (await renderer.RenderComponentAsync<ReaderGeography>(ParameterView.FromDictionary(args))).ToHtmlString();
            }
            var single = await View(map, true);
            Check.That(single.Contains("Reachable only") && single.Contains("Travel mode") && single.Contains("Max travel minutes") &&
                single.Contains("Compare journeys") && !single.Contains("Secret harbour") && !single.Contains("Closed route") &&
                !single.Contains("geography-trip"), "compare journeys at the origin without revealing hidden or blocked actions");
            var away = await View(map with { Here = null }, true);
            Check.That(away.Contains("Two minutes to spare.") && away.Split("data-scene-request").Length == 2 && travels == 0,
                "multiple previews leave a single explicit travel action and never start a trip");
            var shared = await View(map, false);
            Check.That(shared.Contains("Find a place") && !shared.Contains("Reachable only") && !shared.Contains("Travel mode") &&
                !shared.Contains("Max travel minutes") && !shared.Contains("Compare journeys") && !shared.Contains("data-scene-request"),
                "shared maps offer place search without journey controls");
        });
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new NotSupportedException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new NotSupportedException();
    }
}
