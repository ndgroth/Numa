using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class AutonomousHandoffChecks
{
    private const string Request = "Please put my blue parcel on the van.";
    private const string Dispatch = "The driver has room for one more parcel.";
    private const string Loft = "The shift bell hangs above the sorting table.";
    private const string Blue = "The driver's carbon copy lists the blue parcel.";
    private const string Linen = "The driver's carbon copy lists the spare linen.";

    private static BookEdition Edition(int shiftEnds = 6)
    {
        static StoryEventRule Decision(string id, string action, string purpose) =>
            new(id, new("loft", "send"), "ren", "dispatch", purpose)
            {
                Delay = 3, PlanId = "mail", Evidence = Dispatch,
                Initiative = new(3) { MessageId = "pickup", ResponseId = action, GraceMinutes = 2 }
            };
        static StoryEventRule Load(string id, string actor, int priority, string proof) =>
            new(id, null, actor, "dispatch", "Fill the last space on the van.")
            {
                OnEntry = ["loft"], AtMinute = 9, Contest = new("van", priority), Evidence = Dispatch,
                ActorKnows = actor == "ren" ? ["tagged"] : [], Add = [id], Witnesses = ["driver"], Topic = "the van",
                Discoveries = [new("dispatch", proof), new("counter", proof)]
            };
        return new()
        {
            FormatVersion = 25, Id = "handoff", Edition = "1.0", Title = "The last space",
            Description = "A shift at the depot.", StartScene = "depot", Author = "Author", Cover = "cover.png",
            NarrativeStyle = new() { Perspective = "First person", Tense = "Present", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Characters = [new() { Id = "protagonist", Name = "Jo" }, new() { Id = "ren", Name = "Ren" },
                new() { Id = "kit", Name = "Kit" }, new() { Id = "driver", Name = "Lee" }],
            Facts = [
                new() { Id = "settled", Kind = "event", Label = "The matter of the key is settled." },
                new() { Id = "tagged", Kind = "event", Label = "Ren tagged the parcel.", KnownTo = ["ren"] },
                new() { Id = "blue", Kind = "condition", Fixture = "manifest", Label = "Blue parcel loaded" },
                new() { Id = "linen", Kind = "condition", Fixture = "manifest", Label = "Spare linen loaded" }],
            Observations = [new("blue", "load", Blue), new("linen", "load", Linen)],
            Calendar = new()
            {
                Schedules = [new("ren", [new(2, shiftEnds - 2, "dispatch", "work", Dispatch)])],
                Routines = [new("bell", "loft", 12, 0, "The shift bell rings.", Loft, "hearing", Interrupt: true)]
            },
            EventRules = [
                Decision("consider", "read", "Find out what Jo needs."),
                Decision("decline", "ignore", "Finish the shift without another errand."),
                new("prepare", null, "ren", "dispatch", "Tag the parcel for the driver.")
                    { AfterEvent = "consider", Delay = 2, Add = ["tagged"] },
                // Queue the lower priority first so declaration order cannot win the space.
                Load("linen", "kit", 1, Linen), Load("blue", "ren", 2, Blue)],
            Scenes = [
                new()
                {
                    Id = "depot", PlaceId = "bay", Title = "The key", Location = "Loading bay", ViewpointName = "Jo",
                    Passage = "I promised Ren the spare key before the shift.",
                    People = [new() { Id = "ren", Name = "Ren", ObservesActions = true }],
                    World = new() { Social = new() { Experiences = [
                        new("keep", "ren", "Jo kept the promise.") { Trust = 1 },
                        new("break", "ren", "Jo broke the promise.") { Trust = -1 }] } },
                    Actions = [
                        new() { Id = "keep", Label = "Return the key", Passage = "I put the key in Ren's palm.",
                            WitnessSummary = "Jo returns the key.", Add = ["settled"], Forbids = ["settled"] },
                        new() { Id = "break", Label = "Pocket the key", Passage = "I pocket the key in front of Ren.",
                            WitnessSummary = "Jo pockets the key.", Add = ["settled"], Forbids = ["settled"] },
                        new() { Id = "up", Label = "Climb to the loft", Passage = "I take the stairs.", To = "loft", Minutes = 1 }]
                },
                new()
                {
                    Id = "loft", PlaceId = "upstairs", Title = "Sorting", Location = "Loft", ViewpointName = "Jo",
                    Passage = Loft, World = new() { Routes = [new("return", 2)] },
                    Actions = [
                        new() { Id = "send", Label = "Text Ren", Passage = Request, Minutes = 1,
                            Message = new("pickup", "send", Request)
                                { RecipientId = "ren", Channel = "text", Topic = "pickup", Text = Request, Delay = 1 } },
                        new() { Id = "sort", Label = "Sort the mail", Passage = "I count the letters.", Minutes = 1 },
                        new() { Id = "return", Label = "Check the manifest", Passage = "I go downstairs.", To = "counter" },
                        new() { Id = "switch-role-ren", Label = "Ren", Passage = "At the loading bay.", To = "dispatch" },
                        new() { Id = "switch-role-driver", Label = "Lee", Passage = "By the stairs.", To = "stairs" }]
                },
                new()
                {
                    Id = "dispatch", PlaceId = "bay", Title = "Dispatch", Location = "Loading bay",
                    ViewpointId = "ren", ViewpointName = "Ren", Passage = Dispatch, Fixtures = ["manifest"],
                    People = [new() { Id = "kit", Name = "Kit" },
                        new() { Id = "driver", Name = "Lee", ObservesActions = true }],
                    Actions = [
                        new() { Id = "open", Label = "Open the text", Passage = "I unlock the screen.",
                            Message = new("pickup", "read", Dispatch) },
                        new() { Id = "read", Label = "Read the text", Passage = "I read Jo's message.",
                            Message = new("pickup", "understand", Dispatch) },
                        new() { Id = "ignore", Label = "Set the phone aside", Passage = "I turn the phone over.",
                            Message = new("pickup", "ignore", Dispatch) },
                        new() { Id = "work", Label = "Check the labels", Passage = "The ink is still wet." }]
                },
                new()
                {
                    Id = "stairs", Title = "The driver", Location = "Stairs", ViewpointId = "driver", ViewpointName = "Lee",
                    Passage = "I meet Jo on the landing.",
                    People = [new() { Id = "protagonist", Name = "Jo", CanConverse = true, HearsSpeech = true }],
                    Actions = [new() { Id = "rest", Label = "Catch my breath", Passage = "I lean on the rail." }]
                },
                new()
                {
                    Id = "counter", PlaceId = "bay", Title = "The manifest", Location = "Loading bay",
                    ViewpointName = "Jo", Passage = "A carbon copy lies on the counter.", Fixtures = ["manifest"],
                    Actions = [new() { Id = "check", Label = "Check again", Passage = "I smooth the page." }]
                }]
        };
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static Reading Wait(BookEdition book, Reading state, int minutes) =>
        PhysicalItems.Wait(book, state, $"wait {minutes} minutes")!.Value.State;

    internal static void Run()
    {
        InitiativePriority();
        DelegateAvailability();
        var book = Edition();
        var opening = StoryEngine.Start(book);
        Reading Act(Reading state, string action) => StoryEngine.Apply(book, state, action);
        var trusted = Act(Act(opening, "keep"), "up");
        var broken = Act(Act(opening, "break"), "up");
        Check.That(SocialDynamics.Attitude(trusted, "ren", "protagonist").Trust == 1 &&
            SocialDynamics.Attitude(broken, "ren", "protagonist").Trust == -1,
            "Ren sees whether Jo keeps the promise before Jo goes upstairs");
        var request = Act(trusted, "send");
        var onDuty = Wait(book, request, 3);
        Check.That(onDuty.Minute == 5 && Correspondence.Status(onDuty, "pickup", "ren") == "delivered" &&
            onDuty.Events.Single(e => e.RuleId == "consider") is
                { Outcome: EventOutcome.Pending, DueMinute: 6, Bookings: [{ Status: "postponed" }] },
            "delivery does not interrupt Ren's shift and the decision moves to the first free minute");

        CompareWaits(request, "understood", "blue", Blue);
        var reluctant = trusted with { SocialHistory=[..trusted.SocialHistory,
            new(trusted.Revision,"dispatch","earlier-refusal","ren","protagonist","reaction")
                { Minute=trusted.Minute, Attitude=new(Trust:1) { Resentment=2 } }] };
        CompareWaits(Act(reluctant,"send"), "ignored", "linen", Linen);
        CompareWaits(Act(broken, "send"), "ignored", "linen", Linen);
        CompareWaits(Act(trusted, "sort"), null, "linen", Linen);
        var manual = Wait(book, Act(request, "switch-role-ren"), 5);
        Check.That(Correspondence.Status(manual, "pickup", "ren") == "delivered" &&
            StoryEngine.Available(book, manual).Any(a => a.Id == "open") &&
            Correspondence.Status(Act(Act(manual, "open"), "read"), "pickup", "ren") == "understood",
            "while playing Ren the reader retains the choice of whether to read the message");
        var busy = Edition(shiftEnds: 8);
        var promised = StoryEngine.Apply(busy, StoryEngine.Start(busy), "keep");
        var message = StoryEngine.Apply(busy, StoryEngine.Apply(busy, promised, "up"), "send");
        var missed = Reload(Wait(busy, message, 60));
        Check.That(Correspondence.Status(missed, "pickup", "ren") == "delivered" &&
            missed.Events.Single(e => e.RuleId == "consider") is
                { Outcome: EventOutcome.Cancelled, ResolvedMinute: 5,
                    Bookings: [{ ActorId: "ren", Status: "missed", Requested: 5, Due: 5 }] } &&
            missed.Facts.Contains("linen"), "a trusted request cannot extend the window past Ren's competing duty");
        Check.That(StoryEvents.AtRevision(missed, message.Revision).Single(e => e.RuleId == "consider") is
            { Outcome: EventOutcome.Pending, DueMinute: 5, Bookings: null, ResolvedMinute: null } &&
            message.Events.Single(e => e.RuleId == "consider").Bookings == null,
            "rewinding before the missed opportunity removes its private booking decision");
        Console.WriteLine("Passed independent handoffs, work conflicts, shared van space, later discovery and interrupted waits.");

        void CompareWaits(Reading fork, string? status, string load, string proof)
        {
            var single = Reload(Wait(book, fork, 60));
            var stepped = Reload(fork);
            foreach (var minutes in new[] { 3, 1, 2, 1, 4 }) stepped = Reload(Wait(book, stepped, minutes));
            var accepted = status == "understood";
            foreach (var state in new[] { single, stepped })
            {
                Check.That(state.Minute == 12 && state.ClockHistory is [{ Key: "bell", Minute: 12, Interrupted: true }] &&
                    Correspondence.Status(state, "pickup", "ren") == status &&
                    Correspondence.Status(state, "pickup", "protagonist") == (status == null ? null : "delivered"),
                    "the bell interrupts both waits without revealing the recipient's choice");
                Check.That(state.Events.Count(e => e.RuleId is "consider" or "decline") == (status == null ? 0 : 1) &&
                    (status == null || state.Events.Any(e => e.RuleId == (accepted ? "consider" : "decline") &&
                        e.Outcome == EventOutcome.Applied && e.ResolvedMinute == 6)) &&
                    state.Events.Count(e => e.RuleId == "prepare") == (accepted ? 1 : 0) &&
                    state.Facts.Contains("tagged") == accepted,
                    "only the understood message causes Ren to prepare the parcel");
                var contest = state.Events.Where(e => e.RuleId is "blue" or "linen").ToArray();
                Check.That(contest.Length == 2 && contest.All(e => e.ResolvedMinute == 9) &&
                    contest.Single(e => e.Outcome == EventOutcome.Applied).RuleId == load &&
                    contest.Single(e => e.Outcome == EventOutcome.Cancelled).RuleId != load &&
                    state.Facts.Single(f => f is "blue" or "linen") == load,
                    "one parcel wins the same van space at the deadline in either time path");
                Check.That(state.CharacterMemories.Single(m => m.CharacterId == "driver" && m.Change == "witnessed")
                        is { ObservedAt: 9 } witness && witness.Item == proof &&
                    !state.CharacterMemories.Any(m => m.CharacterId == "protagonist" && m.Topic is "load" or "the van"),
                    "only the driver and loader see what went onto the van");
                var driver = Act(state, "switch-role-driver");
                var report = StoryEngine.Available(book, driver).Single(a => a.Account is { Topic: "the van", Basis: "reported" });
                var told = Act(driver, report.Id);
                Check.That(KnowledgeHistory.Preferred(driver, "protagonist", "the van") == null &&
                    KnowledgeHistory.Preferred(told, "protagonist", "the van") is
                        { ReportedBy: "driver", ObservedAt: 9, ReceivedAt: 12 } account && account.Item == proof,
                    "the driver's report preserves both the observation time and when Jo actually heard it");
                var returned = Act(state, "return");
                var reread = Act(Reload(returned), "check");
                Check.That(returned.Minute == 14 && reread.CharacterMemories.Single(m =>
                    m.CharacterId == "protagonist" && m.Change == "discovered") is { ObservedAt: 14 } found &&
                    found.Item == proof && reread.Events.Count == state.Events.Count,
                    "the reader discovers the result on return and rechecking the copy creates no second receipt");
            }
            Check.That(fork.Minute == 2 && fork.Events.All(e => e.Outcome == EventOutcome.Pending) &&
                fork.Facts.All(f => f is not ("tagged" or "blue" or "linen")), "waiting preserves the original fork");
        }
    }

    private const string Desk = "One stamp lies beside the register.";
    private static BookEdition Office(bool porterPresent = true) => new()
    {
        Id = "office", FormatVersion = 25, Edition = "1.0", Title = "The office", Description = "A shift at the depot.",
        Author = "Author", Cover = "cover.png", StartScene = "desk", IncidentalPolicy = new(),
        NarrativeStyle = new() { Perspective = "First person", Tense = "Present", Tone = "Quiet" },
        Scenes = [new()
        {
            Id = "desk", Title = "Desk", Location = "Station office", ViewpointName = "Jo", Passage = Desk,
            People = [new() { Id = "clerk", Name = "Ren" }, new() { Id = "porter", Name = "Kit" }],
            World = porterPresent ? null : new() { Reality = new()
                { Encounters = [new("visit", "porter", "enter", "Kit steps inside.") { AfterMinutes = 20 }] } },
            Actions = [new() { Id = "stay", Label = "Stay by the desk", Passage = "I stand still." }]
        }]
    };

    private static void InitiativePriority()
    {
        static StoryEventRule Claim(string actor, int priority) =>
            new(actor + "-claim", null, actor, "desk", "Stamp the form.")
            {
                Delay = 2, OnEntry = ["desk"], Evidence = Desk, Contest = new("stamp", priority), Initiative = new(3),
                Discoveries = [new("desk", actor == "clerk" ? "The red form is stamped." : "The blue form is stamped.")]
            };
        foreach (var (normal, priority, winner) in new[] { (false, 100, "porter"), (false, 1, "clerk"), (true, 100, "clerk") })
        {
            var book = Office();
            var first = Claim("clerk", 1);
            book.EventRules.Add(normal ? first with { Initiative = null } : first);
            book.EventRules.Add(Claim("porter", priority));
            var opening = StoryEngine.Start(book);
            var direct = Wait(book, opening, 2);
            var stepped = Wait(book, Reload(Wait(book, opening, 1)), 1);
            foreach (var result in new[] { direct, stepped })
                Check.That(result.Events.Single(e => e.Outcome == EventOutcome.Applied).RuleId == winner + "-claim" &&
                    result.Events.Single(e => e.Outcome == EventOutcome.Cancelled).ResolutionOrder == 2,
                    "contested initiatives use priority, break ties by trigger order and respect earlier committed work");
        }

        foreach (var grace in new[] { 1, 2 })
        {
            var book = Office();
            book.EventRules.AddRange([
                Claim("porter", 1) with { Initiative = new(3) { GraceMinutes = grace } },
                Claim("clerk", 100), Claim("clerk", 100) with { Id = "repeat", Delay = 3 }]);
            var opening = StoryEngine.Start(book);
            var deferred = Reload(Wait(book, opening, 2));
            const string job = "porter-claim";
            Check.That(deferred.Events.Single(e => e.RuleId == job) is
                { Outcome: EventOutcome.Pending, DueMinute: 3, Decisions: null, Bookings: [{ Requested: 2, Due: 3 }] } &&
                !deferred.CharacterMemories.Any(m => m.EventId == job),
                "a lost stamp slot defers the goal without granting the result in advance");
            foreach (var state in new[] { Wait(book, opening, 6), Wait(book, deferred, 4) })
            {
                var result = state.Events.Single(e => e.RuleId == job);
                Check.That(state.Events.Count(e => e.Outcome == EventOutcome.Applied) == (grace == 1 ? 2 : 3) &&
                    (grace == 1
                        ? result is { Outcome: EventOutcome.Cancelled, ResolvedMinute: 3,
                            Bookings: [_, { Requested: 2, Due: 3, Status: "missed" }] } &&
                            !state.CharacterMemories.Any(m => m.EventId == job)
                        : result is { Outcome: EventOutcome.Applied, ResolvedMinute: 4,
                            Bookings: [_, { Requested: 2, Due: 4, Status: "postponed" }] }),
                    "each new minute competes again, with an inclusive deadline measured from the first request");
                Check.That(StoryEvents.AtRevision(state, 0).Single(e => e.RuleId == job) is
                    { DueMinute: 2, Outcome: EventOutcome.Pending, Bookings: null, ResolvedMinute: null },
                    "forking before the contested slot restores the original request");
            }
        }
    }

    private static void DelegateAvailability()
    {
        static StoryEventRule Job(string id, int value) => new(id, null, "clerk", "desk", "Sort the forms.")
        {
            OnEntry = ["desk"], Delay = 1, Evidence = Desk, PlanId = "forms",
            Forecast = new([new("service", 1, value)]) { Schedule = new(8) { Execution = new() { GraceMinutes = 8 } } },
            Discoveries = [new("desk", "The forms are sorted.")]
        };
        foreach (var present in new[] { true, false })
        {
            var book = Office(present);
            book.EventRules.AddRange([Job("sort", 10), Job("copy", 1),
                new("visitor", null, "clerk", "desk", "Meet the visitor.")
                {
                    OnEntry = ["desk"], Delay = 3, Evidence = Desk,
                    Appointment = new(3, "delegate") { DelegateId = "porter" }
                }]);
            var pending = Reload(Wait(book, StoryEngine.Start(book), 2));
            var done = Wait(book, pending, 5);
            var meeting = done.Events.Single(e => e.RuleId == "visitor");
            Check.That(meeting.Outcome == EventOutcome.Applied &&
                meeting.Bookings?.Single().ActorId == (present ? "porter" : "clerk") &&
                CharacterSchedules.Work(book, done, "clerk")?.Start == (present ? 1 : 6),
                "a calendar gap cannot substitute for an absent helper when planning around the visitor");
        }
    }
}
