using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileResilienceChecks
{
    internal static void Run()
    {
        var book = ProfileMemoryChecks.Room();
        var pier = book.Scenes[0];
        const string decline = "Sol declines the private rehearsal.";
        pier.Actions.AddRange([
            new() { Id = "e1", Label = "Keep my promise to return the tackle", Passage = "Sol returns the tackle." },
            new() { Id = "e2", Label = "Honour the pledge to repair the winch", Passage = "Sol repairs the winch." },
            new() { Id = "e3", Label = "Break the pledge to guard the gate", Passage = "Sol leaves the gate unguarded." },
            new() { Id = "d1", Label = "Decline the rehearsal", Passage = decline,
                Participation = new(new("liv", "rehearsal", "beside the winch"), "refused", decline) }
        ]);
        book = book.WithProfileBaseline([]);
        var opening = StoryEngine.Start(book);
        IReadOnlyList<ProfilePrinciple> Decisions(Reading s) => ProfileTimeline.Principles(book, s, "sol");
        var first = StoryEngine.Apply(book, opening, "e1");
        var repeated = StoryEngine.Apply(book, first, "e1");
        var kept = StoryEngine.Apply(book, first, "e2");
        var contrary = StoryEngine.Apply(book, kept, "e3");
        var restored = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(contrary))!;
        Check.That(Decisions(opening).Count == 0 && Decisions(repeated).Count == 0 &&
            Decisions(kept) is [{ Kind: "honour", Examples: 2, Active: true, Boundary: false, Exceptions.Count: 0 }] &&
            Decisions(restored) is [{ Kind: "honour", Active: false, Exceptions: [{ Revision: 3 }] }] &&
            Decisions(kept with { Turns = [first.Turns[0], kept.Turns[1] with { Passage = "A different choice." }] }).Count == 0 &&
            Decisions(kept with { ProfileInfluences = [new("sol", null, true)] }).Count == 0 &&
            ProfileTimeline.Principles(book, kept, "liv").Count == 0,
            "Distinct choices support a principle. A later exception stays on the branch that chose it.");

        Check.That(ProfileTimeline.ExplainChoice(book, kept, "e3")!.Contributions
                .Any(f => f is { Trait: "honour", Adjustment: -1, Evidence: not null }) &&
            ProfileTimeline.ExplainChoice(book, restored, "e3")!.Contributions.All(f => f.Trait != "honour") &&
            StoryEngine.Available(book, kept).Any(a => a.Id == "e3"),
            "A pattern can discourage a contrary action while keeping it available. A later exception suspends that bias.");

        var limit = StoryEngine.Apply(book, opening, "d1");
        var receipt = limit.Turns[0].Participation!;
        var wrongSpeaker = limit with { Turns = [limit.Turns[0] with { Participation = receipt with { SetBy = "liv" } }] };
        Check.That(Decisions(limit) is [{ Active: true, Kind: "refused", TargetId: "liv", Boundary: true, Subject: not null }] &&
            ProfileTimeline.Principles(book, limit, "liv", "sol").Count == 0 &&
            ProfileTimeline.Principles(book, limit, "sol", "kim").Count == 0 &&
            Decisions(wrongSpeaker).Count == 0 && !JsonSerializer.Serialize(Decisions(limit)).Contains("rehearsal"),
            "An explicit limit belongs to the participant and the encounter. Private details stay private.");
        var replacement = book.WithProfileIdentities(new Dictionary<string, IReadOnlyDictionary<int, string>>
            { ["liv"] = new Dictionary<int, string> { [1] = "day", [2] = "night" } });
        Check.That(ProfileTimeline.Principles(replacement, StoryEngine.Apply(book, limit, "w2"), "sol").Count == 0,
            "A different holder of a role inherits no boundary.");
        var guarded = opening with { ProfileEdits = [new("liv", "sol", "contempt", 1, 0, 92)] };
        var request = CharacterDialogue.Speak(book, guarded, "liv", "Can you show me any evidence?", null).State;
        var question = CharacterDialogue.Speak(book, guarded, "liv", "Who put you in charge?", null).State;
        var answer = ProfileTimeline.Principles(book, request, "liv", "sol");
        var unheard = request with { CharacterMemories = request.CharacterMemories
            .Where(m => m.Kind != "heard-from" || m.CharacterId != "sol").ToList() };
        Check.That(answer is [{ Kind: "refusal", TargetId: "sol", Active: true, Boundary: true }] &&
            ProfileTimeline.Principles(book, question, "liv", "sol").Count == 0 &&
            ProfileTimeline.Principles(book, unheard, "liv", "sol").Count == 0 &&
            !JsonSerializer.Serialize(answer).Contains("show me"),
            "A listener can recall a refusal of a specific request without inferring a general rule from a question.");
        EmotionalLoad(book, opening, replacement);
        PhysicalLoad();
        Console.WriteLine("Passed principles, exceptions, personal boundaries, reserve, fatigue and linked recovery.");
    }

    private static void EmotionalLoad(BookEdition book, Reading opening, BookEdition replacement)
    {
        Reading Say(Reading state, string words) => CharacterDialogue.Speak(book, state, "liv", words, null).State;
        ProfileStrain Load(Reading state) => ProfileTimeline.Strain(book, state, "liv");
        var first = Say(opening, "I will hurt you.");
        var second = Say(first, "I insist.");
        var withdrawn = Say(first, "I take that back.");
        var unseen = first with { CharacterMemories = first.CharacterMemories
            .Where(m => m.Kind != "heard-from" || m.CharacterId != "liv").ToList() };
        var settled = Load(second with { Minute = second.Minute + 2 * 1440 });
        Check.That(Load(opening).Stress == null && Load(first) is { Samples: 1, Stress: > 0, Fatigue: null } &&
            Load(second).Stress > Load(first).Stress && Load(second).Reserve < Load(first).Reserve &&
            Load(withdrawn).Stress < Load(first).Stress && Load(withdrawn).Recovery > 0 &&
            settled is { Stress: 0, Reserve: < 100, Recovery: 100 } && settled.Reserve > Load(second).Reserve &&
            Load(JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(second))!) == Load(second),
            "Acute load and slower reserve follow repeated incidents, elapsed story minutes and linked relief on reload.");
        Check.That(Load(unseen).Stress == null && ProfileTimeline.Strain(book, second, "kim").Stress == null &&
            Load(second with { ProfileInfluences = [new("liv", "sol", true)] }).Stress == null &&
            Load(second with { Edition = "other" }).Stress == null &&
            ProfileTimeline.Strain(replacement, StoryEngine.Apply(book, second, "w2"), "liv").Stress == null &&
            !JsonSerializer.Serialize(Load(first)).Contains("hurt you"),
            "Unheard pressure, unrelated observers, reassigned roles and disabled relationships contribute nothing.");
    }

    private static void PhysicalLoad()
    {
        var book = ProfileMemoryChecks.Room();
        book.Scenes[0] = new()
        {
            Id = "pier", Chapter = 1, Title = "Rigging", Location = "Pier", ViewpointId = "sol", ViewpointName = "Sol",
            Passage = "Sol checks the rigging.",
            World = new() { Body = new("crew", "Standing", 2, 4, [new("p5") { Effort = 3 }, new("f2") { Effort = -3 }]) },
            Actions = [
                new() { Id = "p5", Label = "Raise the sail", Passage = "Sol raises the sail.", Minutes = 2 },
                new() { Id = "f2", Label = "Rest beside the sail", Passage = "Sol rests beside the sail.", Minutes = 10 },
                new() { Id = "w2", Label = "Leave", Passage = "Sol leaves.", To = "end" }]
        };
        book = book.WithProfileBaseline([]);
        var spent = StoryEngine.Apply(book, StoryEngine.Start(book), "p5");
        var rested = StoryEngine.Apply(book, spent, "f2");
        Check.That(ProfileTimeline.Strain(book, spent, "sol") is { Fatigue: 75, Stress: null, Recovery: null } &&
            ProfileTimeline.Strain(book, rested, "sol") is { Fatigue: 0, FatigueRevision: 2 } &&
            ProfileTimeline.Strain(book, rested with { BodyHistory = [] }, "sol").Fatigue == null &&
            ProfileTimeline.Strain(book, spent with { BodyHistory = [spent.BodyHistory[0] with { Fatigue = 1 }] }, "sol").Fatigue == null,
            "A measured effort and rest establish fatigue independently of any emotional reaction.");
    }
}
