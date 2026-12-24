using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PersonalIntentionChecks
{
    private const string Request = "Consider the asymmetry in the loops";
    private const string Evidence = "Three uneven loops form an aurelin braid.";
    private const string Future = "An aurelin braid appears on the margin of the petition.";
    private const string Secret = "The herald drew the petition.";
    private const string Label = "Reconsider the aurelin braid";
    private const string Reflection = "I think back to the short loop of the aurelin braid and my first guess at its meaning.";
    private const string Proposal = $$$"""
        {"accepted":true,"objectChanges":[],"title":"The uneven loops","location":"Weaving room",
         "passage":"My eye keeps coming back to the shortest loop.",
         "choices":[
          {"label":"Keep the difference in mind",
           "outcome":"I decide to remember the short loop of the aurelin braid. Perhaps it is a signature.",
           "intention":{"cue":"aurelin braid","evidence":"{{{Evidence}}}","label":"{{{Label}}}","reflection":"{{{Reflection}}}"}},
          {"label":"Dismiss the difference","outcome":"One uneven loop seems a small matter."}]}
        """;

    private static StoryAction Go(string id, string label, string to) =>
        new() { Id = id, Label = label, To = to, Passage = "The light changes." };

    private static Scene Place(string id, int chapter, string passage, StoryAction[] actions,
        bool other = false, string? history = null) => new()
    {
        Id = id, Chapter = chapter, Title = "Weaving room", Location = "Weaving room",
        ViewpointId = other ? "herald" : "weaver", ViewpointName = other ? "Cris" : "Sol",
        HistoryScope = history, Passage = passage, Actions = [.. actions], Ending = actions.Length == 0
    };

    private static BookEdition Edition() => new()
    {
        Id = "warp", Edition = "1.0", Title = "The short loop", Author = "Writer", Cover = "cover.png",
        FormatVersion = BookEdition.HistoryFormat, StartScene = "loom", Description = "A weaver considers a pattern.",
        NarrativeStyle = new() { Perspective = "First person", Tense = "Present", Tone = "Quiet" },
        IncidentalPolicy = new(),
        Characters = [new() { Id = "weaver", Name = "Sol" }, new() { Id = "herald", Name = "Cris" }],
        Facts = [new() { Id = "author", Kind = "knowledge", Label = Secret, KnownTo = ["herald"] }],
        Scenarios = [new() { Id = "weaving", Title = "A pattern", Scene = "loom", InitialFacts = ["author"] }],
        Scenes = [
            Place("loom", 1, Evidence, [Go("enter", "Enter the gallery", "gallery")]),
            Place("gallery", 2, "A row of aurelin braids hangs above the door.", [
                Go("read", "Read the petition", "desk"), Go("switch", "Follow the herald", "heralds"),
                Go("leave", "Take the side door", "street")]),
            Place("desk", 3, Future, [Go("close", "Close the ledger", "end")]),
            Place("heralds", 3, Future, [Go("shelve", "Shelve the petition", "end")], other: true),
            Place("street", 3, Future, [Go("cross", "Cross the road", "home")], history: "outside"),
            Place("end", 4, "The room falls silent.", []),
            Place("home", 4, "I reach my gate.", [], history: "outside")
        ]
    };

    internal static async Task RunAsync(string? localModel = null)
    {
        var root = Directory.CreateTempSubdirectory("numa-reflection-");
        try
        {
            var book = Edition();
            var assets = root.CreateSubdirectory("assets");
            await File.WriteAllBytesAsync(Path.Combine(assets.FullName, book.Cover), [3, 5, 8]);
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "book.json"),
                JsonSerializer.SerializeToUtf8Bytes(book, JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "world.json"), """{"entries":[]}""");
            var catalog = new BookCatalog(root.FullName);
            var published = catalog.Current(book.Id);
            if (localModel != null)
            {
                await LocalTrialAsync(published,localModel);
                return;
            }
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer, menus) = ProviderStub.Services(http, true);
            await ReviewAsync(published, writer, provider);
            const string owner = "weaver-reader";
            var store = new MemoryStore();
            var identity = await store.BookOwnerAsync(owner, book.Id);
            var reader = new ReaderLibrary(catalog, store, identity, writer, menus);
            var opening = await reader.StartAsync(book.Id);
            var offered = await reader.CustomAsync(opening.Id, opening.Revision, Request, opening.SubmissionId);
            var save = (await store.GetAsync(owner, offered.Id)).Save;
            Check.That(offered.DecisionHints.TryGetValue("detour-0", out var hint) && hint.Warning == "Saves an intention" &&
                save.State.Directives.All(d => d.Intention == null) &&
                save.Moments[^1].Detour?.Choices.First().Intention is { Evidence: Evidence, Label: Label, Reflection: Reflection },
                "the reviewed intention belongs only to its unplayed choice");
            var calls = provider.Calls;
            var (localWriter, localMenus) = ProviderStub.Services(http, false);
            var local = new ReaderLibrary(catalog, store, identity, localWriter, localMenus);
            await PlayAsync(published, local, reader, store, owner, offered);
            await LongPreviewAsync(published, save);
            await NoticeAsync(published,reader,store,owner);
            Check.That(provider.Calls == calls, "the reviewed response needs no further generation");
            Console.WriteLine("Passed reviewed private intentions, later choices, cancellation, reload and forks.");
        }
        finally { root.Delete(true); }
    }

    private static async Task NoticeAsync(PublishedBook book, ReaderLibrary reader, MemoryStore store, string owner)
    {
        var start = await reader.StartAsync(book.Book.Id);
        Check.That(start.Plans?.CanNotice == true, "a complete passage offers phrase tracking");
        Task<ReadingView> Mark(string phrase) =>
            reader.CustomAsync(start.Id,start.Revision,"notice: " + phrase,Guid.NewGuid());
        foreach (var phrase in new[] { "loops form an aure", "Aurelin braid", "petition", "herald", "loop;wait", "an" })
            await Check.ThrowsAsync<InvalidOperationException>(() => Mark(phrase),"a phrase must be whole and present now");
        foreach (var request in new[] { "I want to remember the shape of the aurelin braid for next time.",
            "Je voudrais mémoriser aurelin braid pour plus tard." })
        {
            try
            {
                await reader.CustomAsync(start.Id,start.Revision,request,Guid.NewGuid());
                throw new InvalidOperationException("Saving a phrase requires a choice.");
            }
            catch (ClarificationNeeded question)
            {
                Check.That(question.Options is ["notice: aurelin braid"] &&
                    (await reader.GetAsync(start.Id)).Revision == start.Revision,
                    "future recognition offers a literal phrase without attempting a past recollection or committing a turn");
            }
        }
        var marked = await Mark("aurelin braid");
        var gallery = await reader.ChooseAsync(marked.Id,marked.Revision,"enter",marked.SubmissionId);
        Check.That(gallery.Plans?.Intentions.Single() is { Cue:"aurelin braid", ReadyAction:null },
            "a longer word cannot trigger comparison");
        var desk = await reader.ChooseAsync(gallery.Id,gallery.Revision,"read",gallery.SubmissionId);
        var action = desk.Plans!.Intentions.Single().ReadyAction!;
        await CheckPageAsync(book,(await store.GetAsync(owner,desk.Id)).Save,action);
        var result = await reader.ChooseAsync(desk.Id,desk.Revision,action,desk.SubmissionId);
        var saved = (await store.GetAsync(owner,result.Id)).Save;
        Check.That(result.Plans?.Intentions.Count == 0 && saved.State.Minute == 0 &&
            saved.Moments[^1].Source == Moment.ComparisonSource &&
            saved.Moments[^1].Text == $"Earlier passage · {Evidence}\n\nCurrent passage · {Future}" &&
            PassageLayout.VisibleText(book,saved) == Future,
            "comparison cites exactly the earlier and current passage once and leaves physical evidence alone");
    }

    private static async Task CheckPageAsync(PublishedBook book,SavedRun entry,string action)
    {
        var windowed = book with { Metadata = new()
        {
            ChoiceWindows = new Dictionary<string,IReadOnlyDictionary<string,ChoiceWindow>>
            {
                ["desk"] = new Dictionary<string,ChoiceWindow> { ["close"] = new(1) }
            }
        } };
        var reader = new ReaderTurn(() => null,(b,s,_) => Task.FromResult(MenuComposer.Local(b,s)),(_,_,_) => null);
        var click = new TurnSubmission(Guid.NewGuid(),entry.State.Revision,action,false,null,null);
        var label = entry.Moments[^1].Menu!.Single(c => c.Id == action).Label;
        var count = ChoiceWindow.WordCount(entry.Moments[^1].Text);
        var card = ReaderPlans.For(windowed,entry)!.Intentions.Single();
        Check.That(!ReaderPlans.For(windowed,entry)!.CanNotice && card.ReadyAction == null &&
            ChoicePage.Project(windowed,entry)![action].FirstWord == count,
            "a partial view does not signal a recurrence or permit marking a hidden detail");
        foreach (var request in new[] { null, label, $"carry out {card.Id}", "notice: petition" })
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.AdvanceAsync(windowed,entry,
                request == null ? click : click with { ActionId=null },request,page:new(0,1)),
                "earlier pages cannot access or create a comparison");
        var result = await reader.AdvanceAsync(windowed,entry,click,null,page:new(count-1,count));
        Check.That(result.State.Revision == entry.State.Revision+1 && result.Moments[^1].Source == Moment.ComparisonSource,
            "the last page makes the same action available");
    }

    // Exercise both live decisions on an independent book. The local model
    // receives neither the later passage nor the expected proposal.
    private static async Task LocalTrialAsync(PublishedBook book,string model)
    {
        using var http = LiteraryAudit.LocalClient();
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http,model);
        var writer = new StoryWriter(new LiteraryAudit.LocalAnalysis(http,installed.Name));
        string[] requests =
        [
            "Study the uneven loops so I can recognize the aurelin braid if I see it again.",
            "Weigh whether to memorize the aurelin braid for later recognition or let it pass.",
            "I want to remember the shape of the aurelin braid for next time."
        ];
        var completed = 0;
        var confirmed = 0;
        foreach (var request in requests)
        {
            Console.WriteLine(request);
            try
            {
                if (await TryLocalAsync(book,writer,request)) completed++;
            }
            catch (ClarificationNeeded question) when (question.Options is ["notice: aurelin braid"])
            {
                Console.WriteLine("Confirming the exact phrase offered offline.");
                var start = PreviewNavigation.Open(book,book.StartReading(null));
                var marked = await PreviewNavigation.AdvanceAsync(book,start,null,question.Options.Single(),() => null);
                var requestToCompare = marked.State.Directives.Single().Intention!;
                if (await CompareAsync(book,marked,requestToCompare)) confirmed++;
            }
            catch (UnmatchedAction) { Console.WriteLine("No reviewed encounter."); }
        }
        Console.WriteLine($"{installed.Name} · {requests.Length} requests · chapter 3 responses from reviewed choices {completed}, confirmed phrases {confirmed}.");
    }

    private static async Task<bool> TryLocalAsync(PublishedBook book, StoryWriter writer, string request)
    {
        var start = PreviewNavigation.Open(book,book.StartReading(null));
        var opened = await PreviewNavigation.AdvanceAsync(book,start,null,request,() => writer);
        var choices = opened.Moments[^1].Detour?.Choices;
        var index = choices?.FindIndex(c => c.Intention != null) ?? -1;
        if (index < 0 || choices == null)
        {
            Console.WriteLine($"No reviewed intention. Local choices available: {choices?.Count ?? 0}.");
            return false;
        }
        var intention = choices[index].Intention!;
        Console.WriteLine($"{choices[index].Label} · {intention.Cue} · {intention.Label}");
        var route = await PreviewNavigation.AdvanceAsync(book,opened,$"detour-{index}",null,() => null);
        route = await PreviewNavigation.AdvanceAsync(book,route,null,"return",() => null);
        return await CompareAsync(book,route,intention);
    }

    private static async Task<bool> CompareAsync(PublishedBook book,SavedRun route,PersonalIntention intention)
    {
        foreach (var id in new[] { "enter", "read" })
            route = await PreviewNavigation.AdvanceAsync(book,route,id,null,() => null);
        var response = StoryEngine.Available(book.Book,route.State).SingleOrDefault(a => a.FulfillsIntention != null);
        if (response == null)
        {
            Console.WriteLine("The chosen phrase did not qualify in the later passage.");
            return false;
        }
        var end = await PreviewNavigation.AdvanceAsync(book,route,null,response.Label,() => null);
        Check.That(end.Moments[^1].Text == response.Passage &&
            (intention.Reflection == null ? response.Passage.Contains(Evidence) && response.Passage.Contains(Future) :
                response.Passage == intention.Reflection),"the live comparison must replay offline");
        Console.WriteLine($"Reviewed response in chapter {end.Moments[^1].Chapter} · {end.Moments[^1].Text}");
        return true;
    }

    private static async Task ReviewAsync(PublishedBook book, StoryWriter writer, ProviderStub provider)
    {
        const string ordinary = """{"opening":true,"choices":[true,true]}""";
        const string approved = """{"opening":true,"choices":[true,true],"intention":true}""";
        var proposal = Proposal;
        var verdict = ordinary;
        bool permitted = true;
        provider.Reply = (_, input) =>
        {
            var data = input.GetRawText();
            Check.That(!data.Contains(Future) && !data.Contains(Secret),
                "neither writer nor reviewer learns the later passage or the herald's knowledge");
            if (input.TryGetProperty("context", out var context) && context.ValueKind == JsonValueKind.Object &&
                input.TryGetProperty("choices", out var choices))
            {
                Check.That(context.GetProperty("permitIntention").GetBoolean() == permitted,
                    "the continuity check receives the same limits as the draft");
                if (input.TryGetProperty("comparison",out var comparison) && comparison.ValueKind == JsonValueKind.Object)
                {
                    Check.That(comparison.GetProperty("cue").GetString() == "aurelin braid" &&
                        comparison.GetProperty("evidence").GetString() == Evidence,"the reviewer sees only the earlier quote");
                    return verdict;
                }
                return choices[0].TryGetProperty("intention", out var intent) && intent.ValueKind == JsonValueKind.Object
                    ? verdict : ordinary;
            }
            if (!input.TryGetProperty("permitIntention", out var allow)) return "{}";
            Check.That(allow.GetBoolean() == permitted, "only an eligible custom request can invite an intention");
            return proposal;
        };
        var start = PreviewNavigation.Open(book, book.StartReading(null));
        async Task CheckOmission(SavedRun reading)
        {
            var detour = await writer.ImagineDetourAsync(book, reading, Request);
            Check.That(detour?.Choices.Count == 2 && detour.Choices.All(c => c.Intention == null),
                "an unsupported or unreviewed intention leaves both ordinary choices available");
        }
        await CheckOmission(start);
        verdict = """{"opening":true,"choices":[true,true],"intention":false}""";
        await CheckOmission(start);
        verdict = approved;
        foreach (var invalid in new[]
        {
            Proposal.Replace(Evidence, "The aurelin braid is on the wall."),
            Proposal.Replace(Label, "Reconsider the pattern"),
            Proposal.Replace(Label, "always: Reconsider the aurelin braid"),
            Proposal.Replace(Reflection, "I recall a different pattern."),
            Proposal.Replace(Reflection, "I recall the aurelin braid. " + Secret),
            Proposal.Replace("\"cue\":", "\"add\":[\"author\"],\"cue\":"),
            Proposal.Replace("aurelin braid. Perhaps", "outer thread. Perhaps")
        })
        {
            proposal = invalid;
            await CheckOmission(start);
        }
        proposal = Proposal;
        permitted = false;
        await CheckOmission(await PreviewNavigation.AdvanceAsync(book, start, null, "freedom: guided", () => null));
        permitted = true;
        proposal = """
            {"accepted":true,"objectChanges":[],"additions":[],"title":"The uneven loops","location":"Weaving room",
             "passage":"My eye keeps coming back to the shortest loop.",
             "choices":[{"label":"Memorize the pattern","outcome":"I decide to remember which loop is shortest."},
             {"label":"Look away","outcome":"I let my attention drift."}]}
            """;
        const string recognize = "Consider how to recognize the aurelin braid later";
        foreach (int index in new[] { 0, 3, 1 })
        {
            verdict = $$"""{"opening":true,"choices":[true,true],"additions":[],"compareChoice":{{index}}}""";
            var scene = await writer.ImagineDetourAsync(book,start,recognize);
            Check.That(scene is { Choices.Count:2 } && scene.Choices[1].Intention == null &&
                (index == 1 ? scene.Choices[0].Intention is { Cue:"aurelin braid",Reflection:null } :
                    scene.Choices[0].Intention == null),
                "a valid review number links just that decision to a literal comparison");
        }
        proposal = Proposal;
        verdict = approved;
    }

    private static async Task PlayAsync(PublishedBook book, ReaderLibrary reader, ReaderLibrary live,
        MemoryStore store, string owner, ReadingView offered)
    {
        Task<ReadingView> Pick(ReadingView view, string id) =>
            reader.ChooseAsync(view.Id, view.Revision, id, view.SubmissionId);
        Task<ReadingView> Type(ReadingView view, string request) =>
            reader.CustomAsync(view.Id, view.Revision, request, view.SubmissionId);
        async Task<Reading> State(ReadingView view) => (await store.GetAsync(owner, view.Id)).Save.State;
        bool Eligible(Reading state) => StoryEngine.Available(book.Book, state).Any(a => a.FulfillsIntention != null);

        var chosen = await Pick(offered, "detour-0");
        var pending = await Type(chosen, "return");
        var directive = (await State(pending)).Directives.Single(d => d.Intention != null);
        Check.That(directive.Kind == "reflection" && directive.Text == Label && directive.Revision == chosen.Revision &&
            pending.Plans?.Intentions.Single() is { ReadyAction: null, Order: false, Cue: "aurelin braid" } &&
            !Eligible(await State(pending)),
            "only selecting the local decision creates a private intention, dormant at its origin");
        var gallery = await Pick(pending, "enter");
        var near = await State(gallery);
        Check.That(!Eligible(near) && !Eligible(StoryEngine.Apply(book.Book, near, "switch")) &&
            !Eligible(StoryEngine.Apply(book.Book, near, "leave")),
            "a word fragment, a different viewpoint and a different history cannot unlock the response");
        await Check.ThrowsAsync<InvalidOperationException>(() => Type(gallery, "carry out " + directive.Revision),
            "an intention cannot skip the evidence check");
        await Check.ThrowsAsync<InvalidOperationException>(() => Type(gallery, Label),
            "typing the label cannot make the opportunity arrive early");
        var ready = await reader.GetAsync((await Pick(gallery, "read")).Id);
        var before = await State(ready);
        var action = StoryEngine.Available(book.Book, before).Single(a => a.FulfillsIntention == directive.Revision);
        Check.That(action.Label == Label && ready.Plans is { NextOrderId: null } plans &&
            plans.Intentions.Single().ReadyAction == action.Id && ready.Choices.Count <= 4 && ready.Choices.Any(c => c.Id == action.Id) &&
            ready.Choices.Any(c => c.Id == "close") && !ready.Paragraphs.Contains(Reflection),
            "an exact recurrence offers a voluntary response beside a way forward, without performing it");
        var done = await Pick(ready, action.Id);
        var replay = await Pick(ready, action.Id);
        var saved = (await store.GetAsync(owner, done.Id)).Save;
        var after = saved.State;
        Check.That(replay.Revision == done.Revision && done.Paragraphs.Contains(Reflection) &&
            after.Directives.Count(d => d.Kind == "fulfilled" && d.Reference == directive.Revision) == 1 &&
            after.SceneId == before.SceneId && after.Facts.SequenceEqual(before.Facts) &&
            after.PersonalItems.SequenceEqual(before.PersonalItems) && !Eligible(after),
            "the saved reflection resolves once and grants neither possessions nor knowledge");
        Check.That(PassageLayout.VisibleText(book, saved) == Future &&
            saved.Moments[^1] is { Source: Moment.ReflectionSource, Text: Reflection },
            "a saved reflection remains in the journal and the current scene supplies the physical evidence");
        await Check.ThrowsAsync<InvalidOperationException>(() => Pick(done, action.Id), "a stale choice cannot repeat a reflection");

        var fork = await reader.ForkAsync(done.Id, ready.Revision);
        var typed = await live.CustomAsync(fork.Id, fork.Revision, Label, fork.SubmissionId);
        var carried = await Type(await reader.ForkAsync(done.Id, ready.Revision), "carry out " + directive.Revision);
        Check.That(typed.Paragraphs.SequenceEqual(done.Paragraphs) && carried.Paragraphs.SequenceEqual(done.Paragraphs) &&
            (await State(typed)).Turns[^1].ActionId == action.Id && !Eligible(await State(carried)),
            "earlier forks restore the reviewed action with matching typed, menu and intention results");
        var cancelled = await Type(await reader.ForkAsync(done.Id, gallery.Revision), "cancel intention " + directive.Revision);
        var edit = await reader.ForkAsync(done.Id, gallery.Revision);
        var memory = edit.CorrectionTargets.Single(t => t.Current.Contains("short loop"));
        var corrected = await Type(edit, $"correct:{memory.Key}=I took no particular notice of the loops.");
        var dismissed = await Pick(await reader.ForkAsync(done.Id, offered.Revision), "detour-1");
        var skipped = await Pick(await Type(dismissed, "return"), "enter");
        foreach (var path in new[] { cancelled, corrected, skipped })
        {
            var unearned = await Pick(path, "read");
            Check.That(unearned.Plans?.Intentions.Count == 0 && !Eligible(await State(unearned)),
                "cancellation, correction or the other choice keeps the same words from unlocking a response");
        }
        var ending = await Pick(await reader.ForkAsync(done.Id, ready.Revision), "close");
        Check.That(ending.Ended && !(await State(ending)).Directives.Any(d => d.Kind == "fulfilled"),
            "declining the later opportunity leaves the ordinary ending intact");
    }

    private static async Task LongPreviewAsync(PublishedBook book, SavedRun offered)
    {
        var preview = await PreviewNavigation.AdvanceAsync(book, offered, "detour-0", null, () => null);
        preview = await PreviewNavigation.AdvanceAsync(book, preview, null, "return", () => null);
        preview = await PreviewNavigation.AdvanceAsync(book, preview, "enter", null, () => null);
        for (var turn = 0; turn < 52; turn++)
            preview = await PreviewNavigation.AdvanceAsync(book, preview, null, "stay silent", () => null);
        preview = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(preview))!;
        preview = await PreviewNavigation.AdvanceAsync(book, preview, "read", null, () => null);
        Check.That(preview.Moments.Count < preview.State.Revision && preview.Moments[^1].Menu!.Any(c => c.Label == Label),
            "Studio retains the decision after the side scene leaves the recent preview");
        var result = await PreviewNavigation.AdvanceAsync(book, preview, null, Label, () => null);
        Check.That(result.State.Turns[^1].Passage == Reflection,
            "a compacted Studio preview resolves the same response offline");
    }
}
