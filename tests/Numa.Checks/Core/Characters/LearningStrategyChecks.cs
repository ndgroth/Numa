using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class LearningStrategyChecks
{
    internal static async Task RunAsync()
    {
        if (Program.IncludeGateChecks())
            await PlayAsync("gold-rush", Program.GoldRushEdition, "graham-pike", "gate-lesson", "gate-lesson",
                "latch-side-gate", "leave-side-gate-ajar", "back-to-back-steps", "open-gate", "take-room", "learn-the-gate");
        await PlayAsync("the-last-beacon", "1.2.1", "bea-vale", "ticket-window", "counter",
            "give-time", "press-for-name", null);
        Delegation();
        Recruitment();
        CheckChoices();
        Validate();
        Console.WriteLine("Passed witnessed forecast learning, long-term tactics, delegation and abandonment in offline play.");
    }

    private static SavedRun Reload(SavedRun run) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;

    // Upgrade only the in-memory fixture. Preserve the actual edition, named
    // actions, viewpoint changes, site evidence and decision text.
    private static async Task PlayAsync(string id, string edition, string observer, string first, string next,
        string success, string failure, string? onward, params string[] route)
    {
        var path = Program.TestEditionPath(Program.FindBooks(), id, edition);
        var original = StoryPackage.Load(path).Book;
        var data = JsonNode.Parse(await File.ReadAllBytesAsync(Path.Combine(path, "book.json")))!.AsObject();
        data["formatVersion"] = Math.Max(16, data["formatVersion"]?.GetValue<int>() ?? 0);
        if (id == "the-last-beacon")
        {
            var actions = data["scenes"]!.AsArray().Single(s => s!["id"]!.ToString() == first)!["actions"]!.AsArray();
            foreach (var action in actions.Where(a => a!["id"]!.ToString() == success || a!["id"]!.ToString() == failure))
                action!["witnessSummary"] = action["label"]!.ToString();
        }

        string Evidence(string scene) => original.FindScene(scene)!.Passage.Split('.')[0];
        var test = new PredictionTest("protagonist", "responsibility", first, new(first, success), new(first, failure), 30);
        StoryEventRule Option(string scene, string option, int score, StrategyStep step, PredictionTest? prediction) =>
            new(option, null, observer, scene, "Private objective " + option)
            {
                OnEntry = [scene], Evidence = Evidence(scene), PlanId = scene + "-plan", Strategy = step,
                Forecast = new([new("reliability", 1, score, prediction == null ? 100 : 80) { Learning = prediction }])
            };
        var prepare = new StrategyStep("responsibility", "start", "watch", 3) { Cost = 1 };
        var finish = new StrategyStep(prepare.Key, "watch", "finished", 3);
        var existing = data["eventRules"]?.AsArray() ?? [];
        if (data["eventRules"] == null) data["eventRules"] = existing;
        var rules = new List<StoryEventRule> { Option(first, "let-try", 10, prepare, test) };
        string rely;
        string verify;
        if (first == next)
        {
            string Response(string rule) => original.Rules.Single(r => r.Action.Id == rule).Action.EmotionalEffect!.LaterBehavior;
            rely = Response("thank-graham-for-waiting");
            verify = Response("make-light-of-gate-lesson");
        }
        else
        {
            rules.Add(Option(first, "decline", 7, prepare, null));
            rely = original.FindScene(next)!.Actions.Single(a => a.Id == "ask-about-tin").Passage.Split('.')[0] + ".";
            verify = original.Characters.Single(c => c.Id == observer).PublicDescription!;
        }
        rules.Add(Option(next, "rely", 10, finish, test) with { Discoveries = [new(next, rely)] });
        rules.Add(Option(next, "verify", 7, finish, null) with { Discoveries = [new(next, verify)] });
        foreach (var rule in rules) existing.Add(JsonSerializer.SerializeToNode(rule, JsonSerializerOptions.Web));
        var world = Path.Combine(path, "world");
        var modules = Directory.Exists(world) ? Directory.GetFiles(world, "*.json").Select(file =>
            (Path.GetFileName(file), File.ReadAllBytes(file))).ToArray() : [];
        var package = StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),
            await File.ReadAllBytesAsync(Path.Combine(path, "world.json")), modules);
        var book = new PublishedBook(package.Book, package.Guide, "checks", new Dictionary<string, string>());
        Task<SavedRun> Choose(SavedRun parent, string command) =>
            PreviewNavigation.AdvanceAsync(book, parent, null, command, () => null);

        var checkpoint = PreviewNavigation.Open(book, package.StartReading());
        foreach (var choice in route) checkpoint = await Choose(checkpoint, choice);
        Check.That(checkpoint.State.SceneId == first &&
            checkpoint.State.SocialHistory.Last(c => c.Strategy != null).Strategy is { Stage: "watch", Spent: 1 } &&
            checkpoint.Moments.All(m => !m.Text.Contains("Private objective", StringComparison.Ordinal)),
            $"{id} starts a private strategy without disclosing it");

        async Task<SavedRun> Trial(string action)
        {
            var attempt = Reload(await Choose(checkpoint, action));
            return onward == null ? attempt : await Choose(await Choose(attempt, onward), route[^1]);
        }
        var good = await Trial(success);
        var bad = await Trial(failure);
        IEnumerable<PredictionRecord> Feedbacks(SavedRun run) => run.State.SocialHistory
            .Where(change => change.Kind == "feedback" && change.ActorId == observer && change.Prediction?.SameTask(test) == true)
            .Select(change => change.Prediction!);
        PredictionRecord Feedback(SavedRun run) => Feedbacks(run).Single();
        StrategyProgress Outcome(SavedRun run) =>
            run.State.SocialHistory.Last(c => c.ActorId == observer && c.Strategy != null && c.Key == prepare.Key).Strategy!;
        Check.That(Feedback(good) is { Chance: 80, Succeeded: true, Adjustment: 5 } &&
            Feedback(bad) is { Chance: 80, Succeeded: false, Adjustment: -20 } &&
            Outcome(good) is { Stage: "finished", RuleId: "rely" } &&
            Outcome(bad) is { Stage: "finished", RuleId: "verify" } &&
            good.Moments[^1].Text.Contains(rely) && !good.Moments[^1].Text.Contains(verify) &&
            bad.Moments[^1].Text.Contains(verify) && !bad.Moments[^1].Text.Contains(rely) &&
            checkpoint.State.SocialHistory.All(c => c.Prediction?.Succeeded == null),
            $"{id} changes the next tactic only in the reading where the prediction failed");
        Check.That((test with { Task = "lending" }).Adjustment(bad.State, observer) == 0 &&
            (test with { Context = "outside" }).Adjustment(bad.State, observer) == 0 &&
            test.Adjustment(bad.State,"protagonist") == 0 &&
            SocialDynamics.Attitude(bad.State, observer, "protagonist") == new SocialAttitude(),
            "a local prediction error does not change unrelated work or general trust");

        if (id != "gold-rush") return;
        var hidden = await Choose(await Choose(checkpoint,"try-latch-yourself"), "wait-for-grahams-barrow");
        hidden = await Choose(await Choose(hidden, failure), "wait 3 minutes");
        var late = await Choose(await Choose(checkpoint, "wait 31 minutes"), failure);
        var retry = await Choose(Reload(await Choose(checkpoint, failure)), success);
        var reopened = await Choose(Reload(await Choose(checkpoint, success)), failure);
        Check.That(!Feedbacks(hidden).Any() &&
            !Feedbacks(late).Any() &&
            Feedbacks(retry).Last() is
                { Succeeded: true, Assessment: "self-corrected", Adjustment: 3 } &&
            Feedbacks(reopened).Last() is
                { Succeeded: false, Assessment: "failure", Adjustment: -20 },
            "only observed reversals within the original time window revise a forecast");
        async Task<SavedRun> Return(SavedRun state) => await Choose(await Choose(state, onward!), route[^1]);
        var corrected = await Return(retry);
        var undone = await Return(reopened);
        Check.That(Outcome(corrected).RuleId == "rely" && corrected.Moments[^1].Text.Contains(rely) &&
            Outcome(undone).RuleId == "verify" && undone.Moments[^1].Text.Contains(verify),
            "the next visit reflects the last visible condition and how it was attained");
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
