using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static class LearningStrategyChecks
{
    internal static Task RunAsync()
    {
        Delegation();
        Recruitment();
        CheckChoices();
        Validate();
        Console.WriteLine("Passed long-term tactics, delegation and abandonment in offline play.");
        return Task.CompletedTask;
    }

    private const string Evidence = "The clerk and porter wait by the clock.";
    private static BookEdition Fixture(int format = 16) => new()
    {
        Id = "depot", Edition = "1.0", Title = "Depot", Description = Evidence, Author = "Writer",
        FormatVersion = format, StartScene = "desk", Cover = "cover.png", IncidentalPolicy = new(),
        NarrativeStyle = new() { Perspective = "First person", Tense = "Present", Tone = "Quiet" },
        Scenes = [new()
        {
            Id = "desk", Title = "Depot", Location = "Station", Passage = Evidence, ViewpointName = "Jo",
            People = [
                new() { Id = "clerk", Name = "Ren", SubjectName = "Jo", CanConverse = true, ObservesActions = true },
                new() { Id = "porter", Name = "Kit", SubjectName = "Jo", CanConverse = true, ObservesActions = true }
            ],
            Actions = [
                new() { Id = "stand", Label = "Stay here", Passage = "The clock advances.", Minutes = 1 },
                new() { Id = "pay", Label = "Pay the clerk", Passage = "I pay.", Minutes = 5, WitnessSummary = "paid the clerk" },
                new() { Id = "leave", Label = "Leave without paying", Passage = "I leave.", WitnessSummary = "walked out" }
            ]
        }]
    };

    private static StoryEventRule Step(string id, int delay, StrategyStep strategy, string actor = "clerk") =>
        new(id, null, actor, "desk", "Private course of action.")
        {
            Strategy = strategy, OnEntry = ["desk"], Delay = delay, Evidence = Evidence
        };

    private static void Delegation()
    {
        var book = Fixture();
        book.EventRules.AddRange([
            Step("first", 1, new("freight","start","prepared", 3) { Cost = 1 }),
            Step("loss", 2, new("freight","prepared","setback", 3) { Cost = 1 }),
            Step("ask", 3, new("freight","setback","assigned", 3) { MinimumSpent = 2, DelegateTo = "porter" }) with
            {
                Topic = "freight", Exchange = [
                    new("clerk","porter","say","Will you carry the parcel?"),
                    new("porter","clerk","say","Yes, I will.") { Intent = "support" }
                ]
            },
            Step("carry", 4, new("freight","recruited","finished", 4), "porter") with
                { Discoveries = [new("desk","The parcel reaches the desk.")] },
            Step("give-up", 5, new("freight","assigned","recovering", 3) { Cost = 1 }),
            Step("again", 6, new("freight","recovering","finished", 3))
        ]);
        var start = StoryEngine.Start(book);
        var state = PhysicalItems.Wait(book, start, "wait 8 minutes")!.Value.State;
        Check.That(state.Events.Single(e => e.RuleId == "again").Outcome == EventOutcome.Cancelled &&
            state.SocialHistory.Last(s => s.ActorId == "clerk" && s.Strategy != null).Strategy is { Stage: "abandoned", Spent: 3 } &&
            state.SocialHistory.Any(s => s.ActorId == "porter" && s.Strategy?.Stage == "finished") &&
            state.CharacterMemories.Any(m => m.CharacterId == "protagonist" && m.Item == "The parcel reaches the desk.") &&
            start.SocialHistory.Count == 0, "a supported invitation creates a helper's own task and the original actor can abandon theirs");

        // Even when the enclosing turn ends later, a future assignment must
        // neither consume the budget nor count as an earlier invitation.
        var assignment = state.SocialHistory.Single(s => s.ActorId == "clerk" && s.Strategy?.RuleId == "ask");
        foreach (var later in new[]
        {
            assignment with { Minute = start.Minute + 7 },
            assignment with { Revision = state.Revision + 1, Minute = start.Minute }
        })
        {
            var replay = PhysicalItems.Wait(book, start with { SocialHistory = [later] }, "wait 8 minutes")!.Value.State;
            Check.That(replay.SocialHistory.Skip(1).Where(s => s.Strategy != null)
                .SequenceEqual(state.SocialHistory.Where(s => s.Strategy != null)),
                "later stages, costs and invitations cannot change the actions taken before them");
        }

        book.EventRules.RemoveAll(r => r.Id == "loss");
        book.EventRules.Add(Step("less", 2, new("freight","prepared","setback", 3)));
        var unable = PhysicalItems.Wait(book, StoryEngine.Start(book), "wait 8 minutes")!.Value.State;
        Check.That(unable.SocialHistory.All(s => s.ActorId != "porter" || s.Strategy == null) &&
            unable.CharacterMemories.All(m => m.Item != "The parcel reaches the desk."),
            "the helper cannot act until a qualifying setback and accepted request");
    }

    private static void Recruitment()
    {
        var book = Fixture();
        var ask = new ConversationBeat("clerk","porter","say","Will you carry the parcel?");
        var reply = new ConversationBeat("porter","clerk","say","Yes, I will.") { Intent = "support" };
        var invite = Step("invite", 2, new("delivery","start","finished", 2) { DelegateTo = "porter" }) with
            { PlanId = "route", Topic = "parcel", Exchange = [ask, reply] };
        book.EventRules.AddRange([
            invite,
            Step("solo", 2, new("delivery","start","finished", 2)) with { PlanId = "route" },
            Step("collect", 4, new("delivery","recruited","carrying", 2), "porter"),
            Step("deliver", 6, new("delivery","carrying","finished", 2), "porter")
        ]);
        var start = StoryEngine.Start(book);
        Reading Wait(Reading state, int minutes = 7) =>
            PhysicalItems.Wait(book, state, $"wait {minutes} minutes")!.Value.State;
        static bool Applied(Reading state, string id) =>
            state.Events.Any(e => e.RuleId == id && e.Outcome == EventOutcome.Applied);
        static bool Alone(Reading state) => Applied(state, "solo") && !Applied(state, "collect") &&
            state.SocialHistory.All(c => c.Strategy?.RuleId != "invite" && c.Key != "invite") &&
            state.CharacterMemories.All(m => m.Item != "Yes, I will." && m.Item != "Will you carry the parcel?");
        SocialChange opinion = new(start.Revision,"desk","prior","clerk","porter","reaction")
            { Minute = start.Minute, Attitude = new(Trust: -3) };
        var grudge = opinion with { ActorId = "porter", SubjectId = "clerk", Attitude = new() { Resentment = 3 } };
        var wary = start with { SocialHistory = [opinion] };
        var reluctant = start with { SocialHistory = [grudge] };
        Check.That(!invite.Strategy!.Available(wary, "clerk") && invite.Strategy.Available(reluctant, "clerk") &&
            Alone(Wait(wary)) && Alone(Wait(reluctant)) && Applied(Wait(start), "deliver"),
            "a planner knows only their own distrust, either party can prevent recruitment and leave a clean fallback");

        foreach (var (actor,other) in new[] { ("clerk","porter"), ("porter","clerk") })
        {
            var masked = new CharacterExperience(start.Revision,start.Minute,"desk",actor,other,"identity","mistaken","A stranger")
                { SubjectId = other };
            var known = masked with { State = "recognized", Detail = "A colleague" };
            Check.That(Alone(Wait(start with { ExperienceHistory = [masked, known with { Minute = start.Minute + 3 }] })) &&
                Applied(Wait(start with { ExperienceHistory = [masked, known, masked with { Minute = start.Minute + 5 },
                    masked with { Revision = start.Revision + 2 }] }), "deliver"),
                "recruitment requires recognition on both sides when the request is made");
        }

        var assigned = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(Wait(start, 2)))!;
        var offended = assigned with { SocialHistory = [..assigned.SocialHistory, grudge with
            { Revision = assigned.Revision, Minute = assigned.Minute }] };
        var repaired = offended with { SocialHistory = [..offended.SocialHistory, grudge with
            { Revision = assigned.Revision, Minute = assigned.Minute, Attitude = new(Loyalty: 1) }] };
        var carrying = Wait(assigned, 2);
        var late = carrying with { SocialHistory = [..carrying.SocialHistory, grudge with
            { Revision = carrying.Revision, Minute = carrying.Minute }] };
        Check.That(!Applied(Wait(offended), "collect") && Applied(Wait(repaired), "deliver") &&
            Applied(Wait(late), "deliver"), "a helper can reconsider after a betrayal or reconciliation before starting work");

        book.EventRules[0] = invite with { Exchange = [ask with { Intent = "persuade", Resistance = 1 }, reply] };
        var appeal = StoryEngine.Start(book);
        Check.That(Alone(Wait(appeal)) &&
            Applied(Wait(appeal with { SocialHistory = [grudge with { Attitude = new(Loyalty: 1) }] }), "deliver"),
            "an authored supportive reply cannot override a failed appeal, while loyalty can carry it");
    }

    private static void CheckChoices()
    {
        var book = Fixture();
        var test = new PredictionTest("protagonist", "fare", "local", new("desk","pay"), new("desk","leave"), 10);
        book.Scenes.Add(new()
        {
            Id = "office", Title = "Office", Location = "Station", Passage = Evidence,
            ViewpointId = "clerk", ViewpointName = "Ren",
            People = [new() { Id = "protagonist", Name = "Jo", SubjectName = "Ren" }],
            Actions = [new() { Id = "watch", Label = "Watch the queue", Passage = "The door opens.", To = "desk",
                Forecast = new([new("fare", 1, 10, 70) { Learning = test }]) { Evidence = Evidence } }]
        });
        book.Scenarios.Add(new() { Id = "clerk", Title = "Clerk", Scene = "office" });
        var watching = StoryEngine.Apply(book, StoryEngine.Start(book,"clerk"), "watch");
        var distracted = watching with
        {
            SocialHistory = [..watching.SocialHistory, ..Enumerable.Range(1, 4096)
                .Select(i => new SocialChange(watching.Revision, "office", "other" + i, "porter", "clerk", "reaction"))]
        };
        var paid = StoryEngine.Apply(book, distracted, "pay");
        Check.That(paid.SocialHistory.Single(c => c.Kind == "feedback").Prediction is { Chance: 70, Adjustment: 8 },
            "a viewpoint forecast remains attached to its observer after changing roles and many unrelated receipts");

        var reaction = Step("react", 0, new("queue","start","served", 2)) with
            { OnEntry = [], Trigger = new("desk","pay"), AlsoTriggeredBy = [new("desk","stand")] };
        book.EventRules.Add(reaction);
        var start = StoryEngine.Start(book);
        var unseen = StoryEngine.Apply(book, start, "stand");
        var witnessed = StoryEngine.Apply(book, start, "pay");
        Check.That(unseen.Events.Count == 0 &&
            witnessed.SocialHistory.Any(s => s.ActorId == "clerk" && s.Strategy?.Stage == "served"),
            "a private action cannot activate the same strategy as a witnessed action");

        var step = new StrategyStep("tickets", "start", "finished", 2);
        book.EventRules.AddRange([
            Step("expect", 1, step) with
                { PlanId = "tickets", Forecast = new([new("fare", 1, 10, 70) { Learning = test }]) },
            Step("fallback", 1, step) with
                { PlanId = "tickets", Forecast = new([new("fare", 1, 1)]) }
        ]);
        var early = StoryEngine.Apply(book, StoryEngine.Start(book, "clerk"), "watch");
        var later = StoryEngine.Apply(book, early, "pay");
        Check.That(later.SocialHistory.Single(s => s.Kind == "feedback").Prediction is { Adjustment: 8 } &&
            later.SocialHistory.Single(s => s.Kind == "prediction" && s.Minute == early.Minute + 1).Prediction is
                { Chance: 70, Adjustment: 0 },
            "an event one minute into a five-minute action records the odds before the payment was witnessed");
    }

    private static void Validate()
    {
        var wrong = Fixture(15);
        wrong.EventRules.Add(Step("old", 0, new("mail","start","finished", 1)));
        Check.Throws<BookValidationException>(wrong.Validate,"strategies need format 16");
        var invalid = Fixture();
        invalid.EventRules.Add(Step("void", 1, new("job","hidden","finished", 1)));
        Check.Throws<BookValidationException>(invalid.Validate,"unreachable strategy stage");
        invalid.EventRules[0] = Step("sender", 0, new("job","start","next", 2) { DelegateTo = "porter" });
        Check.Throws<BookValidationException>(invalid.Validate,"the helper must assent");
        var learning = Fixture();
        var malformed = new PredictionTest("protagonist", "fare", "local", null!, new("desk","leave"), 10);
        learning.EventRules.AddRange([
            Step("wait", 0, new("job","start","finished", 1)) with
                { PlanId = "job", Forecast = new([new("fare", 1, 5) { Learning = malformed }]) },
            Step("other", 0, new("job","start","finished", 1)) with
                { PlanId = "job", Forecast = new([new("fare", 1, 2)]) }
        ]);
        Check.Throws<BookValidationException>(learning.Validate, "a malformed prediction is rejected at publication");
    }
}
