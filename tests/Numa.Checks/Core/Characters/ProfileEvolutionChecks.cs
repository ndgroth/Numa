using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileEvolutionChecks
{
    internal static void Run()
    {
        var book = Harbour();
        var open = StoryEngine.Start(book);
        var trained = StoryEngine.Apply(book, open, "v2");
        var sailed = StoryEngine.Apply(book, trained, "a9");
        var skipped = StoryEngine.Apply(book, open, "a9");
        var later = StoryEngine.Apply(book, sailed, "g5");
        int? At(Reading state, string actor, string? target, string trait) =>
            ProfileTimeline.Evaluate(ProfileTimeline.Resolve(book, state, actor, target, trait),
                book.FindScene(state.SceneId)!.Chapter, ProfileTimeline.Elapsed(book, state));
        Check.That(At(trained, "sol", null, "attention") == 43 &&
            At(trained, "sol", null, "confidence") == 34 && At(trained, "sol", null, "recklessness") == 37 &&
            At(trained, "liv", "sol", "trust") == 60,
            "The completed check, real practice and witnessed action each count once.");
        var reversal = StoryEngine.Apply(book, trained, "d7");
        Check.That(At(reversal, "liv", "sol", "trust") == 55 &&
            ProfileTimeline.Evaluate(ProfileTimeline.Resolve(book, reversal, "liv", "sol", "trust"), 1, 10) == 60,
            "An opposing experience restores the earlier level without erasing the intermediate change.");
        Check.That(At(sailed, "sol", null, "attention") == 67 && At(sailed, "sol", null, "confidence") == 48 &&
            At(sailed, "liv", "sol", "trust") == 65 && At(skipped, "liv", "sol", "trust") == 60 &&
            At(skipped, "sol", null, "attention") == 65 && At(skipped, "sol", null, "confidence") == 45 &&
            At(later, "sol", null, "attention") == 65 && At(later, "liv", "sol", "trust") == 65,
            "Personal changes soften and lasting trust survives later anchors. A skipped decision contributes nothing.");
        var repeated = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(sailed))!;
        Check.That(ProfileTimeline.Resolve(book, repeated, "sol", null, "confidence").SequenceEqual(
            ProfileTimeline.Resolve(book, sailed, "sol", null, "confidence")) &&
            ProfileTimeline.Evaluate(ProfileTimeline.Resolve(book, later, "sol", null, "attention"), 1, 10) == 43 &&
            At(StoryEngine.Start(book), "sol", null, "attention") == 40 &&
            At(sailed with { ProfileEdits = [new("liv", "sol", "trust", 2, 0, 0, true)] }, "liv", "sol", "trust") == 0,
            "A reload reconstructs the same changes, another reading remains independent and an explicit score wins.");

        var forced = trained with { Turns = [trained.Turns[0] with
        {
            Participation = new("sol", new("liv", "sailing", "at the pier"), "imposed", null, null, null)
        }] };
        Check.That(At(forced, "sol", null, "attention") == 40 && At(forced, "sol", null, "confidence") == 30 &&
            At(trained with { CharacterMemories = [] }, "liv", "sol", "trust") == 55,
            "An imposed act supplies no voluntary practice and an unwitnessed choice cannot generate a reaction.");
        var observed = SceneObservation.TryObserve(book, new(), open, "look around")!.Value.State;
        var again = SceneObservation.TryObserve(book, new(), observed, "look around")!.Value.State;
        var priorFormat = observed with { Turns = [observed.Turns[0] with { ObservedSurroundings = false }] };
        var considered = StoryEngine.RecordDetour(book, open, "Check the lines before sailing",
            "Sol considers checking the lines.", remember: true);
        Check.That(observed.Turns[0].ObservedSurroundings && At(observed, "sol", null, "attention") == 42 &&
            At(again, "sol", null, "attention") == 42 &&
            At(JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(observed))!, "sol", null, "attention") == 42 &&
            !JsonSerializer.Serialize(priorFormat).Contains("ObservedSurroundings") &&
            At(priorFormat, "sol", null, "attention") == 40 && At(considered, "sol", null, "attention") == 40 &&
            At(StoryEngine.Apply(book, open, "q7"), "sol", null, "attention") == 43,
            "An actual custom observation or edition-wide check counts. A menu, repeated survey, old unlabeled turn or imagined detour does not.");
        var menu = StoryEngine.Available(book, open).Single(a => a.Interaction?.Target == "liv");
        var chosen = StoryEngine.Apply(book, open, menu.Id);
        var typed = CharacterDialogue.Speak(book, open, "liv", menu.Interaction!.Words, null).State;
        Check.That(At(chosen, "sol", null, "curiosity") == 52 && At(typed, "sol", null, "curiosity") == 52,
            "A spoken question counts once through either delivery path.");
        var threat = CharacterDialogue.Speak(book, open, "liv", "I will hurt you.", null).State;
        var apology = CharacterDialogue.Speak(book, threat, "liv", "I am sorry.", null).State;
        var unheard = threat with
        {
            CharacterMemories = threat.CharacterMemories.Where(m => m.Kind != "heard-from" || m.CharacterId != "liv").ToList()
        };
        Check.That(At(threat, "sol", "liv", "coerciveness") == 26 && At(threat, "liv", "sol", "respect") == 36 &&
            At(threat, "liv", "sol", "trust") == 50 && At(threat, "liv", "sol", "coerciveness") == null &&
            At(unheard, "sol", "liv", "coerciveness") == 20 && At(unheard, "liv", "sol", "respect") == 40 &&
            At(unheard, "liv", "sol", "trust") == 55 && At(apology, "sol", "liv", "respect") == 43 &&
            At(apology, "liv", "sol", "forgiveness") == null,
            "A delivered threat affects this pair, a spoken apology does not prove acceptance, and trust is not deducted twice.");
        EditOrder(book, open, threat);
        Memory(book, open, trained, later);
        Acknowledgement();
        Console.WriteLine("Passed private profile evolution, persistence, repair, pressure, practice and chapter recovery.");
    }

    private static void EditOrder(BookEdition book, Reading open, Reading threat)
    {
        int? Score(Reading state) => ProfileTimeline.Active(book, state, "sol", "liv").Directed("coerciveness");
        var edit = new ProfilePoint("sol", "liv", "coerciveness", 1, 0, 70, true);
        var earlier = threat with { ProfileEdits = [edit with { EditRevision = open.Revision }] };
        var later = threat with { ProfileEdits = [edit with { EditRevision = threat.Revision }] };
        var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(earlier))!;
        Check.That(open.Minute == threat.Minute && Score(earlier) == 76 && Score(restored) == 76 && Score(later) == 70 &&
            Score(threat with { ProfileEdits = [edit] }) == 70 && Score(open with { ProfileEdits = later.ProfileEdits }) == 20 &&
            ProfileTimeline.BeforeExperience(book, earlier, "sol", "liv", "coerciveness") == 70,
            "The same-minute encounter affects an earlier edit only. Legacy edits keep priority and a fork excludes a later edit.");
        var capped = threat with { ProfileEdits = [edit with { EditRevision = 0, Value = 99 }] };
        Check.That(Score(capped) == 100 && ProfileTimeline.BeforeExperience(book, capped, "sol", "liv", "coerciveness") == 99,
            "Observed impact respects the scale even when the incoming shift is larger.");
        var broken = threat with { Turns = [threat.Turns[0] with { SceneId = "h6" }] };
        Check.That(Score(broken) == 20, "A detached turn cannot provide evidence for another ending of the same route.");
    }

    private static void Memory(BookEdition book, Reading open, Reading trained, Reading later)
    {
        var twice = StoryEngine.Apply(book, trained, "v2");
        var returned = StoryEngine.Apply(book, StoryEngine.Apply(book, twice, "a9"), "g5");
        Check.That(ProfileTimeline.Active(book, later, "sol").Personal("confidence") == 45 &&
            ProfileTimeline.Active(book, returned, "sol").Personal("confidence") == 46 &&
            ProfileTimeline.Evaluate(ProfileTimeline.Resolve(book, returned, "sol", null, "confidence"), 3, 0) == 45,
            "Two distinct practice sessions leave a small lasting change after the temporary gain fades.");
        var startle = StoryEngine.Apply(book, open, "y6");
        var settled = StoryEngine.Apply(book, StoryEngine.Apply(book, startle, "k8"), "k8");
        var feeling = ProfileTimeline.Resolve(book, settled, "liv", null, "anger");
        Check.That(ProfileTimeline.Evaluate(feeling, 1, 0) == 32 && ProfileTimeline.Evaluate(feeling, 1, 15) == 26 &&
            ProfileTimeline.Evaluate(feeling, 1, 30) == 20 &&
            ProfileTimeline.Active(book, settled with { CharacterMemories = [] }, "liv").Personal("anger") == 20 &&
            ProfileTimeline.Active(book, startle with { CharacterMemories = [] }, "liv").Personal("anger") == 20 &&
            feeling.All(p => p.Evidence?.Contains("The broken bowline") != true),
            "A received emotional event fades in story minutes. No private memory appears in the explanation.");

        var temporary = new ProfilePoint("sol", null, "attention", 1, 10, 70, true,
            Duration: ProfileDuration.ChapterOnly, EditRevision: trained.Revision);
        var edited = trained with { ProfileEdits = [temporary] };
        var next = StoryEngine.Apply(book, edited, "a9");
        Check.That(ProfileTimeline.Active(book, edited, "sol").Personal("attention") == 70 &&
            ProfileTimeline.Active(book, next, "sol").Personal("attention") == 67,
            "A temporary test suppresses an earlier change in its chapter only. The standing history carries on.");

        var origin = new ProfilePoint("sol", null, "attention", 1, 0, 10);
        var curved = book.WithProfileBaseline([origin, origin with { Minute = 60, Value = 90 }])
            .WithAuthorProfiles([temporary with { Minute = 30, EditRevision = null }]);
        var withLaterEdit = trained with { ProfileEdits = [origin with { Chapter = 4, Value = 80, Step = true }] };
        var original = ProfileTimeline.Resolve(curved, open, "sol", null, "attention");
        var adjusted = ProfileTimeline.Resolve(curved, withLaterEdit, "sol", null, "attention");
        Check.That(ProfileTimeline.EvaluateCurve(adjusted, 1, 9) == ProfileTimeline.EvaluateCurve(original, 1, 9) &&
            ProfileTimeline.Evaluate(adjusted, 1, 10) == ProfileTimeline.Evaluate(original, 1, 10) + 3 &&
            ProfileTimeline.Evaluate(adjusted, 1, 30) == 70,
            "The original spline survives a private adjustment over an author window until the actual practice turn.");
    }

    private static void Acknowledgement()
    {
        var book = new BookEdition
        {
            Id = "studio", Edition = "1.0", AllowIncidentalItems = true,
            Scenes = [new() {
                Id = "desk", Chapter = 1, Location = "Studio", Title = "Drawing", ViewpointId = "ada",
                People = [new() { Id = "liv", Name = "Liv", SubjectName = "Ada", Agency = new("accept", "lend"),
                    ObservesActions = true, GuardedItems = ["chalk"], NoticesPickup = true,
                    PickupReaction = "Liv covers the chalk.", LaterBehavior = "Liv keeps it close." }],
                IncidentalItems = ["chalk"], Possessions = [new("chalk-stub", "chalk", "liv")],
                Actions = [new() { Id = "r4", Label = "Leave", Passage = "Ada leaves.", To = "end" }]
            }, new() { Id = "end", Chapter = 2, Ending = true, ViewpointId = "ada", Passage = "The gate closes." }]
        }.WithProfileBaseline([new("liv", "ada", "respect", 1, 0, 60)]);
        var open = new Reading { Id = Guid.NewGuid(), BookId = book.Id, Edition = book.Edition, SceneId = "desk",
            PersonalItems = [new(Guid.NewGuid(), "chalk", "liv", "desk", OriginalOwnerId: "liv") { SourceId = "chalk-stub" }] };
        var caught = IncidentalActions.PickUp(book, open, new("chalk", null)).State;
        var apology = StoryEngine.ResolveCustom(book, caught, "apologize to Liv")!;
        var heard = StoryEngine.Apply(book, caught, apology);
        Check.That(ProfileTimeline.Active(book, caught, "liv", "ada").Directed("respect") == 56 &&
            ProfileTimeline.Active(book, heard, "liv", "ada").Directed("respect") == 58 &&
            ProfileTimeline.Active(book, heard, "liv", "ada").Directed("forgiveness") == 65,
            "Acknowledging an apology after a specific incident partly restores that listener's respect.");
    }

    private static BookEdition Harbour() => new BookEdition
    {
        FormatVersion = BookEdition.DeliberationFormat, Id = "boat", Title = "The crossing", Edition = "1.0",
        Description = "A short sail.", Author = "Author", Cover = "cover.jpg", StartScene = "x2",
        NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet" },
        IncidentalPolicy = new(),
        Characters = [new() { Id = "sol", Name = "Sol" }, new() { Id = "liv", Name = "Liv" }],
        Rules = [new() { Scenes = ["x2"], Action = new() {
            Id = "q7", Label = "Verify the tide", Passage = "Sol verifies the tide.", Minutes = 1 } }],
        Scenes = [
            new() {
                Id = "x2", Chapter = 1, Title = "Rigging", Location = "Pier", ViewpointId = "sol",
                ViewpointName = "Sol", Passage = "Liv stands beside Sol on the pier.",
                People = [new() { Id = "liv", Name = "Liv", CanConverse = true, HearsSpeech = true,
                    ObservesActions = true, SubjectName = "Sol" }],
                World = new() {
                    Development = [new("rig", "confidence", "The lines are unfamiliar.", "The lines feel familiar.")
                        { Initial = 2, Threshold = 5, Experiences = [new("v2", 1)] }],
                    Social = new() { Experiences = [new("v2", "liv", "Sol checks the lines.") { Trust = 1 },
                        new("d7", "liv", "Sol overlooks a frayed knot.") { Trust = -1 }] }
                },
                Actions = [
                    new() { Id = "v2", Label = "Check the lines before sailing", Passage = "Sol checks the lines.", Minutes = 10,
                        WitnessSummary = "Sol checks the lines." },
                    new() { Id = "d7", Label = "Pass over the knot", Passage = "Sol overlooks a frayed knot.", Minutes = 2,
                        WitnessSummary = "Sol overlooks a frayed knot." },
                    new() { Id = "y6", Label = "Release the line", Passage = "The knot breaks.",
                        EmotionalEffect = new("liv", "Angry", "The broken bowline reminds me of the wreck.", "Liv steps away.") },
                    new() { Id = "k8", Label = "Coil the spare rope", Passage = "Sol coils a length of rope.", Minutes = 15 },
                    new() { Id = "a9", Label = "Set sail", Passage = "Sol leaves the pier.", To = "h6", Minutes = 3 }
                ]
            },
            new() { Id = "h6", Chapter = 2, Title = "Wind", Location = "Bay", ViewpointId = "sol", ViewpointName = "Sol",
                Passage = "The wind fills the sail.", Actions = [
                    new() { Id = "g5", Label = "Return home", Passage = "Sol returns home.", To = "w3" }] },
            new() { Id = "w3", Chapter = 9, Title = "Home", Location = "Hall", ViewpointId = "sol",
                ViewpointName = "Sol", Ending = true, Passage = "The hall is empty." }
        ]
    }.WithProfileBaseline([
        new("sol", null, "attention", 1, 0, 40, true), new("sol", null, "attention", 2, 0, 65, true),
        new("sol", null, "confidence", 1, 0, 30, true), new("sol", null, "confidence", 2, 0, 45, true),
        new("sol", null, "recklessness", 1, 0, 40, true), new("sol", null, "curiosity", 1, 0, 50, true),
        new("liv", "sol", "trust", 1, 0, 55, true), new("liv", "sol", "trust", 2, 0, 60, true),
        new("sol", "liv", "coerciveness", 1, 0, 20, true),
        new("liv", null, "anger", 1, 0, 20, true),
        new("liv", "sol", "respect", 1, 0, 40, true), new("sol", "liv", "respect", 1, 0, 40, true)
    ]);
}
