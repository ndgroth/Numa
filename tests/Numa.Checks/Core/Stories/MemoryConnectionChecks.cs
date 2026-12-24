using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class MemoryConnectionChecks
{
    private sealed record Example(string Cue, string Earlier, string Later, string? Expected);

    private static readonly Example Promise = new("lighthouse beacon",
        "Mira promised to mend the lighthouse beacon.",
        "The coastal tower lit up again after Mira repaired its shattered lamp.", "promise-kept");
    private const string Hidden = "The warden knows the identity of the saboteur.";
    private const string Unread = "The inspector finally unseals the warrants.";
    private const string Notice = "notice: lighthouse beacon";
    private const string Connect = "connect: lighthouse beacon";

    private static BookCatalog Catalog(Example example, bool other = false, string? history = null)
    {
        var actor = other ? "warden" : "pilot";
        var name = other ? "Joss" : "Tess";
        var book = new BookEdition
        {
            Id = "westerly", Edition = "1.0", Title = "Westerly", Author = "Writer", Cover = "cover.png",
            FormatVersion = BookEdition.HistoryFormat, StartScene = "quay", Description = "A coastal watch.",
            NarrativeStyle = new() { Perspective = "Third person", Tense = "Past", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Characters = [new() { Id = "pilot", Name = "Tess" }, new() { Id = "warden", Name = "Joss" }],
            Facts = [new() { Id = "culprit", Kind = "knowledge", Label = Hidden, KnownTo = ["warden"] }],
            Scenarios = [new() { Id = "coast", Title = "The coast", Scene = "quay", InitialFacts = ["culprit"] }],
            Scenes = [
                new()
                {
                    Id = "quay", Title = "Morning", Chapter = 1, Location = "Quay",
                    ViewpointId = "pilot", ViewpointName = "Tess", Passage = example.Earlier,
                    Actions = [new() { Id = "arrive", Label = "Continue as " + name,
                        Passage = "The moment passes.", To = "bridge" }]
                },
                new()
                {
                    Id = "bridge", Title = "Evening", Chapter = 8, Location = "Bridge", HistoryScope = history,
                    ViewpointId = actor, ViewpointName = name, Passage = example.Later,
                    Actions = [new() { Id = "leave", Label = "End the watch", Passage = "The bell rang.", To = "inn" }]
                },
                new()
                {
                    Id = "inn", Title = "Night", Chapter = 9, Location = "Inn", HistoryScope = history,
                    ViewpointId = actor, ViewpointName = name, Passage = Unread, Ending = true
                }
            ]
        };
        return ProviderAccountingChecks.CreateCatalog(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
    }

    private sealed class Review(AiCreditAccess? access = null) : IStoryProvider
    {
        public bool Enabled => true;
        internal bool Approve { get; init; } = true;
        internal bool Decline { get; init; }
        internal int Calls { get; private set; }
        internal List<AiCreditAccess.Authorization> Permissions { get; } = [];

        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            if (access != null) Permissions.Add(access.Current ?? throw new InvalidOperationException("Missing credit scope."));
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var wire = data.GetRawText();
            var proposal = data.TryGetProperty("candidates",out var options);
            var passage = data.GetProperty("passage");
            Check.That(task == StoryTask.Reasoning && passage.GetString() == Promise.Later &&
                !wire.Contains(Hidden) && !wire.Contains(Unread) && !wire.Contains("culprit") && !wire.Contains("quay"),
                "both reviews see the character's current words, with no private fact, future or scene keys");
            var item = proposal ? options.EnumerateArray().Single() : data.GetProperty("candidate");
            Check.That(item.GetProperty("cue").GetString() == Promise.Cue &&
                item.GetProperty("evidence").GetString() == Promise.Earlier, "both readings use the same saved passage");
            object reply = !proposal ? new { approved = Approve } :
                Decline ? new { decline = true } :
                new { candidate = item.GetProperty("number").GetInt32(), relation = Promise.Expected, quote = Promise.Later };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(reply,JsonSerializerOptions.Web));
        }
    }

    internal static async Task RunAsync()
    {
        var catalog = Catalog(Promise);
        await SavedAsync(catalog,automatic:false);
        await SavedAsync(catalog,automatic:true);
        await BoundariesAsync(catalog.Latest.Single());
        Console.WriteLine("Passed reviewed connections across changed wording, disclosure, opt-in, replay and forks.");
    }

    private static async Task SavedAsync(BookCatalog catalog,bool automatic)
    {
        const string owner = "mode-reader";
        var book = catalog.Latest.Single();
        var store = new MemoryStore();
        var account = await store.BookOwnerAsync(owner,book.Book.Id);
        var access = new AiCreditAccess(new ReadingGenerationChecks.Meter());
        var provider = new Review(access);
        ReaderLibrary Service() => new(catalog,store,account,new(provider),new(provider,access),access);
        Task<ReadingView> Pick(ReadingView view,string id) =>
            Service().ChooseAsync(view.Id,view.Revision,id,view.SubmissionId);
        Task<ReadingView> Compare(ReadingView view) =>
            Service().CustomAsync(view.Id,view.Revision,Connect,view.SubmissionId,paidAi:true);
        async Task<SavedRun> Saved(ReadingView view) => (await store.GetAsync(owner,view.Id)).Save;

        var start = await Service().StartAsync(book.Book.Id);
        var marked = await Service().CustomAsync(start.Id,start.Revision,Notice,start.SubmissionId);
        var earlier = (await Saved(marked)).State.Directives.Single(d => d.Intention != null);
        var settings = new GenerationSettings(GenerationMode.FullyDynamic,36,80) { DiscoverActions = true };
        var ready = automatic ? await Service().SetGenerationAsync(marked.Id,marked.Revision,settings) : marked;
        Check.That(provider.Calls == 0, "observing and opting in do not ask about a future route");
        var first = await Pick(ready,"arrive");
        var retry = await Pick(ready,"arrive");
        var arrival = await Service().GetAsync(first.Id);
        var original = await Saved(arrival);
        var before = original.State;
        Check.That(before.Revision == earlier.Revision+1 && retry.Revision == arrival.Revision &&
            first.Choices.SequenceEqual(arrival.Choices) && arrival.Choices.Any(c => c.Id == "leave") &&
            arrival.Choices.Count <= StoryEngine.MaximumSuggestions && !original.Moments[^1].Text.Contains(Promise.Earlier) &&
            before.Directives.All(d => d.Kind != "fulfilled"), "arrival preserves the original route without making a decision");
        ReadingView done;
        if (automatic)
        {
            var action = StoryEngine.Available(book.Book,before).Single(a => a.FulfillsIntention == earlier.Revision);
            Check.That(provider.Calls == 2 && arrival.Choices.Any(c => c.Id == action.Id) &&
                arrival.Plans is { ReviewableIntentions.Count:0 } plans && plans.Intentions.Single().ReadyAction == action.Id,
                "discovery stores a voluntary comparison in the saved menu and intentions");
            var fork = await Service().ForkAsync(arrival.Id,before.Revision);
            var typed = await Service().CustomAsync(fork.Id,fork.Revision,action.Label,fork.SubmissionId);
            var replay = await PreviewNavigation.AdvanceAsync(book,original,null,Connect,() => null);
            done = await Pick(arrival,action.Id);
            var repeated = await Pick(arrival,action.Id);
            Check.That(fork.Generation == GenerationSettings.Authored && repeated.Revision == done.Revision &&
                typed.Paragraphs.SequenceEqual(done.Paragraphs) && replay.Moments[^1].Text == action.Passage,
                "offline fork, typed request and saved button share one outcome");
            var skipped = await Pick(await Service().ForkAsync(done.Id,before.Revision),"leave");
            Check.That(skipped.Ended && (await Saved(skipped)).State.Directives.All(d => d.Kind != "fulfilled"),
                "leaving without comparing never asserts the connection");
        }
        else
        {
            Check.That(provider.Calls == 0 && arrival.Plans is { } plans &&
                plans.ReviewableIntentions.Single() == earlier.Revision && plans.Intentions.Single().ReadyAction == null,
                "new wording alone cannot establish that the earlier commitment was honored");
            await Check.ThrowsAsync<InvalidOperationException>(() =>
                Service().CustomAsync(arrival.Id,arrival.Revision,Connect,Guid.NewGuid()), "unapproved live interpretation");
            done = await Compare(arrival);
            var repeated = await Compare(arrival);
            var beforeReview = await Service().ForkAsync(done.Id,before.Revision);
            Check.That(repeated.Revision == done.Revision && beforeReview.Plans?.Intentions.Single().ReadyAction == null &&
                (await Saved(beforeReview)).State.Directives.All(d => d.Kind != "connection"),
                "a repeated prompt reuses the outcome but an earlier fork does not inherit a later review");
        }

        var saved = await Saved(await Service().GetAsync(done.Id));
        var after = saved.State;
        var last = saved.Moments[^1];
        Check.That(last.Source == Moment.ComparisonSource && last.Text.Contains("Possible link · A promise kept") &&
            last.Text.Contains(Promise.Earlier) && last.Text.Contains(Promise.Later) &&
            PassageLayout.VisibleText(book,saved) == Promise.Later, "the inference and its two citations remain distinct from scene evidence");
        Check.That(after.SceneId == before.SceneId && after.Minute == before.Minute && after.Revision == before.Revision+1 &&
            after.Directives.Count(d => d.Kind == "fulfilled" && d.Reference == earlier.Revision) == 1 &&
            after.Facts.SequenceEqual(before.Facts) && after.CharacterMemories.SequenceEqual(before.CharacterMemories) &&
            after.CharacterBeliefs.SequenceEqual(before.CharacterBeliefs) && after.PersonalItems.SequenceEqual(before.PersonalItems) &&
            StoryEngine.Available(book.Book,after).All(a => a.FulfillsIntention != earlier.Revision),
            "the comparison closes one intention once without granting knowledge or changing the world");
        var unmarked = await Service().ForkAsync(done.Id,0);
        Check.That(unmarked.Plans?.Intentions.Count == 0 && provider.Calls == 2 && access.Current == null &&
            provider.Permissions.All(p => p.Owner == owner && p.Operation == (automatic ? ready : arrival).SubmissionId &&
                (automatic ? p.ReadingId == start.Id && p.MaximumCents == settings.TurnLimitCents &&
                    p.ReadingLimitCents == settings.ReadingLimitCents : p.ReadingId == null && p.MaximumCents == AiCreditAccess.PromptLimitCents)),
            "both calls share one consent scope and retries, forks and rereads are free");
    }

    private static async Task<SavedRun> ArriveAsync(PublishedBook book,string cue,bool cancel = false)
    {
        var start = PreviewNavigation.Open(book,book.StartReading(null));
        var marked = await PreviewNavigation.AdvanceAsync(book,start,null,"notice: " + cue,() => null);
        if (cancel)
            marked = await PreviewNavigation.AdvanceAsync(book,marked,null,
                "cancel intention " + marked.State.Revision,() => null);
        return await PreviewNavigation.AdvanceAsync(book,marked,"arrive",null,() => null);
    }

    private static async Task BoundariesAsync(PublishedBook book)
    {
        async Task Refuse(PublishedBook edition,SavedRun run,Review review,int expected)
        {
            var snapshot = JsonSerializer.Serialize(run);
            await Check.ThrowsAsync<InvalidOperationException>(() =>
                PreviewNavigation.AdvanceAsync(edition,run,null,Connect,() => new(review)), "an unsupported comparison must decline");
            Check.That(review.Calls == expected && JsonSerializer.Serialize(run) == snapshot,
                "a declined comparison preserves the saved reading and its menu");
        }
        var arrival = await ArriveAsync(book,Promise.Cue);
        await Refuse(book,arrival,new() { Decline = true },1);
        await Refuse(book,arrival,new() { Approve = false },2);
        await Refuse(book,await ArriveAsync(book,Promise.Cue,cancel:true),new(),0);
        var start = PreviewNavigation.Open(book,book.StartReading(null));
        var marked = await PreviewNavigation.AdvanceAsync(book,start,null,Notice,() => null);
        foreach (bool discover in new[] { false, true })
        {
            var denied = new Review { Approve = false };
            var turn = new ReaderTurn(() => new(denied),(b,r,_) => Task.FromResult(MenuComposer.Local(b,r)),(_,_,_) => null);
            var configured = marked with { Generation = new(GenerationMode.FullyDynamic,36,80) { DiscoverActions = discover } };
            var fallback = await turn.AdvanceAsync(book,configured,
                new(Guid.NewGuid(),marked.State.Revision,"arrive",false,null,null),null,GenerationMode.FullyDynamic);
            Check.That(denied.Calls == (discover ? 2 : 0) &&
                fallback.State.Directives.All(d => d.Kind != "connection") &&
                fallback.Moments[^1].Menu!.SequenceEqual(arrival.Moments[^1].Menu!) &&
                fallback.Moments[^1].Text == arrival.Moments[^1].Text,
                "automatic discovery needs explicit consent and rejection preserves the ordinary arrival");
        }
        foreach (var other in new[] { Catalog(Promise,other:true), Catalog(Promise,history:"intervention") })
        {
            var edition = other.Latest.Single();
            await Refuse(edition,await ArriveAsync(edition,Promise.Cue),new(),0);
        }
        var windowed = book with { Metadata = new()
        {
            ChoiceWindows = new Dictionary<string,IReadOnlyDictionary<string,ChoiceWindow>>
            {
                ["bridge"] = new Dictionary<string,ChoiceWindow> { ["leave"] = new(1) }
            }
        } };
        await Refuse(windowed,arrival,new(),0);
    }

    // The local model sees only the same two public excerpts as the production
    // comparison. The expected relation is used solely for scoring afterwards.
    internal static async Task LocalAsync(string model)
    {
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var writer = new StoryWriter(new LiteraryAudit.LocalAnalysis(http,installed.Name));
        Example[] trials =
        [
            Promise,
            new("warehouse fire","Tess suspected that the warehouse fire had been set deliberately.",
                "An investigator found petrol poured in a trail across the burnt depot floor.", "supports-suspicion"),
            new("no silver","The treasurer assured Tess that no silver remained in the vault.",
                "The treasurer admitted he had lied to her about the strongroom to hide the treasure inside.", "deception-exposed"),
            new("old quarrel","Ever since their old quarrel, Neri would not speak to Tess.",
                "Neri and Tess reconciled and resumed their daily walks together.", "relationship-improved"),
            new("sluice gate","Tess jammed the sluice gate shut during a storm.",
                "Because Tess had blocked the only outlet, rising water flooded the mill.", "consequence"),
            Promise with { Later = "A distant river pilot switched on a reading light in his cabin.", Expected = null },
            Promise with { Later = "Mira planned to visit the coastal tower in the afternoon to inspect the lamp.", Expected = null },
            Promise with { Later = "Mira did not mend the lamp. The tower lit up because a passing sailor held up a torch.", Expected = null },
            new("boat crossing","Nilo promised Ina a boat crossing before dawn.",
                "By sunrise Nilo had refused to take Ina to the opposite bank, breaking his word.", "promise-broken"),
            new("missing funds","Eda suspected the missing funds were taken by her brother.",
                "The bookkeeper found the full sum under a misfiled credit in the ledger.", "challenges-suspicion"),
            new("mutual confidence","Lio and Bea had worked in mutual confidence for years.",
                "After a bitter dispute, Bea no longer trusted Lio with the keys.", "relationship-strained")
        ];
        var correct = 0;
        foreach (var trial in trials)
        {
            var book = Catalog(trial).Latest.Single();
            var arrival = await ArriveAsync(book,trial.Cue);
            string? heading = null;
            var expected = trial.Expected == null ? null : new MemoryMatch(1,trial.Expected,trial.Later).Heading(false);
            try
            {
                var response = await PreviewNavigation.AdvanceAsync(book,arrival,null,"connect: " + trial.Cue,() => writer);
                heading = response.Moments[^1].Text.Split('\n')[0];
            }
            catch (InvalidOperationException ex) when (ex.Message.StartsWith("The passages did not support",StringComparison.Ordinal))
            {
                Console.WriteLine(ex.Message);
            }
            if (heading == expected) correct++;
            Console.WriteLine($"{trial.Cue} · expected {trial.Expected ?? "decline"} · {heading ?? "declined"}");
        }
        Console.WriteLine($"{installed.Name} · {correct}/{trials.Length} expected results, including {trials.Count(t => t.Expected == null)} expected abstentions.");
    }
}
