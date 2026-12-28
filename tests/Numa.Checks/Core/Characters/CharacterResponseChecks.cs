using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CharacterResponseChecks
{
    private static readonly CharacterResponse Bell = new("answer-bell", "ren", "jo",
        new("quay", "ring"), new("office", "inquire"), "Ren says the harbourmaster heard the bell.", 3)
        { Spoken = true };

    private static readonly CharacterResponse Flag = new("answer-flag", "kit", "jo",
        new("quay", "raise"), new("office", "inquire"), "Kit says the red flag means the bar is closed.", 3)
        { Spoken = true };

    private static readonly CharacterResponse Chalk = new("show-ladder", "ren", "jo",
        new("yard", "chalk"), new("wall", "inspect"), "Ren lowers the ladder beside the chalk mark.", 3)
        { Opportunity = new("wall", "climb"), Repair = new("wall", "erase"), ExpiresMinutes = 4 };

    private static readonly CharacterResponse Rope = new("show-rope", "kit", "jo",
        new("yard", "coil"), new("wall", "inspect"), "Kit loops the spare rope round a post.", 2)
        { Opportunity = new("wall", "descend") };

    private static readonly CharacterResponse Crossing = new("invite", "ren", "jo",
        new("slip", "ticket"), new("ferry", "board"), "Ren holds a place on the island launch.", 2)
        { Opportunity = new("ferry", "sail") };

    private static readonly CharacterResponse Duty = new("assign", "kit", "jo",
        new("slip", "badge"), new("ferry", "board"), "Kit leaves the watch keys on the rail.", 2)
        { Opportunity = new("ferry", "watch") };

    private static PublishedBook Edition(bool missed = false, int version = 24, CharacterResponse[]? rules = null,
        bool watching = true, bool crowded = false)
    {
        static StoryAction Act(string id, string label, string? to = null, int minutes = 1) =>
            new() { Id = id, Label = label, Passage = label + ".", To = to, Minutes = minutes };
        Scene At(int chapter, string id, string text, params StoryAction[] actions) => new()
        {
            Id = id, Title = id, Chapter = chapter, Location = "Harbour", Passage = text,
            ViewpointId = "jo", ViewpointName = "Jo", Ending = actions.Length == 0, Actions = [.. actions],
            People = actions.Length == 0 ? [] : [
                new() { Id = "ren", Name = "Ren", ObservesActions = watching, HearsSpeech = true, CanConverse = true },
                new() { Id = "kit", Name = "Kit", ObservesActions = true, HearsSpeech = true, CanConverse = true }],
            World = missed && id == "quay" ? new()
            {
                WitnessSenses = new Dictionary<string, IReadOnlyList<string>> { ["ren"] = ["hearing"] }
            } : null
        };
        var book = new BookEdition
        {
            FormatVersion = version, Id = "boat", Edition = "1.0", Title = "The last boat", Author = "Author",
            Description = "An evening at the harbour.", StartScene = "quay", Cover = "cover.png",
            NarrativeStyle = new() { Perspective = "First person", Tense = "Present", Tone = "Quiet" },
            IncidentalPolicy = new(), Characters = [
                new() { Id = "jo", Name = "Jo" }, new() { Id = "ren", Name = "Ren" }, new() { Id = "kit", Name = "Kit" }],
            Facts = [new() { Id = "warn", Kind = "goal", Label = "Warn the pilot before dusk", KnownTo = ["ren"] }],
            Responses = rules ?? [Bell, Flag, Chalk, Rope, Crossing, Duty],
            Scenes = [
                At(1, "quay", "Ren and Kit stand beside the signal post.",
                    Act("ring", "Pull the bell cord", "office"), Act("raise", "Raise the flag", "office"),
                    Act("pass", "Walk past the post", "office")),
                At(2, "office", "The harbourmaster is out.",
                    Act("inquire", "Ask about the signals"), Act("leave", "Head for the yard", "yard")),
                At(12, "yard", "A plank and a coil of rope lie on the ground.",
                    Act("chalk", "Mark the wall", "wall"), Act("coil", "Coil the rope", "wall"),
                    Act("pass", "Walk past the plank", "wall")),
                At(13, "wall", "The stone is damp.",
                    Act("inspect", "Study the stones"), Act("climb", "Climb the ladder", "slip"),
                    Act("descend", "Descend the rope", "slip"), Act("leave", "Take the stairs", "slip"),
                    Act("erase", "Wipe the mark away"), Act("pause", "Count three minutes", minutes: 3)),
                At(24, "slip", "The bell rings again.",
                    Act("ticket", "Show the ticket", "ferry"), Act("badge", "Pin on the badge", "ferry"),
                    Act("pass", "Walk along the gangway", "ferry")),
                At(25, "ferry", "Ren and Kit are at the rail.",
                    Act("board", "Step aboard"), Act("sail", "Join the launch", "island"),
                    Act("watch", "Stand the night watch", "tower"), Act("leave", "Go home", "shore")),
                At(26, "shore", "Jo goes home alone."), At(26, "tower", "Jo lights the lamp."),
                At(26, "island", "The launch comes ashore at dawn.")]
        };
        if (crowded)
            book.Scenes.Single(s => s.Id == "wall").Actions.InsertRange(0,
                Enumerable.Range(1, 6).Select(i => Act($"path-{i}", $"Take path {i}", "slip")));
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book, JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        return new(package.Book, package.Guide, Convert.ToHexString(package.BookDigest.Span), new Dictionary<string, string>());
    }

    private static T Reload<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value))!;

    internal static async Task RunAsync()
    {
        var edition = Edition();
        var book = edition.Book;
        var opening = edition.StartReading(null);
        Reading Act(Reading state, string action) => StoryEngine.Apply(book, state, action);
        var yard = Act(Act(opening, "pass"), "leave");
        var slip = Act(Act(yard, "pass"), "leave");
        foreach (var reply in new[] { Bell, Flag }) Compare(opening, reply);
        foreach (var reply in new[] { Chalk, Rope }) Compare(yard, reply);
        Compare(slip, Crossing, "island");
        Compare(slip, Duty, "tower");

        void Compare(Reading fork, CharacterResponse rule, string? ending = null)
        {
            var cue = Act(fork, rule.Cause.ActionId);
            var control = Act(fork, "pass");
            Check.That(cue.SceneId == control.SceneId && cue.Minute == control.Minute &&
                cue.Turns[^1].Response?.Witnesses.Contains(rule.ActorId) == true &&
                !cue.Turns[^1].Passage.Contains(rule.Passage) &&
                StoryEngine.Available(book, cue).All(a => a.Id != rule.Opportunity?.ActionId),
                $"the witness to {rule.Id} cannot grant the opportunity before responding");
            var chosen = Reload(Act(Reload(cue), rule.Effect.ActionId));
            var unchanged = Reload(Act(Reload(control), rule.Effect.ActionId));
            var turn = chosen.Turns[^1];
            var ordinary = book.FindScene(control.SceneId)!.Actions.Single(a => a.Id == rule.Effect.ActionId).Passage;
            Check.That(turn.Response is { } trace && trace.ResponseId == rule.Id && trace.CauseRevision == cue.Revision &&
                turn.Passage.Contains(rule.Passage) && unchanged.Turns[^1].Passage == ordinary,
                $"{rule.Id} changes only the earned reaction on the identical later action");
            if (rule.Opportunity is not { } offer) return;
            Check.That(StoryEngine.Available(book, chosen).Any(a => a.Id == offer.ActionId) &&
                StoryEngine.Available(book, unchanged).All(a => a.Id != offer.ActionId),
                $"{rule.Id} changes access in the saved reading");
            Check.Throws<InvalidOperationException>(() => Act(unchanged, offer.ActionId), "the other history rejects a stale offer");
            var result = Reload(Act(chosen, offer.ActionId));
            var fallback = Reload(Act(unchanged, "leave"));
            if (ending != null)
                Check.That(result.SceneId == ending && fallback.SceneId == "shore" && book.FindScene(ending)!.Ending,
                    $"{rule.Id} earns a different reachable ending after reload");
            else Check.That(result.SceneId == fallback.SceneId && result.Turns[^1].Passage != fallback.Turns[^1].Passage,
                $"{rule.Id} changes the route even when both branches reach the slip");
        }

        var marked = Act(yard, "chalk");
        var offered = Act(marked, "inspect");
        var repaired = Reload(Act(offered, "erase"));
        var expired = Reload(Act(offered, "pause"));
        Check.That(expired.Minute - marked.Minute == Chalk.ExpiresMinutes &&
            StoryEngine.Available(book, offered).Any(a => a.Id == "climb"), "the exact deadline leaves the earlier fork intact");
        foreach (var closed in new[] { repaired, expired })
            Check.That(StoryEngine.Available(book, closed).All(a => a.Id != "climb") &&
                !Act(closed, "inspect").Turns[^1].Passage.Contains(Chalk.Passage),
                "a witnessed correction or expired invitation prevents the ladder from returning");

        RankingAndWitnesses();
        KnowledgeAndMotives();
        RepeatedEffect();
        RecheckOffer();
        CompetingObservations();
        await CrowdedMenuAsync();
        await InputParityAsync(edition);
        await JournalAsync();
        Console.WriteLine("Passed six matched histories, response priority, missed cues, repair, expiry and typed/menu parity.");
    }

    private static void RankingAndWitnesses()
    {
        static Turn Ask(PublishedBook book, string cause) => StoryEngine.Apply(book.Book,
            Reload(StoryEngine.Apply(book.Book, book.StartReading(null), cause)), "inquire").Turns[^1];
        var hidden = Edition(missed: true);
        var watched=Flag with {WitnessId="ren"};
        var inCompany=Edition(version:BookEdition.EncounterFormat,rules:[watched]);
        var unseen=Edition(missed:true,version:BookEdition.EncounterFormat,rules:[watched]);
        Check.That(Ask(inCompany,"raise").Response?.ResponseId==Flag.Id && Ask(unseen,"raise").Response==null &&
            Ask(inCompany,"pass").Response==null,"a reaction in company needs both observers at the original cue after reload");
        Check.Throws<BookValidationException>(()=>Edition(rules:[watched]),"an older edition cannot silently ignore the witness");
        var oneAct = Edition(watching: false, rules: [Bell with { NoticesCue = true }, Flag with { ActorId = "ren" }]);
        Check.That(Ask(oneAct, "ring").Response?.ResponseId == Bell.Id && Ask(oneAct, "raise").Response == null,
            "an action-specific sightline cannot make the actor observe every choice");
        Check.That(Ask(Edition(missed: true, rules: [Bell with { NoticesCue = true }]), "ring").Response == null,
            "a cited observation cannot override unavailable sight");
        Check.That(Ask(hidden, "ring").Passage == Ask(hidden, "pass").Passage &&
            Ask(hidden, "raise").Passage.Contains(Flag.Passage), "Kit can witness a signal that Ren misses");
        var weak = Bell with { Id = "a", Strength = 1, Passage = "Ren asks who pulled the cord." };
        var strong = Bell with { Id = "z", Strength = 4 };
        Check.That(Ask(Edition(rules: [weak, strong]), "ring").Response?.ResponseId == "z" &&
            Ask(Edition(rules: [strong, weak with { Strength = 4 }]), "ring").Response?.ResponseId == "a",
            "approved strength precedes the stable response ID");
        var guarded = Edition(rules: [strong, weak with { FavorsTrust = true, Boundary = new("jo", "trust", 4) }]);
        var cue = StoryEngine.Apply(guarded.Book, guarded.StartReading(null), "ring");
        string? Reply(string actor, string subject, int trust)
        {
            var history = cue with
            {
                SocialHistory = [new(cue.Revision, "quay", "ring", actor, subject, "reaction") { Attitude = new(Trust: trust) }]
            };
            return StoryEngine.Apply(guarded.Book, Reload(history), "inquire").Turns[^1].Response?.ResponseId;
        }
        Check.That(Reply("jo", "ren", 4) == strong.Id && Reply("ren", "jo", 3) == strong.Id &&
            Reply("ren", "jo", 4) == weak.Id, "only Ren's trust in Jo reaching the threshold can change the reply");
        Check.Throws<BookValidationException>(() => Edition(version: 23), "earlier editions cannot silently ignore responses");
        Check.Throws<BookValidationException>(() => Edition(rules: [Bell with { Effect = new("office", "unknown") }]),
            "an approval needs an actual action at its effect site");
    }

    private static void KnowledgeAndMotives()
    {
        var warning = Bell with
        {
            Id = "warn-pilot", Strength = 1, Knowledge = new("channel", "blocked"),
            GoalFact = "warn", FavorsTrust = true, Passage = "Ren asks Jo to keep the pilot in port."
        };
        var edition = Edition(rules: [Bell, warning]);
        var cue = StoryEngine.Apply(edition.Book, edition.StartReading(null), "ring");
        string? Reply(Reading state) =>
            StoryEngine.Apply(edition.Book, Reload(state), "inquire").Turns[^1].Response?.ResponseId;
        var report = new CharacterExperience(cue.Revision, cue.Minute, "quay", "ren", "channel",
            "report", "blocked", "A barge is stuck in the channel.");
        var informed = cue with { ExperienceHistory = [report] };
        var urgent = informed with { Facts = ["warn"] };
        Check.That(Reply(informed) == Bell.Id && Reply(urgent) == warning.Id &&
            Reply(urgent with { ExperienceHistory = [report with { ActorId = "kit" }] }) == Bell.Id &&
            Reply(urgent with { ExperienceHistory = [report with { Expires = cue.Minute }] }) == Bell.Id,
            "Ren's goal changes the answer only while Ren has current knowledge of the obstruction");
        Check.Throws<BookValidationException>(() => Edition(rules: [warning with { ActorId = "kit" }]),
            "an approval cannot use a different actor's private goal");

        var duty = new Agreement(cue.Revision, "ren", "jo", "Protect the pilot", null, "accepted")
            { Audience = ["ren", "jo"] };
        string? WithPromise(Agreement promise) => Reply(informed with
        {
            SocialHistory = [new(cue.Revision, "quay", $"agreement-{promise.Origin}", promise.Debtor, promise.Creditor,
                "agreement") { Minute = cue.Minute, Promise = promise, Response = promise.Status }]
        });
        Check.That(WithPromise(duty) == warning.Id && WithPromise(duty with { Status = "offered" }) == Bell.Id &&
            WithPromise(duty with { Debtor = "jo", Creditor = "ren" }) == Bell.Id &&
            WithPromise(duty with { Audience = ["jo"] }) == Bell.Id,
            "only a known, accepted obligation from Ren to Jo can outweigh the usual reply");
    }

    private static void RepeatedEffect()
    {
        var edition = Edition(rules: [Chalk, Rope with { Cause = Chalk.Cause }]);
        Reading Act(Reading state, string action) => StoryEngine.Apply(edition.Book, state, action);
        var yard = Act(Act(edition.StartReading(null), "pass"), "leave");
        var first = Act(Act(yard, "chalk"), "inspect");
        var repeated = Act(Reload(first), "inspect");
        var choices = StoryEngine.Available(edition.Book, repeated);
        Check.That(first.Turns[^1].Response?.ResponseId == Chalk.Id &&
            repeated.Turns[^1].Response?.ResponseId == null && repeated.Turns[^1].Passage == "Study the stones." &&
            choices.Any(a => a.Id == "climb") && choices.All(a => a.Id != "descend"),
            "repeating the inspection keeps the winning offer without unlocking the losing alternative");
    }

    private static void RecheckOffer()
    {
        var edition = Edition(rules: [Chalk with
        {
            ExpiresMinutes = null, Boundary = new("jo", "trust", 2), Knowledge = new("weather", "clear")
        }]);
        Reading Act(Reading state, string action) => StoryEngine.Apply(edition.Book, state, action);
        var yard = Act(Act(edition.StartReading(null), "pass"), "leave");
        var cue = Act(yard, "chalk");
        var clear = new CharacterExperience(cue.Revision, cue.Minute, "wall", "ren", "weather",
            "report", "clear", "The wind has dropped.") { Expires = cue.Minute + 4 };
        var informed = cue with
        {
            ExperienceHistory = [clear],
            SocialHistory = [new(cue.Revision, "yard", "chalk", "ren", "jo", "reaction") { Attitude = new(Trust: 2) }]
        };
        var offered = Reload(Act(informed, "inspect"));
        var distrust = offered with
        {
            SocialHistory = [..offered.SocialHistory, new(offered.Revision, "wall", "inspect", "ren", "jo", "reaction")
                { Attitude = new(Trust: 1) }]
        };
        var corrected = offered with
        {
            ExperienceHistory = [..offered.ExperienceHistory, clear with
                { Revision = offered.Revision, Minute = offered.Minute, State = "storm", Detail = "A squall is coming." }]
        };
        var expired = Act(offered, "pause");
        foreach (var closed in new[] { Reload(distrust), Reload(corrected), Reload(expired) })
        {
            var menu = StoryEngine.Available(edition.Book, closed);
            Check.That(menu.All(a => a.Id != "climb") && menu.Any(a => a.Id == "leave") &&
                closed.Turns.Any(t => t.Passage.Contains(Chalk.Passage)),
                "changed trust, a correction or expired evidence closes the offer without rewriting its history");
            Check.Throws<InvalidOperationException>(() => Act(closed, "climb"), "a stale invitation cannot be submitted");
        }
        Check.That(Act(offered, "climb").SceneId == "slip", "the original branch still accepts the earned invitation");
    }

    private static void CompetingObservations()
    {
        var edition = Edition(rules: [Chalk with { ExpiresMinutes = null }, Rope with { Cause = new("wall", "pause") }]);
        Reading Act(Reading state, string action) => StoryEngine.Apply(edition.Book, state, action);
        var yard = Act(Act(edition.StartReading(null), "pass"), "leave");
        var both = Act(Act(yard, "chalk"), "pause");
        var first = Act(both, "inspect");
        var repeated = Act(Reload(first), "inspect");
        Check.That(first.Turns[^1].Response?.ResponseId == Chalk.Id && repeated.Turns[^1].Response == null &&
            StoryEngine.Available(edition.Book, repeated).All(a => a.Id != "descend"),
            "repeating a question cannot collect an alternative from a different, earlier cue");
        var newer = Act(repeated, "pause");
        var changed = Act(Reload(newer), "inspect");
        var menu = StoryEngine.Available(edition.Book, changed);
        Check.That(changed.Turns[^1].Response is { } answer && answer.ResponseId == Rope.Id &&
            answer.CauseRevision == newer.Revision && menu.Any(a => a.Id == "descend") && menu.All(a => a.Id != "climb"),
            "a newly witnessed cue can change the answer and replace the old offer");
    }

    private static async Task CrowdedMenuAsync()
    {
        var edition = Edition(crowded: true);
        Reading Act(Reading state, string action) => StoryEngine.Apply(edition.Book, state, action);
        var yard = Act(Act(edition.StartReading(null), "pass"), "leave");
        var marked = Act(yard, "chalk");
        var offered = Reload(Act(marked, "inspect"));
        var menu = MenuComposer.Local(edition, offered);
        Check.That(menu.Count == StoryEngine.MaximumSuggestions && menu.DistinctBy(c => c.Id).Count() == menu.Count &&
            menu.Any(c => c.Id == "climb") && menu.Any(c => c.Id.StartsWith("path-", StringComparison.Ordinal)) &&
            MenuComposer.Local(edition, marked).All(c => c.Id != "climb") &&
            MenuComposer.Local(edition, Act(offered, "erase")).All(c => c.Id != "climb"),
            "an earned choice survives a crowded menu with an independent route until it is withdrawn");
        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var (_, menus) = ProviderStub.Services(http, true);
        Check.That((await menus.GenerateAsync(edition, offered, "Study the stones")).SequenceEqual(menu) && stub.Calls == 0,
            "optional menu generation cannot hide an earned opportunity");
    }

    private static async Task JournalAsync()
    {
        var book = Edition().Book;
        book.FindScene("office")!.Actions.Add(new() { Id = "listen", Label = "Listen", Passage = "The clock ticks." });
        var bytes = JsonSerializer.SerializeToUtf8Bytes(book, JsonSerializerOptions.Web);
        var world = """{"entries":[]}"""u8.ToArray();
        var package = StoryPackage.Load(bytes, world);
        var cover = SHA256.HashData([1, 2, 3]);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(package.BookDigest.Span);
        digest.AppendData(package.WorldDigest.Span);
        digest.AppendData("cover.png"u8);
        digest.AppendData(cover);
        var catalog = new BookCatalog();
        catalog.Replace([new(book.Id, book.Edition, bytes, world, "{}"u8.ToArray(),
            Convert.ToHexString(digest.GetHashAndReset()), [], [new(book.Cover, cover)])]);
        var edition = catalog.Current(book.Id);
        const string owner = "response-journal";
        var store = new MemoryStore();
        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var (writer, menu) = ProviderStub.Services(http, false);
        var library = new ReaderLibrary(catalog, store, new TestIdentity(owner), writer, menu);
        var save = PreviewNavigation.Open(edition, edition.StartReading(null));
        foreach (var id in Enumerable.Repeat("listen", 13).Prepend("ring").Append("inquire").Append("leave"))
            save = await PreviewNavigation.AdvanceAsync(edition, save, id, null, () => null);
        var stored = await store.WriteAsync(owner, edition, save, null);
        var view = await library.GetAsync(save.State.Id);
        var page = await library.JournalPageAsync(view.Id, view.Revision, 15, 1);
        Check.That(page.Single().Turn == view.History[15] && page.Single().Turn.EarlierChoiceTurn == 1 &&
            view.History.Count(c => c.EarlierChoiceTurn != null) == 1 && view.History[1].Title == "Pull the bell cord",
            "a delayed reaction links to the original choice across journal pages, without linking the witness alone");
        await using var services = new ServiceCollection().AddLogging().AddSingleton(library).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var journal = await renderer.RenderComponentAsync<ReadingJournal>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ReadingJournal.View)] = view }));
            var html = journal.ToHtmlString();
            Check.That(html.Contains("Revisit the choice that led here (turn 1)") && !html.Contains(Bell.Id) &&
                !html.Contains("Pull the bell cord"), "the journal link reveals only the earlier turn number");
        });

        var reaction = save.Moments[15];
        foreach (var hidden in new[] { reaction with { ReadThrough = 5 }, reaction with { ViewpointId = "kit" } })
        {
            var altered = save with { Moments = [..save.Moments] };
            altered.Moments[15] = hidden;
            stored = await store.WriteAsync(owner, edition, altered, stored.Revision);
            Check.That((await library.JournalPageAsync(view.Id, stored.Revision, 15, 1)).Single().Turn.EarlierChoiceTurn == null,
                "a cut or different viewpoint cannot expose a reaction link");
        }
        var turn = save.State.Turns[14];
        save.State.Turns[14] = turn with { Response = turn.Response! with { CauseRevision = 16 } };
        stored = await store.WriteAsync(owner, edition, save, stored.Revision);
        Check.That((await library.GetAsync(view.Id)).History[15].EarlierChoiceTurn == null && stub.Calls == 0,
            "the journal cannot point to a later choice or contact a provider");
    }

    private static async Task InputParityAsync(PublishedBook edition)
    {
        Task<SavedRun> Choose(SavedRun run, string id, bool typed)
        {
            var action = StoryEngine.Suggest(edition.Book, run.State).Single(a => a.Id == id);
            return PreviewNavigation.AdvanceAsync(edition, run, typed ? null : id, typed ? action.Label : null, () => null);
        }
        var start = PreviewNavigation.Open(edition, edition.StartReading(null));
        var selected = await Choose(Reload(await Choose(start, "ring", false)), "inquire", false);
        var typed = await Choose(Reload(await Choose(start, "ring", true)), "inquire", true);
        Check.That(selected.Moments[^1].Text == typed.Moments[^1].Text && typed.Moments[^1].Text.Contains(Bell.Passage),
            "a typed choice and a prepared choice display the same approved reaction");
        var neutral = await Choose(await Choose(start, "pass", false), "leave", false);
        var atWall = await Choose(neutral, "pass", false);
        await Check.ThrowsAsync<InvalidOperationException>(
            () => PreviewNavigation.AdvanceAsync(edition, atWall, null, "Climb the ladder", () => null),
            "typing an unearned choice cannot bypass the response condition");
    }
}
