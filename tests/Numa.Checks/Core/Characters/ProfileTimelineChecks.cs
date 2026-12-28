using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileTimelineChecks
{
    internal static void Run()
    {
        Curve();
        var book = Quarry().WithProfileBaseline([
            new("liv", "sol", "contempt", 1, 0, 98, Evidence: "Private interpretation"),
            new("liv", "sol", "trust", 1, 0, 55),
            new("sol", null, "pain", 2, 0, 75, true, "The cable snaps."),
            new("liv", null, "anger", 2, 0, 100, true, "The cable snaps.", "a8"),
            new("liv", null, "anger", 2, 60, 0, false, "The alarm passes.", "a8")
        ]);
        var opening = StoryEngine.Start(book);
        var worked = StoryEngine.Apply(book, opening, "b6");
        var alert = StoryEngine.Apply(book, worked, "r3");
        var missed = StoryEngine.Apply(book, opening, "p4");
        Check.That(ProfileTimeline.Elapsed(book, opening) == 0 && opening.Minute == 420 &&
            ProfileTimeline.Elapsed(book, worked) == 20 && ProfileTimeline.Elapsed(book, alert) == 0,
            "The chapter clock excludes the scenario start and travel into a new chapter.");
        var trust = ProfileTimeline.Resolve(book, worked, "liv", "sol", "trust");
        var energy = ProfileTimeline.Resolve(book, worked, "sol", null, "energy");
        var adjusted = book.WithAuthorProfiles([new("liv", "sol", "trust", 1, 0, 40, true)]);
        var untouched = StoryEngine.Start(adjusted);
        var personal = StoryEngine.Apply(adjusted, untouched, "b6");
        var damaged = StoryEngine.Apply(adjusted, StoryEngine.Start(adjusted), "j2");
        var reload = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(personal))!;
        Check.That(ProfileTimeline.Evaluate(ProfileTimeline.Resolve(adjusted, reload, "liv", "sol", "trust"), 1, 20) == 45 &&
            ProfileTimeline.Evaluate(ProfileTimeline.Resolve(adjusted, untouched, "liv", "sol", "trust"), 1, 20) == 40 &&
            ProfileTimeline.Evaluate(ProfileTimeline.Resolve(adjusted, damaged, "liv", "sol", "trust"), 1, 20) == 35 &&
            adjusted.ProfileAuthors[("liv", "sol", "trust")].Single().Value == 40 &&
            !JsonSerializer.Serialize(adjusted).Contains("profileAuthors", StringComparison.OrdinalIgnoreCase),
            "A witnessed act changes trust on top of the author's baseline without crossing into another reading.");
        Check.That(ProfileTimeline.Evaluate(trust, 1, 19) == 55 && ProfileTimeline.Evaluate(trust, 1, 20) == 60 &&
            ProfileTimeline.Evaluate(energy, 1, 20) == 75 &&
            ProfileTimeline.Resolve(book, missed, "sol", null, "energy").Count == 0 &&
            ProfileTimeline.Resolve(book, worked, "sol", "liv", "trust").Count == 0,
            "Actual effort and witnessed trust change only the relevant person and direction.");
        var recovery = ProfileTimeline.Resolve(book, alert, "liv", null, "anger");
        var finished = StoryEngine.Apply(book, alert, "w3");
        Check.That(ProfileTimeline.Resolve(book, opening, "liv", null, "anger").Count == 0 &&
            ProfileTimeline.Resolve(book, missed, "liv", null, "anger").Count == 0 &&
            ProfileTimeline.Resolve(book, missed, "sol", null, "pain").Count == 0 &&
            ProfileTimeline.Resolve(book, finished, "sol", null, "pain").Count == 1 &&
            ProfileTimeline.Evaluate(recovery, 2, 0) == 100 && ProfileTimeline.Evaluate(recovery, 2, 30) == 50,
            "Only the visited route supports a sudden reaction and its gradual recovery.");
        Durations(book, opening, worked, alert);
        Dialogue(book, opening);
        Console.WriteLine("Passed profile curves, chapter clocks, witnessed changes, directed replies and privacy.");
    }

    private static void Durations(BookEdition book, Reading opening, Reading worked, Reading alert)
    {
        var first = new ProfilePoint("liv", "sol", "contempt", 1, 0, 10);
        var end = first with { Chapter = 3, Value = 70 };
        var version = book.WithProfileBaseline([first, end, end with { Chapter = 5, Value = 95, Step = true }]);
        IReadOnlyList<ProfilePoint> Track(params ProfilePoint[] edits) =>
            ProfileTimeline.Resolve(version, opening with { ProfileEdits = edits }, "liv", "sol", "contempt");
        var limited = first with { Chapter = 2, Minute = 60, Value = 80, Duration = ProfileDuration.ChapterOnly };
        var local = Track(limited);
        var original = Track();
        Check.That(ProfileTimeline.Evaluate(local, 2, 0) == 40 && ProfileTimeline.Evaluate(local, 2, 30) == 60 &&
            ProfileTimeline.Evaluate(local, 2, 60) == 80 &&
            ProfileTimeline.EvaluateCurve(local, 1, 10079) == ProfileTimeline.EvaluateCurve(original, 1, 10079) &&
            ProfileTimeline.EvaluateCurve(local, 3, 5000) == ProfileTimeline.EvaluateCurve(original, 3, 5000) &&
            ProfileTimeline.Evaluate(Track(limited with { Minute = 0 }), 2, 0) == 80,
            "A gradual temporary edit starts in its chapter and leaves both adjacent spline segments intact.");
        var gradual = first with { Chapter = 2, Minute = 60, Value = 90 };
        var ramp = book.WithProfileBaseline([first, first with { Chapter = 2 }, gradual, end]);
        var interrupt = limited with { Minute = 30, Step = true, Value = 0 };
        var unchanged = ProfileTimeline.Resolve(ramp, opening, "liv", "sol", "contempt");
        var interrupted = ProfileTimeline.Resolve(ramp, opening with { ProfileEdits = [interrupt] },
            "liv", "sol", "contempt");
        Check.That(ProfileTimeline.Evaluate(unchanged, 2, 29) > 40 &&
            ProfileTimeline.EvaluateCurve(interrupted, 2, 29) == ProfileTimeline.EvaluateCurve(unchanged, 2, 29) &&
            ProfileTimeline.Evaluate(interrupted, 2, 30) == 0 && ProfileTimeline.Evaluate(interrupted, 2, 60) == 0 &&
            ProfileTimeline.Evaluate(interrupted, 3, 0) == 70,
            "An abrupt chapter edit keeps the prior gradual approach and expires at the new chapter.");
        var carry = first with { Value = 90, Duration = ProfileDuration.FromHere };
        var superseded = version.WithProfileBaseline([first, end with { Chapter = 2, Value = 96, Step = true }]);
        var expired = alert with { ProfileEdits = [first], ProfileInfluences = [new("liv", "sol", Disabled: true)] };
        Check.That(ProfileTimeline.Reply(superseded, expired, "liv", "sol", false) == null &&
            ProfileTimeline.Reply(superseded, expired with { ProfileInfluences = [new("liv", "sol")] },
                "liv", "sol", false) == SocialDecision.Decline,
            "The next manuscript point restores the original dialogue policy unless baseline influence is enabled.");
        var changed = Track(carry, limited with { Minute = 0 }, end with { Chapter = 4, Value = 15, Step = true });
        Check.That(ProfileTimeline.Evaluate(changed, 2, 0) == 80 && ProfileTimeline.Evaluate(changed, 3, 0) == 90 &&
            ProfileTimeline.Evaluate(changed, 4, 0) == 15 && ProfileTimeline.Evaluate(changed, 5, 0) == 95 &&
            ProfileTimeline.Evaluate(Track(carry with { Duration = ProfileDuration.UntilNextPoint }), 3, 0) == 70,
            "A standing adjustment survives temporary changes and yields to another explicit edit.");
        var trust = worked with { ProfileEdits = [carry with { Trait = "trust", Value = 40 }] };
        var afterWork = expired with { ProfileEdits = trust.ProfileEdits!.Select(p =>
            p with { Duration = ProfileDuration.UntilNextPoint }).ToArray() };
        var reset = book.WithProfileBaseline([new("liv", "sol", "trust", 2, 0, 98, true)]);
        Check.That(ProfileTimeline.Resolve(reset, afterWork, "liv", "sol", "trust").Count == 3 &&
            ProfileTimeline.Reply(reset, afterWork, "liv", "sol", false) == null,
            "An intervening trust receipt cannot activate a later manuscript reset in a private test.");
        Check.That(ProfileTimeline.Evaluate(ProfileTimeline.Resolve(book, trust, "liv", "sol", "trust"), 1, 20) == 45 &&
            ProfileTimeline.Reply(version, expired with { ProfileEdits = [limited with { Chapter = 1 }] },
                "liv", "sol", false) == null,
            "Real trust changes remain live and an expired edit cannot activate a private rating.");
        var dated = first with { Chapter = 32, ThroughChapter = 32 };
        var next = end with { Chapter = 33 };
        Check.That(ProfileTimeline.Evaluate([dated, next], 32, 5040) == 40 &&
            ProfileTimeline.Evaluate([dated, next with { Step = true }], 32, 5040) == 10 &&
            ProfileTimeline.Evaluate([dated, next with { Chapter = 34 }], 33, 100) == null,
            "Only a contiguous gradual transition connects through a chapter boundary.");
    }

    internal static void PublishedDialogue(BookEdition book)
    {
        var opening = new EditionOpening(book);
        Reading Start(string? scenario) => opening.Start(scenario);
        var candidates = ChapterReplay.Targets(book).Where(s => s.People.Any(p => p.CanConverse && p.HearsSpeech))
            .OrderByDescending(s => s.People.Any(p => book.ProfileBaseline.Contains((p.Id, s.ViewpointId, "contempt"))))
            .ThenBy(s => s.Chapter).Take(4);
        foreach (var scene in candidates)
        {
            if (ChapterReplay.Plan(book, scene.Chapter, scene.ViewpointId, Start, default) is not { } route) continue;
            var state = route.Actions.Aggregate(Start(route.ScenarioId), (run, id) => StoryEngine.Apply(book, run, id));
            var menu = StoryEngine.Available(book, state);
            if (menu.FirstOrDefault(a => a.Interaction is { Mode.Signal: false }) is not { Interaction: { } speech } action)
                continue;
            Reading Score(int value) => state with
            {
                ProfileInfluences = [new(speech.Target, null, true), new(speech.Target, scene.ViewpointId, true)],
                ProfileEdits = [new(speech.Target, scene.ViewpointId, "dismissiveness", scene.Chapter,
                    ProfileTimeline.Elapsed(book, state), value, true)]
            };
            var frank = Score(95);
            var selected = StoryEngine.Apply(book, frank, action.Id);
            var typed = CharacterDialogue.Speak(book, frank, speech.Target, speech.Words, null, speech.Mode.Id).State;
            Check.That(SocialDynamics.Transcript(selected) is { DeliberateReply: true, Response: "refused" } answer &&
                SocialDynamics.Transcript(typed)?.Detail == answer.Detail &&
                SocialDynamics.Transcript(StoryEngine.Apply(book, Score(0) with { ProfileEdits = null }, action.Id))?.Detail != answer.Detail &&
                SocialDynamics.Transcript(StoryEngine.Apply(book, Score(0), action.Id))?.Detail != answer.Detail &&
                selected.Facts.SequenceEqual(typed.Facts) && selected.CharacterBeliefs.SequenceEqual(typed.CharacterBeliefs) &&
                !answer.Detail!.Contains("95%"),
                "A current edition's eligible conversation uses the adjusted response on both delivery paths.");
            Console.WriteLine($"{book.Title} {book.Edition} · Chapter {scene.Chapter}, {scene.ViewpointName}, " +
                $"format {book.FormatVersion} · compared edited and unedited dialogue after {state.Revision} turns.");
            return;
        }
        throw new InvalidOperationException($"No reachable voluntary conversation found in {book.Title}.");
    }

    private static void Curve()
    {
        static ProfilePoint Point(int chapter, int minute, int value, bool step = false) =>
            new("liv", null, "strength", chapter, minute, value, step);
        ProfilePoint[] track = [
            Point(1, 10, 0), Point(1, 15, 70), Point(3, 0, 83), Point(3, 1, 97),
            Point(3, 45, 10, true), Point(3, 105, 80) with { ThroughChapter = 3 }, Point(6, 0, 5)
        ];
        Check.That(ProfileTimeline.Evaluate(track, 1, 9) == null && ProfileTimeline.Evaluate(track, 1, 10) == 0 &&
            ProfileTimeline.Evaluate(track, 3, 44) == 97 && ProfileTimeline.Evaluate(track, 3, 45) == 10 &&
            ProfileTimeline.Evaluate(track, 3, 75) == 45 && ProfileTimeline.Evaluate(track, 4, 0) == null &&
            ProfileTimeline.Evaluate(track, 6, 0) == 5,
            "No fabricated starting value, anticipation of an event or carry across an uncited gap.");
        double last = 0;
        const int span = ProfileTimeline.MinutesPerChapter;
        for (int time = span + 10; time <= 3 * span + 1; time++)
        {
            double value = ProfileTimeline.EvaluateCurve(track, time / span, time % span)!.Value;
            Check.That(value >= last && value <= 97, "A steep rise at an unevenly spaced knot must remain monotone.");
            last = value;
        }
    }

    private static void Dialogue(BookEdition book, Reading opening)
    {
        var edit = new ProfilePoint("liv", "sol", "contempt", 1, 0, 92);
        var isolated = opening with { ProfileInfluences = [new("liv", "sol", Disabled: true)] };
        Reading Tune(params ProfilePoint[] points) => isolated with { ProfileEdits = points };
        SocialChange? Ask(Reading state, string words = "What about the winch?") =>
            SocialDynamics.Transcript(CharacterDialogue.Speak(book, state, "liv", words, null).State);
        var active = Tune(edit);
        var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(active))!;
        var answer = Ask(restored);
        var savedAnswer = JsonSerializer.Deserialize<SocialChange>(JsonSerializer.Serialize(answer));
        var evidence = Ask(restored, "Can you show me any evidence?");
        var danger = Ask(restored, "Would it be safe to go on?");
        var rank = Ask(restored, "Who put you in charge?");
        Check.That(new[] { evidence, danger, rank }.All(r => r?.Response == "refused") &&
            new[] { evidence, danger, rank }.DistinctBy(r => r?.Detail).Count() == 3 &&
            Ask(restored, "Have you finished reading the proof?")?.Detail == answer?.Detail,
            "The same refusal can address different concerns. A printer's proof is not a request for evidence.");
        Check.That(savedAnswer?.ProfileReaction is { Rule: "dismiss", Pressure: false,
                Factors: [{ Trait: "contempt", Value: 92, Directed: true }] } &&
            Ask(isolated)?.ProfileReaction == null &&
            Ask(Tune(edit with { Trait = "quickTemper", TargetId = null }), "I order you to leave.")?.ProfileReaction
                is { Rule: "snap", Pressure: true, Factors: [{ Trait: "quickTemper", Directed: false }] },
            "The saved profile record includes the decisive factors and actual pressure only for an applied rule.");
        var cold = Tune(edit with { Trait = "cruelty" }, edit with { Trait = "compassion", Value = 10 });
        var appeal = Ask(cold, "Can you help me?");
        Check.That(appeal is { Response: "refused", ProfileReaction: { Rule: "rebuff", Factors.Count: 2 } } &&
            Ask(cold)?.ProfileReaction == null &&
            Ask(Tune(edit with { Trait = "sadism" }), "Can you help me?")?.ProfileReaction == null &&
            Ask(Tune(edit, edit with { Trait = "manipulation" }))?.ProfileReaction is { Rule: "deflect" } &&
            Ask(Tune(edit with { Trait = "jealousy" }, edit with { Trait = "attraction" }))?.ProfileReaction
                is { Rule: "mixed" } &&
            Ask(Tune(edit with { Trait = "resentment" }, edit with { Trait = "forgiveness" }))?.ProfileReaction
                is { Rule: "repair" },
            "Signals interact only in context. A request for help differs from a neutral question.");
        var menu = StoryEngine.Available(book, active);
        var selected = menu.Single(a => a.Interaction?.Target == "liv");
        var chosen = StoryEngine.Apply(book, active, selected.Id);
        var enabled = opening with { ProfileInfluences = [new("liv", "sol")] };
        Check.That(Ask(enabled)?.Response == "refused" &&
            ProfileTimeline.Explain(book, enabled, "liv", "sol")?.Contains("98%") == true &&
            Ask(enabled with { ProfileInfluences = [new("liv", null, Disabled: true)] })?.Response == "refused" &&
            Ask(opening)?.Response == "refused" &&
            Ask(enabled with { ProfileEdits = [edit with { Value = 0 }] })?.Response == "inviting" &&
            Ask(Tune(edit with { TargetId = null, Trait = "haughtiness" },
                edit with { Trait = "haughtiness", Value = 0 }))?.Response == "inviting",
            "The baseline is active for new and existing readings. A scope switch affects only that direction.");
        Check.That(Ask(isolated)?.Response == "inviting" && answer?.Response == "refused" &&
            SocialDynamics.Transcript(chosen)?.Detail == answer.Detail &&
            ProfileTimeline.Explain(book, restored, "liv", "sol")?.Contains("refusal") == true &&
            !JsonSerializer.Serialize(book).Contains("Private interpretation") &&
            !answer.Detail!.Contains("contempt") && !answer.Detail.Contains("92") &&
            menu.Select(a => a.Id).SequenceEqual(StoryEngine.Available(book, opening).Select(a => a.Id)) &&
            chosen.Facts.SequenceEqual(opening.Facts) && chosen.CharacterBeliefs.SequenceEqual(opening.CharacterBeliefs),
            "An isolated edit survives reload and shapes the delivered answer without changing permissions or revealing scores.");
        Check.That(Ask(Tune(edit with { Value = 0 }))?.Response == "inviting" &&
            Ask(Tune(edit with { ActorId = "sol", TargetId = "liv" }))?.Response == "inviting" &&
            Ask(Tune(edit with { Minute = 1, Step = true }))?.Response == "inviting" &&
            Ask(Tune(edit with { TargetId = null, Trait = "beauty" }))?.Response == "inviting" &&
            Ask(Tune(edit with { TargetId = null, Trait = "anger" }))?.Response == "refused" &&
            Ask(Tune(edit with { TargetId = null, Trait = "quickTemper" }), "I order you to leave.")?.Response == "decline" &&
            Ask(active with { Directives = [new(0, "sol", "freedom", "faithful")] })?.DeliberateReply != true,
            "Only current, relevant edits can colour a voluntary exchange. A quick temper reacts to pressure.");
        var hot = edit with { TargetId = null, Trait = "anger" };
        SocialDecision? Mood(params ProfilePoint[] points) =>
            ProfileTimeline.Reply(book, Tune(points), "liv", "sol", false);
        Check.That(Mood(hot) == SocialDecision.Decline &&
            Mood(hot, hot with { Trait = "selfControl" }) == SocialDecision.Clarify &&
            Mood(edit, edit with { Trait = "trust" }) == SocialDecision.WeighRisk &&
            Mood(edit with { Value = 66 }) == null &&
            Mood(edit with { Value = 66 }, edit with { Trait = "dismissiveness", Value = 68 }) == SocialDecision.Decline,
            "Restraint moderates anger, mixed feelings invite caution and two independent signals can reinforce a dismissal.");

        var cautious = book.WithAuthorProfiles([edit with { Trait = "trust", Value = 70, Step = true }]);
        var positive = StoryEngine.Apply(cautious, opening, "b6");
        var negative = StoryEngine.Apply(cautious, opening, "j2");
        SocialChange? NextAnswer(Reading state) =>
            SocialDynamics.Transcript(CharacterDialogue.Speak(cautious, state, "liv", "What about the winch?", null).State);
        Check.That(ProfileTimeline.Active(cautious, positive, "liv", "sol").Directed("trust") == 75 &&
            ProfileTimeline.Active(cautious, negative, "liv", "sol").Directed("trust") == 65 &&
            NextAnswer(positive)?.Response == "clarifying" && NextAnswer(negative)?.Response == "refused" &&
            NextAnswer(opening)?.Response == "refused",
            "The same question receives a different answer after a witnessed decision, with no editor or model call.");
    }

    private static BookEdition Quarry() => new()
    {
        FormatVersion = BookEdition.DeliberationFormat, Id = "quarry", Title = "The quarry", Edition = "1.0",
        Description = "A quarry shift.", Author = "Author", Cover = "cover.jpg", StartScene = "x2",
        NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet" },
        IncidentalPolicy = new(),
        Characters = [new() { Id = "sol", Name = "Sol" }, new() { Id = "liv", Name = "Liv" }],
        Scenarios = [new() { Id = "shift", Scene = "x2", Title = "First shift", StartMinute = 420 }],
        Scenes = [
            new() {
                Id = "x2", Chapter = 1, Title = "Stone", Location = "Quarry", ViewpointId = "sol",
                ViewpointName = "Sol", Passage = "Liv stands beside the winch.",
                People = [new() { Id = "liv", Name = "Liv", CanConverse = true, HearsSpeech = true,
                    ObservesActions = true, SubjectName = "Sol" }],
                ResponsePolicies = [new("liv", "sol", "support")],
                World = new() {
                    Body = new("worker", "Standing", 2, 8, [new("b6") { Effort = 2 }]),
                    Social = new() { Experiences = [
                        new("b6", "liv", "Sol lifts the stone.") { Trust = 1 },
                        new("j2", "liv", "Sol ignores the warning.") { Trust = -1 }
                    ] }
                },
                Actions = [
                    new() { Id = "b6", Label = "Lift the stone", Passage = "Sol lifts the stone.", Minutes = 20,
                        WitnessSummary = "Sol lifts the stone." },
                    new() { Id = "j2", Label = "Ignore the warning", Passage = "Sol ignores the warning.", Minutes = 20,
                        WitnessSummary = "Sol ignores the warning." },
                    new() { Id = "r3", Label = "Inspect the cable", Passage = "Sol steps closer.", Minutes = 30, To = "a8" },
                    new() { Id = "p4", Label = "Go home", Passage = "Sol leaves early.", To = "r5" }
                ]
            },
            new() {
                Id = "a8", Chapter = 2, Title = "Alarm", Location = "Quarry", ViewpointId = "sol",
                ViewpointName = "Sol", Passage = "The cable snaps. The alarm passes.",
                Actions = [new() { Id = "w3", Label = "Leave", Passage = "Sol leaves the quarry.", To = "r5" }]
            },
            new() { Id = "r5", Chapter = 3, Title = "Home", Location = "Hall", ViewpointId = "sol",
                ViewpointName = "Sol", Ending = true, Passage = "The hall is empty." }
        ]
    };
}
