using Numa.Core;
using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

internal static class StrategyChecks
{
    private const string Evidence = "The clerk must keep the queue moving and check the fare. A bell is due in three minutes.";
    private const string News = "The tickets are already paid for.";
    private const string Missed = "Three minutes have passed without a bell.";
    private const string Topic = "the bell";

    internal static void Run()
    {
        Decisions();
        Waiting();
        Expectations();
        OtherCues();
        Validate();
        Studio();
        Console.WriteLine("Passed competing priorities, private forecasts, reconsideration and missing observations.");
    }

    private static BookEdition Edition(int version = 15)
    {
        var book = new BookEdition
        {
            Id = "berth", FormatVersion = version, Edition = "1.0", Title = "The Wharf", Author = "Writer",
            Description = "An evening ferry.", StartScene = "dock", Cover = "cover.png",
            NarrativeStyle = new() { Perspective = "First person", Tense = "Present", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Situations = [new("fare", "ari", "Fare") { Minimum = 0, Maximum = 4, InitialValue = 2, KnownTo = ["ari", "ren"] }],
            Scenes = [
                new()
                {
                    Id = "dock", Title = "Counter", Location = "Dock", ViewpointId = "ari", ViewpointName = "Ari",
                    Passage = Evidence, AllowIncidentalItems = true, Surfaces = ["desk"],
                    InitialPlacements = [new("pencil", "pencil", "desk")],
                    People = [new() { Id = "ren", Name = "Ren", HearsSpeech = true, ObservesActions = true, CanConverse = true }],
                    Actions = [
                        new() { Id = "quiet", Label = "Wait a minute", Passage = "A minute passes.", Minutes = 1 },
                        new() { Id = "signal", Label = "Call for assistance", Passage = "I press the button." },
                        new() { Id = "report", Label = "Give the news", Passage = News,
                            Account = new("ari", "tickets", News, "mistaken") { HeardBy = ["ren"] } },
                        new() { Id = "check", Label = "Check the fare", Passage = "I consult the board.",
                            Forecast = new([new("time", 1, 2)]) { Evidence = Evidence } },
                        new() { Id = "reserve", Label = "Keep the change", Passage = "I keep the change.",
                            Forecast = new([new("money", 3, 5) { Situation = new("fare") { AtLeast = 2 } },
                                new("time", 1, -3)]) { Evidence = Evidence } },
                        new() { Id = "discount", Label = "Read the discount notice", Passage = "The fare has dropped.",
                            SituationChanges = [new("fare") { Set = 1, KnownTo = ["ari"] }] },
                        new() { Id = "ask", Label = "Ask about the missing signal", Passage = "I ask where it is.",
                            BeliefRequires = new("ari", Topic, Missed) },
                        new() { Id = "leave", Label = "Go home", Passage = "I leave.", To = "home" }
                    ]
                },
                new() { Id = "home", Title = "Home", Location = "Home", ViewpointId = "ari", ViewpointName = "Ari",
                    Passage = "Home.", Ending = true }
            ]
        };
        return book;
    }

    private static StoryEventRule Option(string id, params ProjectedOutcome[] consequences) =>
        new(id, null, "ren", "dock", $"Private plan {id}.")
        {
            OnEntry = ["dock"], PlanId = "tickets", Delay = 2, Evidence = Evidence,
            Forecast = new(consequences), Discoveries = [new("dock", $"The clerk chooses {id}.")]
        };

    private static Reading Wait(BookEdition book, Reading state, int minutes) =>
        PhysicalItems.Wait(book, state, $"wait {minutes} minutes")!.Value.State;

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state, JsonSerializerOptions.Web),
            JsonSerializerOptions.Web)!;

    private static void Decisions()
    {
        var book = Edition();
        book.EventRules.AddRange([
            Option("wave", new("speed", 3, 4), new("cash", 2, -8, 75),
                new("cash", 2, 10, 65)
                {
                    Belief = new("ren", "tickets", News),
                    Estimate = new("ari", "tickets", News) { Aspect = "claim" },
                    Reaction = new("ari", "Ari is likely to pay.", 5)
                }) with { Reactions = [new("ari", "Ari resents the assumption.", Suspicion: 1)], Witnesses = ["ari"] },
            Option("collect", new("cash", 2, 6) { Situation = new("fare") { AtLeast = 2 } }, new("speed", 3, -1))
        ]);
        var start = StoryEngine.Start(book);
        var seen = StoryEngine.Apply(book, start, "discount");
        static string Preferred(BookEdition book, Reading state) =>
            StoryEngine.Suggest(book, state).First(a => a.Id is "reserve" or "check").Id;
        Check.That(Preferred(book, start) == "reserve" && Preferred(book, seen) == "check" &&
            StoryEngine.ResolveCustom(book, seen, "Keep the change") == "reserve" &&
            seen.Events.Single().Decisions!.Single().ExpectedValue == 9,
            "a newly observed fare can change the viewpoint's suggestion while the clerk retains the earlier estimate");
        var report = StoryEngine.Apply(book, seen, "report");
        var prediction = report.Events.Single().Decisions!.Last();
        Check.That(prediction.RuleId == "wave" && prediction.ExpectedValue == 13 &&
            prediction.Reason.Contains("likely to pay") && !report.CharacterMemories.Any(m => m.Item.Contains("likely to pay")),
            "a mistaken account changes an actor's forecast without publishing the predicted response");
        var distrust = report with { SocialHistory = [..report.SocialHistory, new(report.Revision, "dock", "doubt",
            "ren", "ari", "reaction") { Attitude = new() { Suspicion = 7 } }] };
        var rejected = Wait(book, distrust, 2);
        var result = Wait(book, Reload(report), 2);
        Check.That(rejected.Events.Single().RuleId == "collect" &&
            result.Events.Single() is { Outcome: EventOutcome.Applied, RuleId: "wave" } &&
            result.SituationHistory.Last().Value == 1 && SocialDynamics.Attitude(result, "ari", "ren").Suspicion == 1 &&
            StoryEvents.AtRevision(result, seen.Revision).Single() is { RuleId: "collect", Outcome: EventOutcome.Pending } &&
            !result.CharacterMemories.Any(m => m.Item.Contains("collect")),
            "confidence alters a forecast, the witnessed response can contradict it and a fork restores the original plan");
    }

    private static void Waiting()
    {
        var book = Edition();
        book.EventRules.AddRange([
            Option("delay") with { Forecast = new([new("speed", 3, 4)], WaitMinutes: 2), Discoveries = [] },
            Option("collect", new ProjectedOutcome("cash", 2, 4)),
            Option("release", new ProjectedOutcome("speed", 3, 3) { Belief = new("ren", "tickets", News) })
        ]);
        var start = StoryEngine.Start(book);
        var waiting = Wait(book, start, 2);
        Check.That(waiting.Events is [{ RuleId: "delay", Outcome: EventOutcome.Applied },
            { DueMinute: 4, Outcome: EventOutcome.Pending }] && waiting.CharacterMemories.Count == 0,
            "a deliberate wait reserves no resource and reveals no result");
        var intervened = Wait(book, StoryEngine.Apply(book, Reload(waiting), "report"), 8);
        var uninterrupted = Wait(book, start, 10);
        Check.That(intervened.Events is [_, { RuleId: "release", ResolvedMinute: 4 }] &&
            uninterrupted.Events is [_, { RuleId: "collect", ResolvedMinute: 4 }] &&
            StoryEvents.Causes(intervened, 1).Count == 2 &&
            StoryEvents.AtRevision(intervened, 0).Single() is { RuleId: "delay", Outcome: EventOutcome.Pending },
            "a single bounded retry handles fresh reports, long waits and forks");
    }

    private static StoryEventRule Watch(EventExpectation cue, string actor = "ari") =>
        new("watch", null, actor, "dock", "Attend to the timetable.")
        {
            OnEntry = ["dock"], Delay = 3, Evidence = Evidence, Topic = Topic, Expectation = cue
        };

    private static void Expectations()
    {
        var book = Edition();
        book.EventRules.Add(Watch(new("hearing", Missed) { EventId = "bell" }));
        book.EventRules.Add(new("bell", new("dock", "signal"), "ren", "dock", "Ring the bell.")
            { Delay = 3, Discoveries = [new("dock", "A bell rings.")] });
        var start = StoryEngine.Start(book);
        var missed = Wait(book, Reload(Wait(book, start, 2)), 1);
        var onTime = Wait(book, StoryEngine.Apply(book, start, "signal"), 5);
        var left = StoryEngine.Apply(book, start, "leave");
        Check.That(StoryEngine.Available(book, missed).Any(a => a.Id == "ask") &&
            Wait(book, Reload(missed), 5).CharacterMemories.Count(m => m.Item == Missed) == 1 &&
            StoryEngine.Available(book, onTime).All(a => a.Id != "ask") &&
            !onTime.CharacterMemories.Any(m => m.Item == Missed) &&
            left.Events.Single().Outcome == EventOutcome.Cancelled,
            "only a continuous watch through a missed deadline unlocks the question, even with reverse declaration order");

        var late = Wait(book, StoryEngine.Apply(book, Wait(book, start, 1), "signal"), 8);
        Check.That(late.CharacterMemories.Any(m => m.Item == Missed) &&
            late.CharacterMemories.Any(m => m.Item == "A bell rings."),
            "a late arrival in the same long wait leaves both observations in sequence");
    }

    private static void OtherCues()
    {
        var book = Edition();
        book.EventRules.Add(Watch(new("hearing", "No news this time.") { Topic = "tickets", PriorObservations = 2 }, "ren")
            with { OnEntry = [], Trigger = new("dock", "signal") });
        book.EventRules.Add(Option("pause", new ProjectedOutcome("accuracy", 3, 3)
            { Belief = new("ren", Topic, "No news this time.") }) with { Delay = 4 });
        book.EventRules.Add(Option("continue", new ProjectedOutcome("speed", 2, 1)) with { Delay = 4 });
        var start = StoryEngine.Start(book);
        var once = StoryEngine.Apply(book, start, "report");
        var twice = StoryEngine.Apply(book, once, "report");
        var watching = StoryEngine.Apply(book, twice, "signal");
        var absent = Wait(book, watching, 5);
        Check.That(StoryEngine.Apply(book, once, "signal").Events.Count == 1 &&
            absent.Events.First().RuleId == "pause" &&
            absent.CharacterMemories.Single(m => m.CharacterId == "ren" && m.Item == "No news this time.")
                .ObservedAt == watching.Minute + 3 &&
            !absent.CharacterMemories.Any(m => m.CharacterId == "ari" && m.Item == "No news this time.") &&
            Wait(book, StoryEngine.Apply(book, watching, "report"), 5).Events.First().RuleId == "continue",
            "a missing habitual report influences only the character who learned the routine");

        var objects = Edition();
        objects.EventRules.Add(Watch(new("sight", "The desk is bare.") { ItemId = "pencil" }));
        var opening = StoryEngine.Start(objects);
        var held = IncidentalActions.PickUp(objects, opening, new("pencil", null)).State;
        Check.That(Wait(objects, held, 3).Events.Single().Outcome == EventOutcome.Applied &&
            Wait(objects, opening, 3).Events.Single().Outcome == EventOutcome.Cancelled,
            "a missing item is checked against its actual expected surface");

        var routine = Edition();
        routine.Scenes[0].People.Add(new() { Id = "kit", Name = "Kit", HearsSpeech = true, CanConverse = true });
        const string question = "Which crossing?";
        routine.EventRules.Add(Watch(new("hearing", "The clerk never asked.") { Words = question, SpeakerId = "ren" }));
        var dock = StoryEngine.Start(routine);
        Reading Ask(string speaker) => CharacterDialogue.Speak(routine, dock, speaker, "Hello.", question).State;
        Check.That(Wait(routine, Ask("ren"), 3).Events.Single().Outcome == EventOutcome.Cancelled &&
            Wait(routine, Ask("kit"), 3).Events.Single().Outcome == EventOutcome.Applied,
            "hearing the familiar question from another speaker does not satisfy the expectation");
    }

    private static void Validate()
    {
        Check.Throws<BookValidationException>(Edition(14).Validate, "projected outcomes need format 15");
        var invalid = Edition();
        invalid.EventRules.Add(Option("private", new ProjectedOutcome("privacy", 1, 3)
            { Belief = new("ari", Topic, Missed) }));
        invalid.EventRules.Add(Option("safe", new ProjectedOutcome("privacy", 1, 1)));
        Check.Throws<BookValidationException>(invalid.Validate, "another person's private evidence cannot motivate a forecast");
        invalid.EventRules[0] = Option("wait") with { Forecast = new([new("privacy", 1, 3)], WaitMinutes: 1) };
        Check.Throws<BookValidationException>(invalid.Validate, "waiting cannot secretly deliver another outcome");
        var unknown = Edition();
        unknown.EventRules.Add(Watch(new("hearing", Missed) { EventId = "missing" }));
        Check.Throws<BookValidationException>(unknown.Validate, "an expectation must refer to an actual supported event");
    }

    private static void Studio()
    {
        var source = new ImportedBook("Ferry.pdf", "ferry", 1, [new(1, "The wharf",
            [new("pier", 1, 1, Evidence)])], []);
        var citation = new StudioEvidence("pier", Evidence);
        var check = new SceneChoice("Check the fare", "I check the fare.", "", null, null, "", "")
        {
            Local = true, Minutes = 3, Forecast = new([new("accuracy", 3, 5)]) { Evidence = Evidence }
        };
        var plan = new ScenePlan("ren", 2, [
            new("Count the cash.", "The till opens.") { Forecast = new([new("cash", 2, 4)]) },
            new("Speed up service.", "The queue moves.") { Forecast = new([new("time", 3, 4)]) }
        ]);
        var scene = new AdaptedScene(1, 1, "ari", "The wharf", "Dock", Evidence, ["ren"], [], [citation], [],
            [check, new("Go home", "I leave.", "", null, null, "", "")])
        {
            World = new() { Plans = [new(plan, "inferred", citation)] }
        };
        var draft = new StudioDraft(new("A summer", "Dock", ["Follow the timetable."], [], [citation]),
            [new("ari", "Ari", [], "A traveller.", "", "", [citation]),
            new("ren", "Ren", [], "A clerk.", "", "", [citation])], [scene])
        {
            EventRules = [Watch(new("hearing", Missed) { Words = "Please ring the bell." })
                with { SiteSceneId = "role.ari.1", OnEntry = ["role.ari.1"] }]
        };
        var invalid = check with { Forecast = check.Forecast! with { Evidence = "No such instruction." } };
        var issues = EditionCompiler.Check(draft with { Scenes = [scene with { Choices = [invalid, scene.Choices[1]] }] },
            source, ["ari"]);
        Check.That(issues.Any(issue => issue.Contains("choice forecast")), "Studio checks forecast evidence before publication");
        var temp = Directory.CreateTempSubdirectory("numa-strategy-");
        try
        {
            string directory = Path.Combine(temp.FullName, "edition");
            EditionCompiler.Write(directory, "ferry", "1.0", "The wharf", "Writer", draft, source, ["ari"]);
            var package = StoryPackage.Load(directory);
            var opening = package.StartReading("as-ari");
            var action = StoryEngine.Available(package.Book, opening).Single(a => a.Label == check.Label);
            var result = StoryEngine.Apply(package.Book, opening, action.Id);
            Check.That(package.Book.FormatVersion == 15 && action.Forecast?.Evidence == Evidence &&
                result.CharacterMemories.Any(m => m.Item == "The queue moves.") &&
                result.CharacterMemories.Any(m => m.Item == Missed),
                "Studio compiles a cited plan, a viewpoint forecast and a missing question into a playable offline package");
        }
        finally { temp.Delete(true); }
    }
}
