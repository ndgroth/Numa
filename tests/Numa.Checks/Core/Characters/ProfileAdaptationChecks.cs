using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileAdaptationChecks
{
    internal static void Run()
    {
        var book = Workshop();
        var opening = StoryEngine.Start(book);
        Reading Take(Reading s, string id) => StoryEngine.Apply(book, s, id);
        Reading Return(Reading s) => Take(Take(s, "y3"), "z2");
        Reading Say(Reading s, string words) => CharacterDialogue.Speak(book, s, "ren", words, null).State;
        IReadOnlyList<ProfileAssociation> Links(Reading s) => ProfileTimeline.Associations(book, s, "ren", "luz");
        IReadOnlyList<ProfileAdaptation> Patterns(Reading s) => ProfileTimeline.Adaptations(book, s, "ren", "luz");
        int? Anxiety(Reading s) => ProfileTimeline.Active(book, s, "ren").Personal("anxiety");

        var once = Take(opening, "u6");
        var repeated = Take(once, "u6");
        var eased = Take(once, "m5");
        var again = Take(eased, "u6");
        Check.That(Anxiety(once) == 32 && Anxiety(repeated) > Anxiety(once) && Anxiety(eased) == 20 &&
            Anxiety(again) < Anxiety(once) && Anxiety(again) > 20 &&
            Patterns(repeated) is [{ Kind: "sensitization", Count: 2, Change: > 0 }] &&
            Patterns(again) is [{ Kind: "desensitization", Count: 2, Change: < 0 }, { Kind: "recovery" }] &&
            Links(repeated).Any(a => a is { Kind: "action", Episode: "anxiety", Resolved: false }) &&
            Links(again).Any(a => a is { Kind: "action", Episode: "anxiety", Resolved: true }),
            "The same trigger can intensify a recent reaction or have less impact after documented relief.");
        var rested = Take(once, "h2");
        var otherRelief = Take(once, "n3");
        var adjusted = Take(once with { ProfileEdits = [new("ren", null, "anxiety", 1, 15, 70, true, EditRevision: 1)] }, "m5");
        Check.That(Anxiety(rested) == 20 && Anxiety(Take(rested, "u6")) == 32 &&
            Anxiety(otherRelief) > 20 && Patterns(otherRelief).Count == 0 &&
            Anxiety(adjusted) == 70 && Patterns(Take(rested, "u6")).Count == 0 &&
            ProfileTimeline.Active(book, again, "ren", "luz").Directed("affection") == null,
            "Time and an explicit score reset end the acute response. Reduced strain establishes no preference.");

        var supportive = Take(opening, "v2");
        var sight = Take(supportive, "k9");
        var missingSight = sight with { CharacterMemories = sight.CharacterMemories
            .Where(m => m.Revision != sight.Revision || m.Kind != "witnessed-action").ToList() };
        Check.That(Links(sight) is [{ Kind: "sight", Episode: "support" }] && Links(missingSight).Count == 0 &&
            Links(Take(opening, "k9")).Count == 0 && !JsonSerializer.Serialize(Links(sight)).Contains("Luz helps Ren."),
            "A different action can recall a shared sight only if the same person actually saw it both times.");
        var audible = Workshop(watch: false);
        var sound = StoryEngine.Apply(audible, StoryEngine.Apply(audible, StoryEngine.Start(audible), "u6"), "d8");
        var crossed = sound with { CharacterMemories = sound.CharacterMemories.Select(m =>
            m.Revision == sound.Revision && m.Kind == "heard-action" ? m with { Kind = "witnessed-action" } : m).ToList() };
        Check.That(ProfileTimeline.Associations(audible, sound, "ren", "luz") is [{ Kind: "sound", Episode: "anxiety" }] &&
            ProfileTimeline.Associations(audible, crossed, "ren", "luz").Count == 0 &&
            ProfileTimeline.Intentions(audible, sound, "ren", "luz").Count == 0,
            "A heard cue can bring back anxiety without establishing sight, a grievance or a new plan.");
        Check.That(Links(supportive).Count == 0 && Links(Take(supportive, "y3")).Count == 0 &&
            Links(Return(supportive)).Any(a => a is { Kind: "place", Episode: "support" }) &&
            Links(Return(opening)).Count == 0 && Links(Return(supportive with { CharacterMemories = [] })).Count == 0,
            "A real visit to a remembered place can recall a witnessed act of support. Visiting alone is insufficient.");
        var pressure = Say(opening, "I insist.");
        var twice = Say(pressure, "I insist.");
        var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(twice))!;
        Check.That(Links(twice).Any(a => a is { Kind: "phrase", Episode: "pressure", Strength: > 0 }) &&
            Links(twice).SequenceEqual(Links(saved)) && Patterns(twice).SequenceEqual(Patterns(saved)) &&
            Patterns(twice).Any(a => a.Kind is "sensitization" or "avoidance") &&
            Links(pressure).Count == 0 && ProfileTimeline.Associations(book, twice, "ori").Count == 0 &&
            !JsonSerializer.Serialize(Links(twice)).Contains("I insist", StringComparison.Ordinal),
            "Only the listener can associate a repeated phrase, without exporting it or counting a reload.");
        var threatened = Say(opening, "I will hurt you.");
        var withdrawn = Say(threatened, "I take that back.");
        var live = Links(Return(threatened)).Single(a => a.Episode == "pressure");
        var settled = Links(Return(withdrawn)).Single(a => a.Episode == "pressure");
        Check.That(!live.Resolved && settled.Resolved && settled.Strength < live.Strength,
            "The resolved memory can still be recalled without reviving the original pressure.");

        var missed = repeated with { CharacterMemories = repeated.CharacterMemories.Where(m => m.Revision != 1).ToList() };
        var hearsay = repeated with { CharacterMemories = repeated.CharacterMemories.Select(m =>
            m.Revision == 1 ? m with { ReportedBy = "ori" } : m).ToList() };
        var masked = repeated with { ExperienceHistory = [
            new(0, 0, "mill", "ren", "identity", "identity", "alias", "Visitor") { SubjectId = "luz" }] };
        var forced = repeated with { Turns = [repeated.Turns[0] with
            { Participation = new("luz", new("ren", "work", "at the mill"), "imposed", null, null, null) }, repeated.Turns[1]] };
        Check.That(new[] { missed, hearsay, masked, forced }.All(s => Patterns(s).Count == 0 && Links(s).Count == 0) &&
            Links(saved with { BookId = "unrelated" }).Count == 0,
            "Absent, reported, disguised and imposed activity cannot establish an association or repeated reaction.");

        var practiced = Take(Take(opening, "a4"), "a4");
        var training = ProfileTimeline.Adaptations(book, practiced, "luz");
        Check.That(training.Any(a => a is { Kind: "confidence", Count: 2, Change: 4 }) &&
            training.Any(a => a is { Kind: "practice", Count: 2 }) &&
            ProfileTimeline.Adaptations(book, practiced, "luz", "ren").Count == 0 &&
            ProfileTimeline.Adaptations(book, practiced with { DevelopmentHistory = [] }, "luz").Count == 0,
            "Repeated practice and personal confidence require the development receipts, never a relationship guess.");
        GuardedObject();
        RepeatedEvent();
        Console.WriteLine("Passed emotional associations, rehearsal, sensitization, relief, privacy and verified practice.");
    }

    private static void GuardedObject()
    {
        var book = new BookEdition
        {
            Id = "studio", Edition = "1.0", AllowIncidentalItems = true,
            Scenes = [new() { Id = "desk", Chapter = 1, Location = "Studio", Title = "Drawing", ViewpointId = "luz",
                People = [new() { Id = "ren", Name = "Ren", SubjectName = "Luz", Agency = new("accept", "lend"),
                    ObservesActions = true, GuardedItems = ["chalk"], NoticesPickup = true,
                    PickupReaction = "Ren covers the chalk.", LaterBehavior = "Ren keeps it close." }],
                IncidentalItems = ["chalk"], Possessions = [new("stub", "chalk", "ren")],
                Actions = [new() { Id = "g2", Label = "Draw a line", Passage = "Luz draws a line." }] }]
        };
        var start = new Reading { Id = Guid.NewGuid(), BookId = book.Id, Edition = book.Edition, SceneId = "desk",
            PersonalItems = [new(Guid.NewGuid(), "chalk", "ren", "desk", OriginalOwnerId: "ren") { SourceId = "stub" }] };
        var caught = IncidentalActions.PickUp(book, start, new("chalk", null)).State;
        var next = StoryEngine.Apply(book, caught, "g2");
        var replacement = next with { PersonalItems = [next.PersonalItems[0] with { SourceId = "other" }] };
        Check.That(ProfileTimeline.Associations(book, next, "ren", "luz") is [{ Kind: "object", Episode: "breach" }] &&
            ProfileTimeline.Associations(book, replacement, "ren", "luz").Count == 0,
            "The guarded object's identity matters. An identically named substitute supplies no cue.");
    }

    private static void RepeatedEvent()
    {
        var book = Workshop();
        book.EventRules.Add(new("n5", new("mill", "a4"), "ren", "mill", "Assist at the wheel.")
        {
            Evidence = "Ren watches.", Witnesses = ["luz"],
            Discoveries = [new("mill", "Ren steadies the lever.") { Sense = "sight" }],
            Reactions = [new("luz", "The lever feels steadier.", Trust: 1)]
        });
        var once = StoryEngine.Apply(book, StoryEngine.Start(book), "a4");
        var twice = StoryEngine.Apply(book, once, "a4");
        bool Remembers(Reading state) => ProfileTimeline.Associations(book, state, "luz", "ren")
            .Any(a => a is { Kind: "event", Episode: "support" });
        Check.That(!Remembers(once) && Remembers(twice) &&
            !Remembers(twice with { Events = [] }) && !Remembers(twice with { CharacterMemories = [] }) &&
            !Remembers(twice with { SocialHistory = [] }),
            "A repeated event needs its actual occurrence, witnessed discovery and authored reaction.");
    }

    private static BookEdition Workshop(bool watch = true)
    {
        const string schedule = "Luz practises at the wheel.";
        return new BookEdition
        {
            Id = "wheels", Title = "The mill", Edition = "1.0", FormatVersion = BookEdition.DeliberationFormat,
            StartScene = "mill", Description = "A mill.", Author = "Author", Cover = "cover.png",
            NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet" },
            Characters = [new() { Id = "luz", Name = "Luz" }, new() { Id = "ren", Name = "Ren" }, new() { Id = "ori", Name = "Ori" }],
            IncidentalPolicy = new(),
            Scenes = [
                new() { Id = "mill", Title = "The wheel", Location = "Mill", Chapter = 1, ViewpointId = "luz",
                    ViewpointName = "Luz", Passage = schedule + " Ren watches. Ori listens.",
                    People = [new() { Id = "ren", Name = "Ren", SubjectName = "Luz", ObservesActions = watch,
                        HearsSpeech = true, CanConverse = true }, new() { Id = "ori", Name = "Ori", HearsSpeech = true }],
                    World = new() {
                        Development = [new("wheel", "confidence", "The wheel feels unfamiliar.", "The wheel feels familiar.")
                            { Initial = 2, Threshold = 5, Experiences = [new("a4", 1)] },
                            new("lever", "ability", "The lever sticks.", "The lever moves.")
                                { Initial = 2, Threshold = 5, Experiences = [new("a4", 1)], Adaptation = new(1, 60, 0, schedule) }],
                        Social = new() { Experiences = [new("v2", "ren", "Luz helps Ren.") { Trust = 1 }] } },
                    Actions = [
                        new() { Id = "u6", Label = "Ring the bell", Passage = "The bell rings.", Minutes = 15, Topic = "mill bell",
                            Audible = true, WitnessSummary = "The bell rings.",
                            EmotionalEffect = new("ren", "anxious", "The bell worries me.", "Ren listens carefully.") },
                        new() { Id = "d8", Label = "Pull the cord", Passage = "The bell rings.", Minutes = 1,
                            Audible = true, WitnessSummary = "The bell rings." },
                        new() { Id = "m5", Label = "Silence the bell", Passage = "The bell stops.", Minutes = 1, Topic = "mill bell",
                            EmotionalEffect = new("ren", "relieved", "The sound stopped.", "Ren relaxes.") },
                        new() { Id = "n3", Label = "Cover the wheat", Passage = "Luz covers the wheat.", Minutes = 1, Topic = "grain",
                            EmotionalEffect = new("ren", "relieved", "The grain is dry.", "Ren folds the tarp.") },
                        new() { Id = "h2", Label = "Polish the rail", Passage = "Luz polishes the rail.", Minutes = 40 },
                        new() { Id = "v2", Label = "Help Ren", Passage = "Luz helps Ren.", WitnessSummary = "Luz helps Ren." },
                        new() { Id = "k9", Label = "Lift the sack", Passage = "Luz lifts the sack for Ren.", WitnessSummary = "Luz helps Ren." },
                        new() { Id = "a4", Label = "Work the lever", Passage = "Luz works the lever.", Minutes = 5 },
                        new() { Id = "y3", Label = "Leave the mill", Passage = "Luz leaves.", To = "yard" }] },
                new() { Id = "yard", Title = "The yard", Location = "Yard", Chapter = 1, ViewpointId = "luz",
                    ViewpointName = "Luz", Passage = "Outside, the yard is empty.",
                    Actions = [new() { Id = "z2", Label = "Return to the mill", Passage = "Luz returns.", To = "mill" },
                        new() { Id = "j8", Label = "Go home", Passage = "Luz leaves.", To = "gate" }] },
                new() { Id = "gate", Title = "End", Location = "Gate", Chapter = 2, ViewpointId = "luz",
                    ViewpointName = "Luz", Passage = "The gate closes.", Ending = true }]
        }.WithProfileBaseline([new("ren", null, "anxiety", 1, 0, 20, true),
            new("ren", "luz", "respect", 1, 0, 70, true)]);
    }
}
