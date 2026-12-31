using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RouteReconnectionChecks
{
    private const string Purpose = "send a storm warning";
    private const string Cue = "The signal desk and relay hut both serve the coast.";
    private const string Alternative = "Walk to the relay hut";
    private const string Future = "A violet light marks the tide line.";

    private static BookCatalog Catalog(bool blocked = false, bool earn = true, bool delayed = false)
    {
        var method = new GoalMethod(Purpose, Cue, "The tide may turn.", "The keeper may object.");
        var book = new BookEdition
        {
            Id = "relay", Edition = "1.0", Title = "The Relay", Author = "Fixture", Description = "A watch.",
            FormatVersion = 23, StartScene = "office", Cover = "cover.png", IncidentalPolicy = new(),
            NarrativeStyle = new() { Tense = "Present", Perspective = "First person", Tone = "Quiet" },
            Situations = delayed ? [new("signal","protagonist","Signal strength") { InitialValue=0, Minimum=0, Maximum=1 }] : [],
            EventRules = delayed ? [new("warm",new("office","decline"),"protagonist","office","Wait for the radio to warm up.")
                { Delay=10, LocationIndependent=true, SituationChanges=[new("signal") { Set=1 }] }] : [],
            Facts = [
                new() { Id = "badge", Kind = "item", Label = "A duty badge", ReaderVisible = true },
                new() { Id = "visitor", Kind = "knowledge", Label = "The public path", ReaderVisible = true },
                new() { Id = "sent", Kind = "knowledge", Label = "Warning delivered", ReaderVisible = true }
            ],
            Scenes = [
                new() { Id = "office", Chapter = 1, Title = "The post", Location = "Office", ViewpointName = "Tay",
                    Passage = "The keeper offers me a post.",
                    Actions = [
                        new() { Id = "accept", Label = "Accept the post", Passage = "I pin on the badge.", To = "station", Add = ["badge"] },
                        new() { Id = "decline", Label = "Decline the post", Passage = "I learn the public path.", To = "station", Add = ["visitor"] }
                    ] },
                new() { Id = "station", Chapter = 2, Title = "Signal", Location = "Station", ViewpointName = "Tay",
                    Passage = Cue,
                    Actions = [
                        new() { Id = "direct", Label = "Use the signal desk", Passage = "I transmit the warning.",
                            Method = method, To = "coast", Add = ["sent"], Requires = ["badge"] },
                        new() { Id = "side", Label = Alternative, Passage = "I reach the hut.",
                            Method = method, To = "hut", Minutes = 7, Requires = ["visitor"] },
                        new() { Id = "stay", Label = "Stay indoors", Passage = "I stay indoors." }
                    ] },
                new() { Id = "hut", Chapter = 3, Title = "Relay", Location = "Hut", ViewpointName = "Tay",
                    Passage = "The receiver ticks.",
                    Actions = [
                        new() { Id = "relay", Label = "Relay the warning", Passage = "I signal the keeper.", To = "coast",
                            SituationRequires = delayed ? [new("signal") { AtLeast=1 }] : [],
                            Minutes = 3, Add = earn ? ["sent"] : [], Requires = [blocked ? "badge" : "visitor"] },
                        new() { Id = "pause", Label = "Pause to listen", Passage = "I listen." }
                    ] },
                new() { Id = "coast", Chapter = 4, Title = "Answer", Location = "Shore", ViewpointName = "Tay",
                    Passage = Future,
                    Actions = [new() { Id = "read", Label = "Read the answer", Passage = "The reply is clear.",
                        To = "end", Requires = ["sent"] },
                        new() { Id = "hold", Label = "Watch the coast", Passage = "I watch the tide.", Minutes = 1 }] },
                new() { Id = "end", Chapter = 5, Title = "Clear", Location = "Shore", ViewpointName = "Tay",
                    Passage = "The lamp goes out.", Ending = true }
            ]
        };
        return ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
    }

    private sealed class Writer : IStoryProvider
    {
        public bool Enabled => true;
        internal int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task, string instruction, object input, int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var context = task == StoryTask.Reasoning ? data.GetProperty("context") : data;
            var option = context.GetProperty("interruptedPurpose");
            Check.That(option.EnumerateObject().Count() == 2 && option.GetProperty("purpose").GetString() == Purpose &&
                option.GetProperty("available").GetString() == Alternative &&
                !data.GetRawText().Contains(Future,StringComparison.Ordinal) &&
                !data.GetRawText().Contains("The receiver ticks.",StringComparison.Ordinal) &&
                !data.GetRawText().Contains("Warning delivered",StringComparison.Ordinal),
                "A draft or review received a future location, effect or passage.");
            object answer = task == StoryTask.Reasoning
                ? new { opening = true, choices = new[] { true } }
                : new { accepted = true, objectChanges = Array.Empty<string>(), title = "The rain", location = "Station",
                    passage = "I hear rain ticking against the panes.",
                    choices = new[] { new { label = "Watch the rain", outcome = "The drops meet in a crooked line." } } };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer));
        }
    }

    private static async Task<SavedRun> Station(PublishedBook edition, string choice = "decline") =>
        await PreviewNavigation.AdvanceAsync(edition,PreviewNavigation.Open(edition,edition.StartReading(null)),
            choice,null,() => null);

    internal static async Task RunAsync()
    {
        var catalog = Catalog();
        var edition = catalog.Latest.Single();
        var station = await Station(edition);
        var accepted = await Station(edition,"accept");
        var direct = await PreviewNavigation.AdvanceAsync(edition,accepted,"direct",null,() => null);
        Check.That(ReaderDetours.InterruptedPurpose(edition,accepted) == null &&
            ReaderDetours.InterruptedPurpose(edition,station) != null && !station.State.Facts.Contains("badge"),
            "The route should depend on the actual earlier decision.");
        foreach (var other in new[] { Catalog(blocked:true), Catalog(earn:false) })
        {
            var changed = other.Latest.Single();
            Check.That(ReaderDetours.InterruptedPurpose(changed,await Station(changed)) == null,
                "A blocked intermediate step or missing downstream prerequisite still offered a return.");
        }
        var opening = new ReaderDetour("The sill","Station","A grain of salt clings to the sill.",
            [new("Study the grain","Its edges are sharp.")]);
        var side = await ReaderDetours.RecordAsync(station,edition,
            (b,s) => Task.FromResult(MenuComposer.Local(b,s)),opening,opening.Title,opening.Passage,"Look at the sill",false);
        var provider = new Writer();
        var writer = new StoryWriter(provider);
        var second = await PreviewNavigation.AdvanceAsync(edition,side,null,"Listen to the weather",() => writer);
        var current = second.Moments[^1];
        Check.That(provider.Calls == 2 && current.Detour?.ReturnAction?.ActionId == "side" &&
            current.Menu is { Count: <= 4 } menu && menu.Any(c => c.Label == Alternative) &&
            menu.Any(c => c.Label == "Return to the story") &&
            second.State.SceneId == "station" && !second.State.Facts.Contains("sent"),
            "One explicitly requested encounter must leave the onward decision uncommitted.");
        var stale = second with { State = second.State with { Facts = [] } };
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            PreviewNavigation.AdvanceAsync(edition,stale,"side",null,() => null),"Stale suggestion bypassed eligibility.");
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            PreviewNavigation.AdvanceAsync(edition,second,"direct",null,() => null),"A closed gate became selectable.");
        var typed = await PreviewNavigation.AdvanceAsync(edition,second,null,Alternative,() => null);
        var store = new MemoryStore();
        const string owner = "reconnection";
        var library = new ReaderLibrary(catalog,store,await store.BookOwnerAsync(owner,edition.Book.Id),
            writer,new(provider));
        await store.WriteAsync(owner,edition,second,null);
        var loaded = await library.GetAsync(second.State.Id);
        Task<ReadingView> Go(ReadingView v, string action) =>
            library.WithSnapshot(v).ChooseAsync(v.Id,v.Revision,action,v.SubmissionId);
        var hut = await Go(loaded,"side");
        var replay = await Go(loaded,"side");
        Check.That(typed.State.SceneId == "hut" && hut.Snapshot!.Save.State.SceneId == "hut" &&
            hut.Minute == loaded.Minute + 7 && hut.Revision == replay.Revision &&
            !typed.State.Facts.Contains("sent") && !hut.Snapshot.Save.State.Facts.Contains("sent"),
            "A return must pay the first leg once and stop before the next decision.");
        var coast = await Go(hut,"relay");
        var state = coast.Snapshot!.Save.State;
        Check.That(state.SceneId == direct.State.SceneId && state.Facts.Contains("sent") &&
            !state.Facts.Contains("badge") && state.Minute == hut.Minute + 3 && coast.Choices.Any(c => c.Id == "read") &&
            provider.Calls == 2, "Reconvergence dropped a real consequence or substituted the original choice.");
        var fork = await library.ForkAsync(coast.Id,loaded.History.Count - 1);
        var back = await library.CustomAsync(fork.Id,fork.Revision,"return");
        Check.That(back.Snapshot!.Save.State.SceneId == "station" && !back.Snapshot.Save.State.Facts.Contains("sent") &&
            provider.Calls == 2, "The ordinary return or an earlier fork inherited a future outcome.");
        await EpisodesAsync();
    }

    private sealed class Episodes(AiCreditAccess access) : IStoryProvider
    {
        private const string First = "I can pick out a gap in the static.";
        private const string Second = "The silences now come in pairs.";
        public bool Enabled => access.Current?.Model == ReadingModelOption.LocalId;
        public bool UsesLocalWriting => true;
        internal List<Guid> Calls { get; } = [];
        internal bool Approve { get; set; } = true;
        public Task<IReadOnlyList<ReadingModelOption>> ReadingModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReadingModelOption>>([new("local","Test model",true)]);

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(access.Current!.Operation);
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var context = task == StoryTask.Reasoning ? data.GetProperty("context") : data;
            var path = context.GetProperty("route");
            var first = path.GetProperty("episode").GetInt32() == 1;
            Check.That(path.GetProperty("purpose").GetString() == Purpose &&
                (first || path.GetProperty("previous").GetString() == First && path.GetProperty("nextEpisode").GetBoolean()) &&
                context.GetProperty("interruptedPurpose").ValueKind == JsonValueKind.Null &&
                !data.GetRawText().Contains(Future,StringComparison.Ordinal),
                "The ongoing scene lost its earlier purpose or received an unearned future.");
            object answer = task == StoryTask.Reasoning
                ? new { opening = true, choices = new[] { true }, progress = Approve }
                : new { accepted = true, objectChanges = Array.Empty<string>(), title = first ? "The hiss" : "The pause",
                    location = "Station", passage = first ? First : Second, progress = first ? First : Second,
                    choices = new[] { new { label = "Count the beats", outcome = "I count to four." } } };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer));
        }
    }

    private static async Task EpisodesAsync()
    {
        var catalog = Catalog(delayed:true);
        var book = catalog.Latest.Single();
        var station = await Station(book);
        const string here = "A path leads from the station to the lookout.";
        var opening = new ReaderDetour("The path","Station",here,[new("Look down","The gravel is wet.")])
        {
            Additions = [new("place","lookout","signal desk",here,"Remember the lookout","I recall the path to the lookout.")
                { Route = new("A path leads",new("Climb the path","I reach the lookout."),
                    new("Descend the path","I return to the station."),6) }]
        };
        var side = await ReaderDetours.RecordAsync(station,book,
            (b,s) => Task.FromResult(MenuComposer.Local(b,s)),opening,opening.Title,opening.Passage,"Look outside",false);
        const string owner = "episode-reader";
        var store = new MemoryStore();
        var row = await store.WriteAsync(owner,book,side,null);
        var access = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var model = new Episodes(access);
        var library = new ReaderLibrary(catalog,store,await store.BookOwnerAsync(owner,book.Book.Id),
            new(model),new(model,access),access);
        var ready = await library.SetGenerationAsync(side.State.Id,row.Revision,
            new(GenerationMode.Hybrid,20,50) { Model = "local" });
        Task<ReadingView> Request(ReadingView v, string text) =>
            library.WithSnapshot(v).CustomAsync(v.Id,v.Revision,text,v.SubmissionId);
        Task<ReadingView> Go(ReadingView v,string label) =>
            library.WithSnapshot(v).ChooseAsync(v.Id,v.Revision,v.Choices.Single(c => c.Label == label).Id,v.SubmissionId);
        var first = await Request(ready,"Develop another route through several scenes");
        var reloaded = await library.GetAsync(first.Id);
        Check.That(first.CanRequestChapter && reloaded.CanRequestChapter &&
            reloaded.Choices.All(c => c.Label != Alternative) && model.Calls.SequenceEqual([ready.SubmissionId,ready.SubmissionId]),
            "An unfinished route must be available to continue on request, without speculative calls.");
        await Check.ThrowsAsync<AiCreditsException>(() => library.ChooseAsync(first.Id,first.Revision,
            ReaderDetours.ContinueChapter,first.SubmissionId),"A menu command cannot authorize a chapter request.");
        model.Approve = false;
        await Check.ThrowsAsync<InvalidOperationException>(() => Request(reloaded,ReaderDetours.ChapterRequest),
            "An unreviewed route progression was accepted.");
        var unchanged = await library.GetAsync(first.Id);
        Check.That(unchanged.Revision == first.Revision && unchanged.CanRequestChapter && model.Calls.Count == 4,
            "Declining a proposed episode must keep the previous one available.");
        model.Approve = true;
        var second = await Request(unchanged,ReaderDetours.ChapterRequest);
        var replay = await Request(unchanged,ReaderDetours.ChapterRequest);
        Check.That(second.Revision == replay.Revision && second.Snapshot!.Save.Moments[^1].Detour?.Goal?.Episode == 2 &&
            second.Choices.All(c => c.Label != Alternative) && model.Calls.Count == 6 &&
            model.Calls.TakeLast(2).All(id => id == unchanged.SubmissionId),
            "A continuation must use its own approval once, without satisfying a missing condition.");
        var away = await Go(second,"Climb the path");
        var home = await Go(away,"Descend the path");
        Check.That(away.Choices.All(c => c.Label != Alternative) && home.Minute == second.Minute + 12 &&
            home.Choices.Any(c => c.Label == Alternative) && !home.Snapshot!.Save.State.Facts.Contains("badge"),
            "Only the completed journey and the elapsed story event can reopen the alternative.");
        var hut = await Go(home,Alternative);
        var coast = await Go(hut,"Relay the warning");
        Check.That(coast.Snapshot!.Save.State.Facts.Contains("sent") && !coast.Snapshot.Save.State.Facts.Contains("badge") &&
            model.Calls.Count == 6, "The changed route must reconnect through actual, individually chosen transitions.");
    }
}
