using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class TurningPointChecks
{
    internal static void Run()
    {
        var book = Ridge();
        var opening = StoryEngine.Start(book);
        var arrived = StoryEngine.Apply(book, opening, "x1");
        Reading Say(Reading at, string words) => CharacterDialogue.Speak(book, at, "len", words, null).State;
        var first = Say(arrived, "I insist.");
        var twice = Say(first, "I insist.");
        var late = StoryEngine.Apply(book, twice, "l9");
        int? Respect(BookEdition b, Reading state) => ProfileTimeline.Active(b, state, "len", "ida").Directed("respect");
        IReadOnlyList<ProfileTurningPoint> Events(Reading state) => ProfileTimeline.TurningPoints(book, state, "len", "ida");
        var reloaded = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(late))!;
        Check.That(Events(first).Count == 0 && Events(late) is
                [{ Kind: "pressure", Chapter: 1, Minute: 3, Revision: 3, Change: < 0 }] &&
            Respect(book, late) < 60 && Respect(book, late) == Respect(book, reloaded) &&
            Events(reloaded).SequenceEqual(Events(late)) &&
            ProfileTimeline.Episodes(book, late, "len", "ida").Any(e => e.Revision == 3 && e.Strength >= 45) &&
            ProfileTimeline.Evaluate(ProfileTimeline.Resolve(book, late, "len", "ida", "respect"), 1, 2) == 60 &&
            ProfileTimeline.TurningPoints(book, late, "ida", "len").Count == 0 &&
            ProfileTimeline.TurningPoints(book, late, "ori").Count == 0 &&
            ProfileTimeline.Active(book, late, "len", "ida").Directed("affection") == null,
            "Repeated direct pressure leaves a directional, forward-only change beyond the ordinary recovery period.");

        var trusted = book.WithAuthorProfiles([new("len", "ida", "trust", 1, 0, 88, true)]);
        var threat = Say(arrived, "I will hurt you.");
        var later = StoryEngine.Apply(book, threat, "l9");
        var history = ProfileTimeline.TurningPoints(trusted, later, "len");
        Check.That(Events(threat).Count == 0 && history is [{ Kind: "betrayal", Revision: 2, TargetId: "ida" }] &&
            Respect(trusted, later) < Respect(book, later) && Respect(book, later) == 60 &&
            !JsonSerializer.Serialize(history).Contains("hurt you", StringComparison.Ordinal),
            "A trusted betrayal is different from the same words from a stranger. No utterance enters the explanation.");
        var withdrew = Say(threat, "I take that back.");
        var repaired = StoryEngine.Apply(book, withdrew, "l9");
        Check.That(ProfileTimeline.Journey(trusted,later,"len","ida") is {Course:"unsettled",OpenIncidents:1} &&
            ProfileTimeline.Journey(trusted,repaired,"len","ida") is {Course:"pressure withdrawn",OpenIncidents:0,
                Delivery:not null,TurningPoints:[2,3]} && ProfileTimeline.Journey(trusted,later,"ida","len")==null,
            "The same respect rating after a withdrawal must preserve the direction and history of the breach.");
        Check.That(ProfileTimeline.TurningPoints(trusted, repaired, "len") is
                [{ Kind: "relief", Change: > 0 }, { Kind: "betrayal" }] && Respect(trusted, repaired) == 60 &&
            ProfileTimeline.TurningPoints(trusted, Say(threat, "I am sorry."), "len").Count == 1,
            "An evidenced withdrawal reverses the linked pressure. Apologizing alone is not acceptance.");
        var reversed = Say(StoryEngine.Apply(book, arrived, "y3"), "I will hurt you.");
        Check.That(Events(reversed) is [{ Kind: "reversal", Change: < 0 }] &&
            Events(reversed with { CharacterMemories = reversed.CharacterMemories
                .Where(m => m.Kind != "witnessed-action").ToList() }).Count == 0,
            "Only a genuinely witnessed supportive decision establishes a reversal.");

        var edited = new ProfilePoint("len", "ida", "respect", 1, 3, 83, true, EditRevision: threat.Revision);
        Check.That(Respect(trusted, threat with { ProfileEdits = [edited] }) == 83 &&
            Respect(trusted, threat with { ProfileEdits = [edited with { EditRevision = 1 }] }) < 83 &&
            Respect(book.WithAuthorProfiles([new("len", "ida", "respect", 17, 0, 81, true)]), late) == 81 &&
            ProfileTimeline.TurningPoints(book, threat with { ProfileEdits = [edited with { Trait = "trust" }] }, "len").Count == 0 &&
            ProfileTimeline.TurningPoints(book.WithAuthorProfiles([new("len", "ida", "trust", 17, 0, 99)]), later, "len").Count == 0,
            "Same-minute adjustments respect revision order. Future trust cannot supply a past betrayal.");
        var absent = twice with { CharacterMemories = twice.CharacterMemories
            .Where(m => m.Revision != 2 || m.Kind != "heard-from" || m.CharacterId != "len").ToList() };
        var rumour = twice with { CharacterMemories = twice.CharacterMemories.Select(m =>
            m.Revision == 2 && m.Kind == "heard-from" ? m with { ReportedBy = "ori" } : m).ToList() };
        var mask = twice with { ExperienceHistory = [
            new(0, 0, "room", "len", "identity", "identity", "alias", "Visitor") { SubjectId = "ida" }] };
        var forced = twice with { Turns = [twice.Turns[0], twice.Turns[1] with
            { Participation = new("ida", new("len", "work", "at the forge"), "imposed", null, null, null) }, twice.Turns[2]] };
        var detached = twice with { Turns = [twice.Turns[0], twice.Turns[1] with { SceneId = "later" }, twice.Turns[2]] };
        var replaced = book.WithProfileIdentities(new Dictionary<string, IReadOnlyDictionary<int, string>>
            { ["len"] = new Dictionary<int, string> { [1] = "first", [17] = "second" } });
        Check.That(new[] { absent, rumour, mask, forced, detached, arrived }.All(s => Events(s).Count == 0) &&
            ProfileTimeline.TurningPoints(replaced, late, "len").Count == 0 &&
            Events(late with { Edition = "other" }).Count == 0 &&
            ProfileTimeline.Active(book, late with { ProfileInfluences = [new("len", "ida", true)] }, "len", "ida")
                .Directed("respect") == null,
            "A skipped, reported, imposed, masked or detached exchange earns nothing. A replacement inherits nothing.");

        var spent = StoryEngine.Apply(book, opening, "v5");
        var rested = StoryEngine.Apply(book, spent, "z8");
        Check.That(ProfileTimeline.TurningPoints(book, rested, "ida") is [
                { Kind: "recovery", Trait: "energy", Change: 100 }, { Kind: "shock", Trait: "energy", Change: -100 }] &&
            ProfileTimeline.TurningPoints(book, rested with { BodyHistory = [] }, "ida").Count == 0 &&
            ProfileTimeline.Active(book, spent, "ida").Personal("energy") == 0 &&
            ProfileTimeline.Active(book, rested, "ida").Personal("energy") == 100 &&
            ProfileTimeline.Active(book, rested, "ida").Personal("pain") == null,
            "The exact body limit and recovery use the recorded effort without inferring pain.");
        AcknowledgedRepair();
        PhysicalStep();
        VerifyAccount();
        Console.WriteLine("Passed lasting pressure, trust, repair, recovery, timing and private turning points.");
    }

    private static void VerifyAccount()
    {
        var book = Ridge().WithAuthorProfiles([new("ida", "len", "trust", 1, 0, 90, true),
            new("ida", "len", "respect", 1, 0, 70, true)]);
        const string early = "The ferry is early.", late = "The ferry is late.";
        book.Scenes[0].Actions.AddRange([
            new() { Id = "w4", Label = "Ask for the crossing", Passage = early,
                Account = new("len", "crossing", early, "observed") { HeardBy = ["ida"], ValidForMinutes = 2 } },
            new() { Id = "s7", Label = "Read the timetable", Passage = late,
                Account = new("ida", "crossing", late, "observed") }
        ]);
        var start = StoryEngine.Start(book);
        var heard = StoryEngine.Apply(book, start, "w4");
        var verified = StoryEngine.Apply(book, heard, "s7");
        var expired = StoryEngine.Apply(book, StoryEngine.Apply(book, heard, "x1"), "s7");
        Check.That(ProfileTimeline.TurningPoints(book, heard, "ida", "len").Count == 0 &&
            ProfileTimeline.TurningPoints(book, verified, "ida", "len") is [{ Kind: "revelation", Change: < 0 }] &&
            ProfileTimeline.Active(book, verified, "ida", "len").Directed("respect") < 70 &&
            ProfileTimeline.TurningPoints(book, expired, "ida", "len").Count == 0 &&
            ProfileTimeline.TurningPoints(book, verified, "ori", "len").Count == 0 &&
            ProfileTimeline.Active(book, verified, "len", "ida").Directed("deception") == null,
            "A listener can re-evaluate a trusted source after an independent, timely check without inferring dishonesty.");
    }

    private static void PhysicalStep()
    {
        const string text = "Ida feels no pain. Two minutes later a sudden spasm leaves her in agony.";
        var book = Ridge(text).WithProfileBaseline([new("ida", null, "pain", 1, 0, 0, true, text, "room"),
            new("ida", null, "pain", 1, 2, 100, true, text, "room")]);
        var step = StoryEngine.Apply(book, StoryEngine.Start(book), "x1");
        var read = step with { Turns = [step.Turns[0] with { ObservedPassage = true }] };
        var curve = ProfileTimeline.Resolve(book, read, "ida", null, "pain");
        Check.That(ProfileTimeline.TurningPoints(book, step, "ida").Count == 0 &&
            ProfileTimeline.TurningPoints(book, read, "ida") is [{ Kind: "shock", Minute: 2, Change: 100 }] &&
            ProfileTimeline.Evaluate(curve, 1, 1) == 0 && ProfileTimeline.Evaluate(curve, 1, 2) == 100 &&
            ProfileTimeline.Active(book, read, "ida").Personal("fear") == null,
            "A witnessed physical step is recorded at the actual minute and grants no unexpressed emotion.");
        var partial = book.WithProfileBaseline([new("ida", null, "mobility", 1, 0, 85, true, SceneId: "room"),
            new("ida", null, "mobility", 1, 2, 30, true, SceneId: "room"),
            new("ida", null, "mobility", 1, 5, 95, true, SceneId: "room")]);
        Check.That(ProfileTimeline.TurningPoints(partial, read, "ida") is
                [{ Kind: "shock", Minute: 2, Trait: "mobility", Change: -55 }] &&
            ProfileTimeline.Active(partial, read, "ida").Personal("mobility") == 30,
            "A partial loss survives removal of editorial text, with no second application or future recovery.");
    }

    private static void AcknowledgedRepair()
    {
        var book = new BookEdition
        {
            Id = "studio", Edition = "1.0", AllowIncidentalItems = true,
            Scenes = [
                new() { Id = "desk", Chapter = 1, Location = "Studio", Title = "Drawing", ViewpointId = "ida",
                    People = [new() { Id = "len", Name = "Len", SubjectName = "Ida", Agency = new("accept", "lend"),
                        ObservesActions = true, GuardedItems = ["chalk"], NoticesPickup = true,
                        PickupReaction = "Len covers the chalk.", LaterBehavior = "Len keeps it close." }],
                    IncidentalItems = ["chalk"], Possessions = [new("chalk-stub", "chalk", "len")],
                    Actions = [new() { Id = "p4", Label = "Leave", Passage = "Ida leaves.", Minutes = 24 * 1440, To = "end" }] },
                new() { Id = "end", Chapter = 15, Ending = true, ViewpointId = "ida", Passage = "The gate closes." }]
        }.WithProfileBaseline([new("len", "ida", "respect", 1, 0, 60), new("len", "ida", "trust", 1, 0, 90)]);
        var start = new Reading { Id = Guid.NewGuid(), BookId = book.Id, Edition = book.Edition, SceneId = "desk",
            PersonalItems = [new(Guid.NewGuid(), "chalk", "len", "desk", OriginalOwnerId: "len") { SourceId = "chalk-stub" }] };
        var caught = IncidentalActions.PickUp(book, start, new("chalk", null)).State;
        var heard = StoryEngine.Apply(book, caught, StoryEngine.ResolveCustom(book, caught, "apologize to Len")!);
        var unacknowledged = heard with { CharacterMemories = heard.CharacterMemories
            .Where(m => m.Kind != "accepted-apology").ToList() };
        int? Later(Reading state) =>
            ProfileTimeline.Active(book, StoryEngine.Apply(book, state, "p4"), "len", "ida").Directed("respect");
        Check.That(ProfileTimeline.TurningPoints(book, heard, "len", "ida") is
                [{ Kind: "repair", Change: > 0 }, { Kind: "betrayal", Change: < 0 }] &&
            Later(heard) == 60 && Later(unacknowledged) < 60 && Later(caught) == Later(unacknowledged),
            "The acknowledged incident alone can unwind its lasting loss. Losing the receipt removes that repair.");
    }

    private static BookEdition Ridge(string passage = "Len waits beside Ida. Ori listens.") => new BookEdition
    {
        Id = "ridge", Edition = "1.0", Title = "The forge", FormatVersion = BookEdition.DeliberationFormat,
        Description = "A smithy.", Author = "Author", Cover = "cover.png", StartScene = "room",
        NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet" },
        IncidentalPolicy = new(),
        Characters = [new() { Id = "ida", Name = "Ida" }, new() { Id = "len", Name = "Len" }, new() { Id = "ori", Name = "Ori" }],
        Scenes = [
            new() { Id = "room", Chapter = 1, Title = "Anvil", Location = "Forge", ViewpointId = "ida", ViewpointName = "Ida",
                Passage = passage,
                People = [new() { Id = "len", Name = "Len", CanConverse = true, HearsSpeech = true, SubjectName = "Ida", ObservesActions = true },
                    new() { Id = "ori", Name = "Ori", HearsSpeech = true, SubjectName = "Ida" }],
                World = new() {
                    Social = new() { Experiences = [new("y3", "len", "Ida helps Len.") { Trust = 1 }] },
                    Body = new("smith", "Standing", 2, 4, [new("v5") { Effort = 4 }, new("z8") { Effort = -4 }]) },
                Actions = [
                    new() { Id = "x1", Label = "Polish the anvil", Passage = "Ida polishes the anvil.", Minutes = 3 },
                    new() { Id = "y3", Label = "Help Len", Passage = "Ida helps Len.", WitnessSummary = "Ida helps Len." },
                    new() { Id = "v5", Label = "Pull the bar", Passage = "Ida pulls the bar.", Minutes = 2 },
                    new() { Id = "z8", Label = "Rest by the forge", Passage = "Ida rests by the forge.", Minutes = 8 },
                    new() { Id = "l9", Label = "Go home", Passage = "Ida leaves.", Minutes = 24 * 1440, To = "later" }] },
            new() { Id = "later", Chapter = 17, Title = "Home", Location = "Town", ViewpointId = "ida",
                ViewpointName = "Ida", Ending = true, Passage = "The street is empty." }]
    }.WithProfileBaseline([new("len", "ida", "respect", 1, 0, 60, true), new("len", "ida", "trust", 1, 0, 20, true)]);
}
