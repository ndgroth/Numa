using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RouteComparisonChecks
{
    internal static async Task RunAsync(PublishedBook edition)
    {
        await ObservationAndCallbackAsync();
        if (edition.Book.Id != Program.NikaId) return;
        const string max = "cast-9baf3a40312f";
        if (edition.Book.FindScene($"role.{max}.89") is { } signature &&
            signature.Actions.Any(a => a.Id == "max-copy-signature"))
        {
            var late = await MatchedHistory.SearchRouteAsync(edition, max, "max-copy-signature", "max-match-dates",
                default, chapter: signature.Chapter);
            Check.That(late.Comparison is { Result.Reloaded: true, Result.VerifiedChoices.Count: 2 } trial &&
                trial.Chapter == signature.Chapter &&
                trial.Options.Count is >= 2 and <= StoryEngine.MaximumSuggestions &&
                trial.Result.VerifiedChoices.All(c => trial.Result.Steps[c.Step].Chapter == edition.TotalChapters && c.Offered) &&
                trial.Result.VerifiedChoices.Any(c => c is { ActionId: "max-sign-witness", Branch: "control" }) &&
                trial.Result.VerifiedChoices.Any(c => c is { ActionId: "max-add-third-date", Branch: "alternative" }),
                "Studio reaches Max's signature decision and verifies both earned choices in the final chapter after reload");
        }
        const string counter = "cast-f0ec6441a2c6", karla = "cast-95cd6976f02a";
        if (edition.Book.FindScene($"role.{counter}.1")?.Actions.Any(a => a.Id == $"role.{counter}.1.explored.action") == true)
        {
            var sequential = await MatchedHistory.SearchRouteAsync(edition, counter, null, null, default);
            Check.That(sequential is { TriedObservation: true, Comparison: null },
                "the chapter 24 counter is checked after listening and two sequential observations do not make a pair");
        }
        if (edition.Book.FindScene("map-ground-25.salem-university") != null)
        {
            var detour = await MatchedHistory.TryRouteAsync(edition, karla, null, null, default);
            Check.That(detour is { Chapter: 48, ReturnedFromDetour: true, Result.Reloaded: true } &&
                detour.Options.All(o => o.Id.StartsWith("map-ground-25.salem-university.", StringComparison.Ordinal)) &&
                detour.Result.Steps.Any(step => step.Chapter == 63),
                "Karla can take the optional trip, compare two displayed university choices and return to chapter 63");
        }
        if (edition.Book.FindScene("view-adriana-keane-78") is { } letter &&
            letter.Actions.Any(a => a.Id == "keane17-letter"))
        {
            var search = await MatchedHistory.SearchRouteAsync(edition, "adriana-keane", "keane17-print",
                "view-adriana-keane-45-a", default, chapter: 45);
            Check.That(search.Comparison is { Chapter: 45, Result.Reloaded: true,
                Result.Opportunity: { ActionId: "keane17-compare", Applied: true, Rejected: true },
                Result.LaterOpportunity: { ActionId: "keane17-letter", Branch: "control", Step: > MatchedHistory.ComparisonDepth,
                    Applied: true, Rejected: true } later } trial && trial.Result.Steps[later.Step].Chapter == letter.Chapter,
                "Keane's choice in chapter 45 enables both the comparison and the later letter encounter");
        }
    }

    private static async Task ObservationAndCallbackAsync()
    {
        const int distance = MatchedHistory.ComparisonDepth + 3;
        var book = new BookEdition
        {
            Id = "ferry", Edition = "1.0", FormatVersion = 12, Title = "The crossing", Author = "Fixture",
            Description = "A journey upriver.", Cover = "cover.png", StartScene = "office",
            NarrativeStyle = new() { Perspective = "Third person", Tense = "Past", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Facts = [
                new() { Id = "heard", Kind = "knowledge", Label = "The clerk called twice.", ReaderVisible = true },
                new() { Id = "signed", Kind = "event", Label = "I signed for the parcel.", ReaderVisible = true },
                new() { Id = "registered", Kind = "knowledge", Label = "Private register note", ReaderVisible = false },
                new() { Id = "stamped", Kind = "event", Label = "Private stamp number", ReaderVisible = false }
            ],
            Scenes = [
                new()
                {
                    Id = "office", Title = "Ticket office", Location = "Office", Chapter = 1,
                    Passage = "The clerk leans towards the grille.",
                    Actions = [
                        new() { Id = "listen", Label = "Listen to the clerk", Passage = "She calls twice.",
                            Add = ["heard"], Forbids = ["heard"] },
                        new() { Id = "sign", Label = "Sign the book", Passage = "The nib scratches.", Topic = "post",
                            Requires = ["heard"], Add = ["registered", "signed"], To = "bank-0" },
                        new() { Id = "decline", Label = "Pass the pen back", Passage = "She takes it.",
                            Requires = ["heard"], To = "bank-0" },
                        new() { Id = "role.skip", Label = "Continue reading", Passage = "The ferry sails.", To = "bank-0" }
                    ]
                }
            ]
        };
        for (int i = 0; i <= distance; i++)
        {
            var bank = new Scene
            {
                Id = $"bank-{i}", Title = $"Landing {i}", Location = "River", Chapter = i + 2,
                Passage = "The boat draws close to the bank.",
                Actions = [new() { Id = $"pass-{i}", Label = "Stay on board", Passage = "The bow swings out.",
                    To = i == distance ? "quay" : $"bank-{i + 1}" }]
            };
            if (i == distance)
                bank.Actions.Add(new() { Id = "collect", Label = "Collect the parcel", Passage = "The clerk hands it over.",
                    Requires = ["registered"], To = "quay" });
            book.Scenes.Add(bank);
        }
        book.Scenes.Add(new() { Id = "quay", Title = "Arrival", Chapter = distance + 3,
            Location = "Quay", Passage = "The ferry docks.", Ending = true });
        var edition = new PublishedBook(book, new(), "ferry", new Dictionary<string, string>());
        var comparison = await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default);
        Check.That(comparison is { AfterObservation: true, Result.Reloaded: true, Result.Opportunity:
                { ActionId: "collect", Branch: "control", Step: distance, Applied: true, Rejected: true } } &&
            comparison.Options.Count == 2 && comparison.Result.Steps[^1].Chapter == distance + 2 &&
            !JsonSerializer.Serialize(comparison.Result).Contains("Private register note", StringComparison.Ordinal),
            "a shared observation unlocks both alternatives and the private condition is tested only at the later landing");
        await CheckFollowupAsync(edition);
        var saved = await MatchedHistory.ReplayAsync(edition,null,["listen"],default);
        var moment = saved.Moments[^1];
        var cards = moment.Menu!.ToList();
        cards[0] = cards[0] with { ReplyRecipientId="clerk", ReplyAgreementOrigin=1, Destination=new(2,false) };
        saved.Moments[^1] = moment with { Menu=cards };
        Check.That(MatchedHistory.SameAfterReload(saved) && moment.HasSameSavedMenu(saved.Moments[^1]) &&
            !moment.HasSameSavedMenu(moment with { Menu=[..cards.AsEnumerable().Reverse()] }) &&
            !moment.HasSameSavedMenu(moment with { Menu=[cards[0] with { Label="Different label" },..cards.Skip(1)] }),
            "The saved menu preserves ordered choices while the reader recomputes navigation and reply recipients.");
        var landing = book.Scenes[^2];
        landing.Actions.Add(new() { Id = "pay", Label = "Pay the clerk", Passage = "The clerk counts out change.",
            Forbids = ["registered"], To = "quay" });
        var both = await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default);
        Check.That(both?.Result.VerifiedChoices is [
                { ActionId: "pay", Branch: "alternative", Offered: true, Applied: true, Rejected: true },
                { ActionId: "collect", Branch: "control", Offered: true, Applied: true, Rejected: true }] &&
            both.Result.LaterOpportunity == null && both.Result.VerifiedChoices.All(c => c.OutcomeRestored) &&
            both.Result.StopReason.Contains("later encounter"),
            "each side earns a different menu choice at the same landing");
        book.Scenes[2].Actions.Add(new() { Id = "show-ticket", Label = "Show the ticket", Passage = "The clerk nods.",
            Requires = ["registered"], To = "bank-2" });
        book.Scenes[4].Actions.Add(new() { Id = "borrow-pen", Label = "Borrow the pen", Passage = "The pen is dry.",
            Forbids = ["registered"], To = "bank-4" });
        var chain = await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default);
        Check.That(chain?.Result.VerifiedChoices is [
                { ActionId: "show-ticket", Step: 1 }, { ActionId: "borrow-pen", Step: 3 },
                { ActionId: "pay", Step: distance }, { ActionId: "collect", Step: distance }] &&
            chain.Result.FirstLaterDifference?.Step == 1 && chain.Result.LaterOpportunity?.Step == 3 &&
            chain.Result.UnverifiedAttempts == 0 && chain.Result.VerifiedChoices.All(c => c.Verified),
            "two early encounters can change opposite branches and still leave room to check the distant landing");
        book.Scenes[2].Actions.RemoveAt(1);
        book.Scenes[4].Actions.RemoveAt(1);
        foreach (var item in new[] { "cash box", "flag", "lantern", "rope" })
            landing.Actions.Add(new() { Id = "check-" + item.Replace(' ', '-'), Label = $"Check the {item}",
                Passage = "The spray has reached it.", Requires = ["heard"], To = "quay" });
        var crowded = await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default);
        Check.That(crowded?.Result.VerifiedChoices.Any(c => c is { ActionId: "pay", Offered: false }) == true,
            "a working typed alternative outside the four suggestions is not reported as a displayed button");
        landing.Actions.Add(new() { Id = landing.Id + ".explored.action", Label = "Ask for a receipt",
            Passage = "The clerk tears off the slip.", Forbids = ["registered"], To = "quay" });
        var preferred = await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default);
        Check.That(preferred?.Result.VerifiedChoices.Any(c => c is
                { Label: "Ask for a receipt", Branch: "alternative", Offered: true, OutcomeRestored: true }) == true &&
            preferred.Result.VerifiedChoices.All(c => c.ActionId != "pay"),
            "a displayed choice takes precedence over a competing typed action on the same side");
        landing.Actions.RemoveRange(1, landing.Actions.Count - 1);
        landing.Arrivals.Add(new() { Requires = ["signed"], Passage = "The clerk waves from the landing." });
        var arrival = await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default);
        Check.That(arrival?.Result.FirstVisible is { Step: distance, Differences: ["wording"] } &&
            arrival.Result.VerifiedChoices.Count == 0 &&
            !JsonSerializer.Serialize(arrival.Result).Contains("clerk", StringComparison.OrdinalIgnoreCase),
            "the delayed arrival changes the visible text without inventing a choice or exporting its wording");
        landing.Arrivals.Clear();
        var ordinary = await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default);
        Check.That(ordinary?.Result.Steps.Count == MatchedHistory.ComparisonDepth + 1 &&
            ordinary.Result.StopReason.Contains("step limit"),
            "an ordinary continuation without a later callback keeps the eight-step budget");
        var bank0 = book.Scenes[1];
        bank0.Actions.Add(new() { Id = "inspect-bag", Label = "Check the mailbag", Passage = "It is shut.",
            Topic = "post", To = "bank-1" });
        var reranked = await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default);
        Check.That(reranked?.Result.FirstVisible is { Step: 0, SuggestionsChanged: true, Differences: ["suggestions"] } &&
            reranked.Result.VerifiedChoices.Count == 0 &&
            !JsonSerializer.Serialize(reranked.Result).Contains("mailbag", StringComparison.OrdinalIgnoreCase),
            "changed suggestion order is visible without inventing access or exporting the menu");
        bank0.Actions.Clear();
        bank0.Actions.Add(new() { Id = "board-paid", Label = "Present the receipt", Passage = "The clerk checks the fee.",
            Requires = ["registered"], To = "bank-1" });
        bank0.Actions.Add(new() { Id = "board-free", Label = "Show the pass", Passage = "The clerk waves me through.",
            Forbids = ["registered"], To = "bank-1" });
        var stalled = await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default);
        Check.That(stalled?.Result.StopReason.Contains("no shared onward action") == true,
            "two valid ways forward can still lack a shared action");
        bank0.Actions.Add(new() { Id = "finish", Label = "Disembark", Passage = "The boat ties up.", To = "quay" });
        var ending = await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default);
        Check.That(ending?.Result.StopReason.Contains("ending") == true && ending.Result.Steps.Count == 2,
            "reaching the route's actual ending is distinct from exhausting a search");
        book.Scenarios.Add(new() { Id = "quiet", Title = "Closed", Scene = "booth" });
        book.Scenarios.Add(new() { Id = "evening-shift", Title = "Evening shift", Scene = "booth", InitialFacts = ["heard"] });
        book.Scenes.Add(new()
        {
            Id = "booth", ViewpointId = "clerk", ViewpointName = "Clerk", Chapter = 4,
            Location = "Pier", Title = "Last crossing", Passage = "The gate is still open.",
            Actions = [
                new() { Id = "ring", Label = "Ring the bell", Passage = "The bell sounds.", To = "quay" },
                new() { Id = "wave", Label = "Wave the boat in", Passage = "A hand rises.", Requires = ["heard"], To = "quay" }
            ]
        });
        book.Validate();
        var shift = await MatchedHistory.TryRouteAsync(edition, "clerk", "ring", "wave", default);
        Check.That(shift is { Role: "clerk", Chapter: 4, Result.Reloaded: true } &&
            shift.Options.Select(c => c.Id).SequenceEqual(["wave","ring"]),
            "a second opening grants a choice and the displayed menu order takes precedence over file order");
        var single = await MatchedHistory.TryRouteAsync(edition, "clerk", null, "wave", default);
        Check.That(single is { First.Id: "ring", Second.Id: "wave" }, "one specified option gets a distinct counterpart");
        book.Scenarios.Insert(0,new() { Id = "morning", Title = "Morning", Scene = "shed" });
        book.Scenes.Add(new()
        {
            Id = "shed", ViewpointId = "clerk", ViewpointName = "Clerk", Chapter = 3,
            Location = "Pier", Title = "First crossing", Passage = "The gate is closed.",
            Actions = [
                new() { Id = "check", Label = "Check the roster", Passage = "The clerk calls.", Add = ["heard"], To = "booth" },
                new() { Id = "walk", Label = "Walk to the booth", Passage = "The clerk calls.", Add = ["heard"], To = "booth" }
            ]
        });
        book.Validate();
        var later = await MatchedHistory.TryRouteAsync(edition, "clerk", "wave", null, default);
        Check.That(later is { Chapter: 4, First.Id: "wave", Second.Id: "ring", Opening: "Morning", ApproachSteps: 1 },
            "a request can pass an earlier decision to reach the specified pair");
        var direct = await MatchedHistory.SearchRouteAsync(edition, "clerk", null, null, default, chapter: 4);
        Check.That(direct.Comparison is { Opening: "Evening shift", ApproachSteps: 0 },
            "a chapter filter prefers a matching opening and reports how it reached the decision");
        for (int i = 0; i < 8; i++)
            book.Scenarios.Insert(0,new() { Id = $"closed-{i}", Title = $"Closed shift {i}", Scene = "booth" });
        book.Validate();
        var bounded = await MatchedHistory.SearchRouteAsync(edition, "clerk", null, null, default);
        Check.That(bounded is { Comparison: null, Limited: true }, "a capped search does not claim the route lacks choices");
        var failed = new MatchedOpportunity(0,"probe","control",true,true);
        Check.That(!failed.Verified && !(failed with { OutcomeRestored=true, Rejected=false }).Verified,
            "both rejection on the other route and outcome restoration are required for verification");
    }

    private static async Task CheckFollowupAsync(PublishedBook edition)
    {
        var book = edition.Book;
        var first = edition.Scene("bank-1");
        var later = edition.Scene("bank-3");
        var stamp = new StoryAction { Id = "mark", Label = "Stamp the receipt", Passage = "The ink dries.",
            Requires = ["registered"], Add = ["stamped"], Forbids = ["stamped"] };
        var present = new StoryAction { Id = "redeem", Label = "Redeem the voucher", Passage = "The clerk accepts it.",
            Requires = ["stamped"], To = "quay" };
        first.Actions.Add(stamp);
        later.Actions.Add(present);
        book.Validate();
        async Task<RouteComparison> Compare() =>
            await MatchedHistory.TryRouteAsync(edition, "protagonist", "sign", "decline", default)
                ?? throw new InvalidOperationException("The ticket decision was unreachable.");
        static MatchedFollowup? Followup(RouteComparison comparison) =>
            comparison.Result.VerifiedChoices.Single(c => c.ActionId == "mark").Followup;

        var trial = await Compare();
        Check.That(Followup(trial) is { SharedSteps: 2, Chapter: 5, Label: "Redeem the voucher", Offered: true } &&
            trial.Result.VerifiedChoices.All(c => c.ActionId != "redeem") &&
            trial.Result.VerifiedChoices.Any(c => c.ActionId == "collect") && trial.Result.Reloaded,
            "a local choice earns a later action after two shared moves while the main comparison keeps its own route");
        var bytes = RouteEvidence.Write(book.Id, book.Title, book.Edition, trial);
        var export = System.Text.Encoding.UTF8.GetString(bytes);
        using var stream = new MemoryStream(bytes);
        var replay = await RouteEvidence.ReplayAsync(edition, stream, default);
        Check.That(replay.Passed && replay.VerifiedChoices == trial.Result.VerifiedChoices.Count &&
            !export.Contains("Redeem the voucher") && !export.Contains("Private stamp number") &&
            !JsonSerializer.Serialize(trial.Result).Contains("Redeem the voucher"),
            "the additional fork stays in the interactive review and the original evidence still replays");

        later.Actions.Remove(present);
        var distant = edition.Scene($"bank-{MatchedHistory.ComparisonDepth + 2}");
        distant.Actions.Add(present);
        Check.That(Followup(await Compare()) == null, "the additional fork stops at its own step limit");
        distant.Actions.Remove(present);
        later.Actions.Add(present);
        later.Actions[0].Aliases.Add(present.Label);
        Check.That(Followup(await Compare()) == null, "a command with another meaning on the skipped route is ambiguous");
        later.Actions[0].Aliases.Clear();

        var onward = first.Actions[0];
        onward.Add.Add("stamped");
        Check.That(Followup(await Compare()) == null, "taking the same onward action can give both copies the prerequisite");
        onward.Add.Clear();
        onward.Forbids.Add("stamped");
        first.Actions.Add(new() { Id = "leave", Label = "Leave with the receipt", Passage = "The boat moves off.",
            Requires = ["stamped"], To = "bank-2" });
        Check.That(Followup(await Compare()) == null, "different moves to the same site cannot establish a matched consequence");
        first.Actions.RemoveAt(first.Actions.Count - 1);
        onward.Forbids.Clear();
        present.Requires.Clear();
        present.Requires.Add("registered");
        Check.That(Followup(await Compare()) == null, "two independent benefits of signing do not imply a chain");
        present.Requires.Clear();
        present.Forbids.Add("registered");
        stamp.Add.Clear();
        stamp.Remove.Add("registered");
        Check.That(Followup(await Compare()) is { Chapter: 5, Label: "Redeem the voucher" },
            "removing a blocker can earn a response even when the other original reading already had access");
        first.Actions.Remove(stamp);
        later.Actions.Remove(present);
        book.Validate();
    }
}
