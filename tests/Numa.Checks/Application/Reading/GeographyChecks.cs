using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class GeographyChecks
{
    internal static async Task LinkedTravelAsync(string folder)
    {
        var catalog = new BookCatalog(folder);
        var published = catalog.Current(Program.NikaId);
        if (published.Metadata.ReadingMap!=null)
        {
            await AtlasChecks.WalksAsync(catalog,published);
            return;
        }
        var store = new MemoryStore();
        const string owner = "map-excursion-check";
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        await store.GrantBookAsync(owner, published.Book.Id, default);
        var reader = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus);

        foreach (var scenario in new[] { "as-cast-9baf3a40312f", "as-cast-1cfcffbd0d05" })
        {
            var home = await reader.StartAsync(published.Book.Id, scenario);
            var map = home.Geography?.Value ?? throw new InvalidOperationException("The linked opening has no map.");
            var trip = map.Journeys.Single(j => j.PlaceId == "granite-posts");
            var destination = map.Places.Single(p => p.Id == trip.PlaceId);
            Check.That(home.UsesChapterNarration && map.Here == "reich-estate" && !destination.Visited &&
                trip.Minutes == 10 && map.UnknownPoints.Count > 0 &&
                !map.Places.Any(p => p.Id is "independent-pill-laboratory" or "dry-cleaner"),
                "a verified linked viewpoint sees the current chapter map without private place names");
            var visit = await reader.ChooseAsync(home.Id, home.Revision, trip.ActionId, home.SubmissionId);
            Check.That(visit.Location == destination.Name && visit.Minute == home.Minute + trip.Minutes &&
                visit.ViewpointId == home.ViewpointId && visit.ImageUrl is null &&
                visit.Paragraphs.Any(p => p.Contains(destination.Name, StringComparison.Ordinal)) &&
                visit.History.Count == home.History.Count + 1,
                "the walk commits a new passage, clock and position while retiring the old illustration");
            var replay = await reader.ChooseAsync(home.Id, home.Revision, trip.ActionId, home.SubmissionId);
            Check.That(replay.Revision == visit.Revision && replay.Location == visit.Location,
                "a delivery retry cannot charge the journey twice");
            var saved = await reader.GetAsync(home.Id);
            var back = saved.Geography!.Value!.Journeys.Single();
            Check.That(back.PlaceId == map.Here && saved.Geography.Value.Here == trip.PlaceId &&
                saved.Choices.Any(c => c.Id == back.ActionId), "the destination and return journey survive reload");
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseAsync(saved.Id, saved.Revision, trip.ActionId),
                "the departure cannot be repeated from the destination");
            var returned = await reader.ChooseAsync(saved.Id, saved.Revision, back.ActionId);
            Check.That(returned.Location == home.Location && returned.Minute == home.Minute + trip.Minutes + back.Minutes &&
                returned.Geography!.Value!.Places.Single(p => p.Id == trip.PlaceId).Visited &&
                returned.ImageUrl == home.ImageUrl && returned.Paragraphs.Count > 1,
                "returning restores the authorized chapter and remembers the walk");
            var before = await reader.ForkAsync(returned.Id, 0);
            Check.That(before.Minute == home.Minute && !before.Geography!.Value!.Places.Single(p => p.Id == trip.PlaceId).Visited,
                "a fork before the walk has no knowledge of the visit");
        }
        foreach (var chapter in new[] { 25, 26 })
        {
            var replay = await ChapterReading.ReplayAsync(published, chapter, "cast-9baf3a40312f", default);
            await store.WriteAsync(owner, published, replay, null);
            var origin = await reader.GetAsync(replay.State.Id);
            var map = origin.Geography?.Value ?? throw new InvalidOperationException($"Missing chapter {chapter} map.");
            Check.That(map.Here == "reich-estate" && map.Journeys.All(j => j.PlaceId != "reading-room"),
                $"chapter {chapter} keeps this listener at the estate, not a later location in the source");
            var route = map.Journeys.Single(j => j.PlaceId == "granite-posts");
            var there = await reader.ChooseAsync(origin.Id, origin.Revision, route.ActionId, origin.SubmissionId);
            var arrival = there.Geography?.Value ?? throw new InvalidOperationException($"Missing chapter {chapter} return.");
            var back = arrival.Journeys.Single();
            var home = await reader.ChooseAsync(there.Id, there.Revision, back.ActionId);
            Check.That(there.Location != origin.Location && arrival.Here == route.PlaceId &&
                there.ImageUrl is null && there.Minute == origin.Minute + 10 &&
                home.Location == origin.Location && home.Minute == origin.Minute + 20 &&
                home.ViewpointId == origin.ViewpointId && home.Chapter == chapter,
                $"chapter {chapter} supports the verified public path in both directions");
        }
        Check.That(provider.Calls == 0, "travel uses no provider");
        Console.WriteLine($"Passed linked viewpoint travel, return, replay and fork in {published.Book.Title} {published.Book.Edition}.");
    }

    internal static async Task RunAsync(string? folder = null)
    {
        await VisitHistoryChecks.RunAsync();
        var catalog = new BookCatalog(folder ?? Program.LatestBookPath(Program.NikaId));
        var published = catalog.Current(Program.NikaId);
        if (published.Metadata.ReadingMap!=null)
        {
            await AtlasChecks.OpeningsAsync(catalog,published);
            await AtlasChecks.WalksAsync(catalog,published);
            SharedMarkers();
            return;
        }
        var store = new MemoryStore();
        const string owner = "geography-check";
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        await store.GrantBookAsync(owner, published.Book.Id, CancellationToken.None);
        var library = new ReaderLibrary(catalog, store, new TestIdentity(owner, registered: true), writer, menus);

        var opening = await library.StartAsync(published.Book.Id, "as-cast-cf1f1f9d9fe3");
        var map = opening.Geography!.Value!;
        Check.That(map.Here == "reich-estate" && map.Viewpoint == "Max Morrow" &&
            !map.Places.Any(p => p.Id is "inland-dance-club" or "independent-pill-laboratory"),
            "The opening map places Max at the estate and withholds undisclosed destinations.");
        var geography = published.Guide.Geography!;
        var hinted = geography.Place("dry-cleaner")!;
        var privatePlace = geography.Place("independent-pill-laboratory")!;
        Check.That(map.UnknownPoints.Contains(hinted.Point) && !map.UnknownPoints.Contains(privatePlace.Point) &&
            !map.Places.Any(place => place.Id == hinted.Id) && !map.Journeys.Any(journey => journey.PlaceId == hinted.Id),
            "The public map hint carries no place or journey data, and the private location has no marker.");
        Check.That(JsonSerializer.SerializeToElement(map.UnknownPoints, JsonSerializerOptions.Web).EnumerateArray()
                .All(point => point.EnumerateObject().Select(property => property.Name)
                    .Order(StringComparer.Ordinal).SequenceEqual(["latitude", "longitude"])),
            "Anonymous markers send only coordinates to the browser.");
        Check.That(map.Places.Single(p => p.Id == "reich-estate").Availability == "here" &&
            map.Places.Single(p => p.Id == "granite-posts") is { Visited: false, Availability: "available" } &&
            map.Places.Single(p => p.Id == "town-archive").Availability == "no-route",
            "The map distinguishes the origin, an unvisited destination and a known place without a direct route.");
        var route = map.Journeys.Single(j => j.PlaceId == "granite-posts");
        Check.That(route.Minutes == 10 && route.Metres > 0 && route.Path.Count > 1,
            "The approach uses the manuscript's ten-minute walk and a sampled road path.");

        // A map choice is permitted even if the limited suggestions panel didn't pick it.
        var reading = await store.GetAsync(owner, opening.Id);
        var moments = reading.Save.Moments.ToList();
        moments[^1] = moments[^1] with { Menu = [] };
        await store.WriteAsync(owner, published, reading.Save with { Moments = moments }, reading.Revision);
        opening = await library.GetAsync(opening.Id);
        Check.That(opening.Choices.Count == 0, "The trip is exercised directly from the map.");
        var atPosts = await library.ChooseAsync(opening.Id, opening.Revision, route.ActionId, opening.SubmissionId);
        Check.That(atPosts.Geography!.Value!.Here == "granite-posts" && atPosts.Minute == opening.Minute + route.Minutes,
            "A map action changes the place and charges its travel time through the ordinary reading service.");
        var reloaded = await library.GetAsync(atPosts.Id);
        Check.That(reloaded.Geography!.Value!.Here == "granite-posts" &&
            reloaded.Geography.Value.Places.Single(p => p.Id == "reich-estate").Visited,
            "Reload restores the destination and this viewpoint's known visits.");
        var illegal = false;
        try { await library.ChooseAsync(atPosts.Id, atPosts.Revision, route.ActionId); }
        catch (InvalidOperationException) { illegal = true; }
        Check.That(illegal, "A stale map action is unavailable from a different origin.");

        var back = reloaded.Geography.Value.Journeys.Single(j => j.PlaceId == "reich-estate");
        var returned = await library.ChooseAsync(atPosts.Id, atPosts.Revision, back.ActionId);
        var recorded = new VisitHistory(returned, 0, atPosts.Location);
        Check.That(recorded.Here is { Stays.Count: 2 } homeVisit && homeVisit.Name == opening.Location &&
            recorded.Route.Select(p => p.Name).SequenceEqual([opening.Location, atPosts.Location]),
            "a round trip records two stays at the estate and a route to the earlier stop");
        Check.That(returned.Geography!.Value!.Here == "reich-estate" && returned.Minute == atPosts.Minute + back.Minutes,
            "Returning from an authored stop restores the origin passage and charges the return journey.");
        var fork = await library.ForkAsync(returned.Id, 0);
        Check.That(fork.Geography!.Value!.Here == "reich-estate" && fork.Minute == opening.Minute &&
            !fork.Geography.Value.Places.Single(p => p.Id == "granite-posts").Visited,
            "A fork discards visits and journey time after the fork point.");

        var action = published.Book.FindScene("role.cast-cf1f1f9d9fe3.1")!;
        Check.That(published.Guide.Geography!.JourneysFrom(action.Id).Count() == 1,
            "Map actions are edition data attached to the exact passage.");

        var other = await library.StartAsync(published.Book.Id, "as-cast-95cd6976f02a");
        var earlier = (await store.GetAsync(owner, other.Id)).Save.State;
        var next = published.Scene(earlier.SceneId).Actions.First(a => a.Id == earlier.SceneId + ".choice.1");
        other = await Choose(other, next.Id);
        Check.That(other.Geography?.Value is { } alternate && alternate.Here == "reich-estate" &&
            alternate.Journeys.Any(j => j.PlaceId == "salem-university" && j.Mode == "car" && j.Minutes == 36) &&
            !alternate.Places.Any(p => p.Id == "keane-outpatient"),
            "The alternate viewpoint gets its own known destinations and timings.");
        Check.That(other.Geography?.Value is { } revealed &&
            revealed.Places.Any(place => place.Id == hinted.Id && place.Point == hinted.Point) &&
            !revealed.UnknownPoints.Contains(hinted.Point),
            "The named marker replaces the anonymous hint once the viewpoint knows the place.");

        var max = await library.StartAsync(published.Book.Id, "as-cast-9baf3a40312f");
        var wharf = await FollowMax(max, 10);
        var excursion = await library.ForkAsync(wharf.Id, await StoryRevision(wharf));
        var cafe = await Travel(excursion, "usual-cafe");
        var archive = await Travel(cafe, "town-archive");
        Check.That(!archive.Geography!.Value!.Places.Any(p => p.Id == "reading-room"),
            "The upstairs reading room stays hidden until Max learns about it.");
        archive = await Choose(archive, "map-archive.read-notice");
        var room = await Travel(archive, "reading-room");
        var researched = await Choose(room, "map-archive.check-index");
        Check.That((await store.GetAsync(owner, researched.Id)).Save.State.Facts.Contains("map-archive.pier-road"),
            "Following a map route and investigating the destination records knowledge.");

        var breakfast = await FollowMax(wharf, 83);
        var estate = await Choose(breakfast, "map-keane.check-rota");
        var rota = (await store.GetAsync(owner, estate.Id)).Save.State;
        var beforeTrip = rota.Revision;
        var announced = geography.Version == 2;
        if (announced)
        {
            CheckTimetableValidation(published.Book, geography);
            var timings = estate.Geography!.Value!.Journeys.Single(j => j.ActionId == "map-keane.outbound").Timing;
            Check.That(timings.Count == 2 && timings[0].Contains("13 min to spare") &&
                timings[1].Contains("24 min") && timings[1].Contains("2 min for the task") &&
                timings[1].Contains("10 min to spare"),
                $"The map accounts for the return cab and work at the gate. Received {string.Join(" / ", timings)}");
            Check.That(!geography.Timings(published.Book, rota, "map-keane.outbound", (_, _, _) => false).Any(),
                "A deadline in an unread passage must be withheld.");
            var beforeWait = await library.ForkAsync(estate.Id, beforeTrip);
            var stopped = await library.CustomAsync(beforeWait.Id, beforeWait.Revision, "wait 6 minutes");
            Check.That(stopped.Context!.Changes.Value.Any(c => c.Group == "Opportunities that closed" &&
                c.Detail.Contains("half an hour")), "The recap explains the lost window with the witnessed constraint.");
            var last = WaitUntil(published.Book, rota, 10);
            Check.That(geography.Timings(published.Book, last, "map-keane.outbound", (_, _, _) => true)
                    .Single(t => t.RoundTrip).Margin == 0,
                "Completing the task at the deadline leaves no time to spare.");
        }
        var clinic = await Travel(estate, "keane-outpatient");
        Check.That(clinic.Minute == estate.Minute + 12 && clinic.Geography!.Value!.Here == "keane-outpatient",
            "The clinic trip takes twelve story minutes.");
        var atDesk = (await store.GetAsync(owner, clinic.Id)).Save.State;
        if (announced)
        {
            Check.That(clinic.Geography!.Value!.Journeys.Single(j => j.ActionId == "map-keane.return")
                .Timing.Single().Contains("10 min to spare"), "Return timing uses the original appointment clock.");
            var asked = StoryEngine.Apply(published.Book, rota, "map-keane.request-help");
            var helped = WaitUntil(published.Book, StoryEngine.Apply(published.Book, asked, "map-keane.outbound"), 19);
            var alone = WaitUntil(published.Book, atDesk, 19);
            Check.That(helped.Events.Any(e => e.RuleId == "map-keane.karla-handoff" && e.Outcome == EventOutcome.Applied) &&
                geography.Timings(published.Book, helped, "map-keane.return", (_, _, _) => true)
                    .SequenceEqual(geography.Timings(published.Book, alone, "map-keane.return", (_, _, _) => true)),
                "A successful handoff away from Max does not reveal itself through a change in travel advice.");
        }
        var immediate = await Travel(await library.ForkAsync(clinic.Id, atDesk.Revision), "reich-estate");
        var home = (await store.GetAsync(owner, immediate.Id)).Save.State;
        Check.That(immediate.Minute == estate.Minute + 24 &&
            home.Events.Count(e => e.RuleId is Van or Desk && e.Outcome == EventOutcome.Pending) == 2,
            "Returning immediately puts Max home one minute before reception closes.");
        RotaClock(published.Book, rota, atDesk, home);
        var ready = await Choose(immediate, "map-keane.finish-on-time");
        Check.That(ready.Minute == estate.Minute + 26 && ready.Situations.Any(s => s.Contains("ready on time", StringComparison.Ordinal)),
            "Closing the desk during the two-minute handoff does not stop Max at the estate.");

        var dismissed = await Choose(clinic, "map-keane.ask");
        Check.That(dismissed.KnownFacts.Any(f => f.Contains("without an appointment", StringComparison.Ordinal)),
            "The unannounced visit has a saved authored outcome.");

        var backEarly = await Travel(dismissed, "reich-estate");
        var closed = backEarly.Geography!.Value!.Places.Single(p => p.Id == "keane-outpatient");
        if (announced)
            Check.That(closed.Timing?.Contains("4:49") == true && closed.Timing.Contains("13 min too late"),
                $"Explain the missed cab with the announced closing time. Received {closed.Timing}");
        Check.That(closed is { Visited: true, Availability: "unavailable", Timing: not null } &&
            !backEarly.Geography.Value.Journeys.Any(j => j.PlaceId == closed.Id),
            "A known clinic remains on the map when its departure window expires.");
        illegal = false;
        try { await library.ChooseAsync(backEarly.Id, backEarly.Revision, "map-keane.outbound"); }
        catch (InvalidOperationException) { illegal = true; }
        Check.That(illegal, "The reading service also rejects a saved journey ID after its departure window.");
        var finished = await Choose(backEarly, "map-keane.finish-on-time");
        Check.That(finished.Situations.Any(s => s.Contains("ready on time", StringComparison.Ordinal)),
            "The faster round trip leaves enough time to finish the laundry.");

        var retried = await library.ForkAsync(estate.Id, beforeTrip);
        var delayed = await Travel(retried, "keane-outpatient");
        Task<ReadingView> SubmitWait() => library.ChooseAsync(delayed.Id, delayed.Revision, "map-keane.wait", delayed.SubmissionId);
        var simultaneous = await Task.WhenAll(SubmitWait(), SubmitWait());
        var later = await SubmitWait();
        if (announced)
            Check.That(later.Geography!.Value!.Journeys.Single(j => j.ActionId == "map-keane.return")
                .Timing.Single().Contains("5 min too late"), "The map warns of a missed deadline before the trip home.");
        Check.That(later.Revision == delayed.Revision + 1 && later.Minute == delayed.Minute + 15 &&
            simultaneous.All(v => v.Revision == later.Revision && v.Minute == later.Minute &&
                v.History[^1].Text == later.History[^1].Text) &&
            (await store.GetAsync(owner, later.Id)).Save.State.Events.Count(e =>
                e.RuleId == Desk && e.Outcome == EventOutcome.Applied) == 1,
            "two submissions and a delayed retry share one wait and one reception closure");
        later = await Travel(later, "reich-estate");
        Check.That(later.Minute == estate.Minute + 39 && later.Situations.Any(s => s.Contains("missed the van", StringComparison.Ordinal)),
            "Waiting at the clinic can cause an offsite deadline to pass before Max returns.");
        var late = (await store.GetAsync(owner, later.Id)).Save.State;
        Check.That(Changes(late).SequenceEqual([(Desk, rota.Minute + 25), (Van, rota.Minute + 36)]) &&
            (await library.GetAsync(ready.Id)).Situations.Any(s => s.Contains("ready on time", StringComparison.Ordinal)),
            "Both events persist at their due minutes and the missed van stays out of the immediate-return fork.");
        var reprimanded = await Choose(later, "map-keane.finish-late");
        Check.That(reprimanded.Situations.Any(s => s.Contains("sorted after the van left", StringComparison.Ordinal)),
            "Karla's reprimand resolves the later consequence through an ordinary saved turn.");

        var station = new BookCatalog(Program.Fixture("station"));
        var stationId = station.Latest.Single().Book.Id;
        var stationReader = new ReaderLibrary(station, store, await store.BookOwnerAsync(owner, stationId), writer, menus);
        var unmapped = await stationReader.StartAsync(stationId);
        Check.That(unmapped.Geography is null && unmapped.Paragraphs.Count > 0 && unmapped.Choices.Count > 0,
            "An authored viewpoint opens without geographic metadata.");
        Check.That(new VisitHistory(unmapped, 0).Here?.First.Turn == 0,
            "The opening visit is available without geographic metadata.");
        SharedMarkers();

        async Task<ReadingView> Choose(ReadingView view, string actionId) =>
            view.ContinueReading?.Id == actionId || view.Choices.Any(choice => choice.Id == actionId)
                ? await library.ChooseAsync(view.Id, view.Revision, actionId)
                : await library.CustomAsync(view.Id, view.Revision, actionId);

        async Task<ReadingView> FollowMax(ReadingView view, int number)
        {
            for (var step = 0; step < published.TotalChapters; step++)
            {
                var sceneId = (await store.GetAsync(owner, view.Id)).Save.State.SceneId;
                if (sceneId == $"role.cast-9baf3a40312f.{number}") return view;
                view = await Choose(view, view.ContinueReading?.Id ?? sceneId + ".choice.1");
            }
            throw new InvalidOperationException($"Max's route did not reach section {number}.");
        }

        Task<ReadingView> Travel(ReadingView view, string placeId) =>
            library.ChooseAsync(view.Id, view.Revision, view.Geography!.Value!.Journeys.Single(j => j.PlaceId == placeId).ActionId);

        async Task<int> StoryRevision(ReadingView view) => (await store.GetAsync(owner, view.Id)).Save.State.Revision;
    }

    private const string Desk = "map-keane.reception-closes";
    private const string Van = "map-keane.laundry-deadline";

    private static IEnumerable<(string Id, int Minute)> Changes(Reading state) =>
        state.SituationHistory.Where(change => change.Cause == SituationCause.Event && change.SourceId is Desk or Van)
            .Select(change => (change.SourceId, change.Minute));

    // A window can interrupt the first wait. Resume explicitly to reach the
    // clock boundary under test, keeping every intervening observation.
    private static Reading WaitUntil(BookEdition book, Reading state, int minutes)
    {
        var target = state.Minute + minutes;
        while (state.Minute < target)
        {
            var next = PhysicalItems.Wait(book, state, $"wait {target - state.Minute} minutes")!.Value.State;
            Check.That(next.Minute > state.Minute && next.Minute <= target, "A resumed wait makes bounded progress.");
            state = next;
        }
        return state;
    }

    private static void RotaClock(BookEdition book, Reading rota, Reading clinic, Reading home)
    {
        const string outbound = "map-keane.outbound", finish = "map-keane.finish-on-time";
        var start = rota.Minute;
        Reading Wait(Reading state, int minutes) => WaitUntil(book, state, minutes);
        bool Offered(Reading state, string action) => StoryEngine.Available(book, state).Any(a => a.Id == action);

        Check.That(rota.Turns[^1] is { FromSceneId: "role.cast-9baf3a40312f.83", ActionId: "map-keane.check-rota" } &&
            book.FindScene(rota.SceneId)?.Chapter == book.FindScene(rota.Turns[^1].FromSceneId)?.Chapter,
            "The rota starts the clock in the current chapter on Max's route.");
        foreach (var (id, delay) in new[] { (Desk, 25), (Van, 36) })
        {
            var pending = rota.Events.Single(e => e.RuleId == id);
            Check.That(pending.Outcome == EventOutcome.Pending && pending.CauseRevision == rota.Revision &&
                pending.CauseMinute == start && pending.DueMinute == start + delay, $"{id} runs from checking the rota.");
        }

        var lastCab = Wait(rota, 12);
        var expired = Wait(lastCab, 1);
        Check.That(Offered(lastCab, outbound) && expired.Minute == start + 13 && !Offered(expired, outbound) &&
            !Offered(Wait(expired, 1), outbound), "Only a cab arriving before reception closes may depart.");
        foreach (var offset in new[] { -1, 0, 1 })
        {
            var atDesk = Wait(clinic, 13 + offset);
            var atGate = Wait(home, 12 + offset);
            Check.That(atDesk.Minute == start + 25 + offset && Offered(atDesk, "map-keane.ask") == (offset < 0) &&
                Offered(atDesk, "map-keane.wait") == (offset < 0), $"Check reception choices at minute {25 + offset}.");
            Check.That(atGate.Minute == start + 36 + offset && Offered(atGate, finish) == (offset < 0) &&
                Offered(atGate, "map-keane.finish-late") == (offset >= 0), $"Check laundry choices at minute {36 + offset}.");
            foreach (var (state, id, due) in new[] { (atDesk, Desk, 25), (atGate, Van, 36) })
            {
                var occurrence = state.Events.Single(e => e.RuleId == id);
                Check.That(offset < 0 ? occurrence is { Outcome: EventOutcome.Pending, ResolvedMinute: null } :
                    occurrence.Outcome == EventOutcome.Applied && occurrence.ResolvedMinute == start + due &&
                    occurrence.ResolvedRevision == state.Revision, $"{id} resolves exactly at its deadline.");
            }
        }

        var inTime = StoryEngine.Apply(book, Wait(home, 9), finish);
        var interrupted = StoryEngine.Apply(book, Wait(home, 10), finish);
        Check.That(inTime.Minute == start + 35 && inTime.Turns[^1].ActionId == finish &&
            Wait(inTime, 2).Events.Single(e => e.RuleId == Van).Outcome == EventOutcome.Cancelled &&
            interrupted.Minute == start + 36 && ActionTiming.WasInterrupted(interrupted.Turns[^1]) &&
            Offered(interrupted, "map-keane.finish-late"), "Finishing one minute earlier avoids a handoff interrupted at five.");

        var longWait = Wait(home, 13);
        var steps = Wait(Wait(home, 1), 12);
        Check.That(Changes(longWait).SequenceEqual([(Desk, start + 25), (Van, start + 36)]) &&
            Changes(longWait).SequenceEqual(Changes(steps)), "The same two events occur in time order across one wait or two.");

        // The edition has no tie. Shift only the pending desk occurrence in a separate reading.
        var tied = home with { Events = home.Events.Select(e => e.RuleId == Desk ? e with { DueMinute = start + 36 } : e).ToList() };
        Check.That(Changes(Wait(tied, 13)).SequenceEqual([(Van, start + 36), (Desk, start + 36)]) &&
            Changes(Wait(Wait(tied, 11), 2)).SequenceEqual([(Van, start + 36), (Desk, start + 36)]),
            "Equal-minute events of equal priority and trigger revision take their original registration order.");
    }

    private static void CheckTimetableValidation(BookEdition book, StoryGeography map)
    {
        var route = map.Journeys.Single(j => j.ActionId == "map-keane.outbound");
        var entry = route.Deadlines!.Single(d => d.ReturnActionId != null);
        void Reject(MapDeadline deadline, int version = 2)
        {
            var trial = new StoryGeography
            {
                Version = version, Credit = map.Credit, Scenes = map.Scenes, Places = map.Places,
                Journeys = map.Journeys.Select(j => j == route ? j with { Deadlines = [deadline] } : j).ToArray()
            };
            Check.Throws<BookValidationException>(() => trial.Validate(book), "A malformed timetable must fail at load.");
        }
        Reject(entry, 1);
        Reject(entry with { Evidence = "Private intention" });
        Reject(entry with { ReturnActionId = "map-keane.wait" });
        Reject(entry with { EventId = "map-keane.karla-handoff" });
    }

    private static void SharedMarkers()
    {
        if (Program.OptionalBookPath("tom-sawyer") is not { } sharedPath) return;
        var catalog = new BookCatalog(sharedPath);
        var edition = catalog.Current("tom-sawyer");
        var story = edition.Metadata.ReadTogether!;
        var geography = edition.Guide.Geography;
        var names = new Dictionary<int, string> { [0] = "Alex Martin", [1] = "Jordan Rivera" };
        var room = new SharedRoom(Guid.NewGuid(), edition.Book.Id, edition.Book.Edition, story.Fingerprint, 0,
            false, false, 1, SharedReading.Start(story, false), [], true, false) { ReaderNames = names };
        var roles = story.Roles.Select(role => edition.Book.Characters.Single(character => character.Id == role).Name).ToArray();
        var opening = SharedLibrary.Map(geography, story.Sections[0], roles, room)!;
        Check.That(opening.Readers.Count == 2 && opening.Readers[0] is { IsYou: true, Username: "Alex Martin" } &&
            opening.Readers[1] is { IsYou: false, Username: "Jordan Rivera" } &&
            opening.Readers.All(reader => reader.PlaceId == opening.Here),
            "The shared opening maps both readers to their characters' current place and supplies their registration names.");
        var remote = story.Sections.Single(section => section.Title == "Down to the water");
        Check.That(SharedLibrary.Map(geography, remote, roles, room)!.Readers.Single().IsYou &&
            SharedLibrary.Map(geography, remote, roles, room with { Seat = 1 })!.Readers.Count == 2,
            "Another reader appears at a separate location only where the current viewpoint can disclose it.");
        Check.That(SharedLibrary.Map(geography, story.Sections[0], roles, room with { OpenSeats = [1] })!.Readers.Count == 1 &&
            SharedLibrary.Map(geography, story.Sections[0], roles, room with { Seat = -1 }) is null,
            "Unclaimed seats and visitors cannot introduce reader markers.");
    }
}
