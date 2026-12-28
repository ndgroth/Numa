using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileCoherenceChecks
{
    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static Reading Observe(Reading state, string line, string? layer, int score,
        bool reply = false, bool company = false)
    {
        var next = ProfileRelationshipChecks.Delivered(state, reply ? "How would you put it?" : line,
            reply ? line : "I heard you.", "acknowledged", company);
        next.Turns[^1] = next.Turns[^1] with
        {
            ObservedExchange = new("liv", "sol", [new("contempt", score, 87, line, reply) { SpeakerView = layer }])
        };
        return next;
    }

    internal static void Run()
    {
        var book = ProfileMemoryChecks.Room().WithProfileBaseline([]);
        var start = StoryEngine.Start(book);
        var scored = start with { ProfileEdits = [new("sol", "liv", "contempt", 1, 0, 90, true)] };
        var first = Observe(scored, "I consider myself a little scornful.", "self", 23);
        var second = Observe(first, "I want you to see no trace of contempt.", "intended", 0);
        var third = Observe(second, "I think you see me as rather scornful.", "expected", 63);
        var reflection = ProfileTimeline.Perspectives(book, third, "sol", "liv").Single(p => p.Trait == "contempt");
        Check.That(reflection is { Actual: 90, Self.Value: 23, Intended.Value: 0, Expected.Value: 63, Impression: null } &&
            ProfileTimeline.ObservationHistory(book, third, "liv", "sol").Count == 0,
            "A personal account of another person's opinion never creates that opinion.");
        var final = Reload(Observe(third, "I look down on you.", null, 74));
        var all = ProfileTimeline.Perspectives(book, final, "sol", "liv").Single(p => p.Trait == "contempt");
        Check.That(all is { Actual: 90, Self.Revision: 1, Intended.Revision: 2, Expected.Revision: 3,
                Impression: { Expressed: 74, Perceived: 74, LatestRevision: 4 } } &&
            ProfileTimeline.Perspectives(book, final, "liv", "sol").All(p => p.Self == null && p.Intended == null) &&
            ProfileTimeline.Perspectives(book, final with { CharacterMemories = [] }, "sol", "liv")
                .All(p => p.Expected == null && p.Impression == null), "All six views follow the right speaker and verified deliveries.");
        Check.That(!ProfileTimeline.ValidObservations("Do you think I am scornful?", "",
            [new("contempt", 60, 90, "Do you think I am scornful?", false) { SpeakerView = "expected" }]) &&
            !ProfileTimeline.ValidObservations("I am not scornful.", "",
            [new("contempt", 70, 90, "scornful", false) { SpeakerView = "self" }]),
            "A question and an isolated excerpt cannot support a self-assessment.");
        var listeners = start with { ProfileEdits = [new("liv", "sol", "contempt", 1, 0, 90, true)] };
        var stated = Observe(listeners, "I want to keep my contempt hidden.", "intended", 15, true);
        SocialChange? Ask(Reading state, string question) =>
            SocialDynamics.Transcript(CharacterDialogue.Speak(book, state, "liv", question, null).State);
        var courteous = Ask(Reload(stated), "Where is the rope?");
        Check.That(courteous is { Response: "refused", ProfileReaction: { Rule: "presentation", EpisodeRevision: 1 } } &&
            !courteous.Detail!.Contains("contempt"), "A stated wish to show less contempt keeps a refusal clear and its motive private.");
        var composed = listeners with { ProfileEdits = [..listeners.ProfileEdits!, new("liv", null, "selfControl", 1, 0, 82, true)] };
        var uneasy = Observe(Observe(composed, "I consider myself quite free of contempt.", "self", 10, true),
            "I believe you see me as full of contempt.", "expected", 80, true);
        Check.That(Ask(uneasy, "What about the winch?") is { Response: "refused",
                ProfileReaction: { Rule: "misunderstanding", Causes.Count: 2 } } &&
            Ask(composed, "What about the winch?")?.ProfileReaction?.Rule == "composed",
            "A listener can manage an anticipated misunderstanding without reading the other person's mind.");
        var dependence = listeners with { ProfileEdits = [..listeners.ProfileEdits!, new("liv", "sol", "dependence", 1, 0, 95, true)] };
        Check.That(ProfileTimeline.Psychology(book, dependence, "liv", "sol").Conflicts.Any(c => c.Kind == "reliance") &&
            Ask(dependence, "Where is the rope?") is { Response: "refused", ProfileReaction.Conflict: "reliance" },
            "Reliance complicates delivery without reversing a boundary.");
        var cautious = listeners with { ProfileEdits = [..listeners.ProfileEdits!, new("liv", null, "wisdom", 1, 0, 95, true)] };
        Check.That(Ask(cautious, "What are the risks?")?.ProfileReaction?.Rule == "precaution" &&
            Ask(cautious, "Where is the rope?")?.ProfileReaction?.Rule == "dismiss",
            "A credible competing priority matters only for a relevant question.");
        var command = listeners with { ProfileEdits = [..listeners.ProfileEdits!,
            new("liv", "sol", "authority", 1, 0, 92, true), new("liv", "sol", "coerciveness", 1, 0, 92, true)] };
        Check.That(Ask(command, "Who gave you the right?")?.ProfileReaction?.Rule == "assert" &&
            Ask(command, "What proof do you have?")?.ProfileReaction?.Rule == "dismiss",
            "A challenge to authority presents a different opportunity from an evidence request.");
        var group = ProfileMemoryChecks.Room(true).WithProfileBaseline([]);
        var sample = StoryEngine.Start(group);
        sample = Observe(sample, "You are beneath me.", null, 88);
        sample = Observe(sample, "Your views mean nothing to me.", null, 80);
        sample = Observe(sample, "Let us move on.", null, 34, company: true);
        var mixed = Reload(Observe(sample, "I would prefer to move on.", null, 30, company: true));
        Check.That(ProfileTimeline.ContextPatterns(group, mixed, "sol", "liv")
                .Any(p => p is { Trait: "contempt", Samples: 2, OtherSamples: 2 } && Math.Abs(p.Typical - p.Elsewhere) >= 45) &&
            ProfileTimeline.ContextPatterns(group, sample, "sol", "liv").Count == 0,
            "A public and private contrast needs separate, repeated, attributed examples.");
        var unclosed = ProfileRelationshipChecks.Delivered(start, "What about the chart?", "Which chart?", "clarifying");
        var pause = StoryEngine.Apply(book, unclosed, "b7");
        var later = StoryEngine.Apply(book, pause, "b7");
        Check.That(ProfileTimeline.Intentions(book, unclosed, "liv", "sol")
                .Any(p => p.Kind == "resume" && p.Status == "pending" && p.Explanation.Length > 0) &&
            SocialDynamics.Transcript(later) is { Response: "initiative", ProfileReaction.Objective: "resume" } &&
            ProfileTimeline.Intentions(book, Reload(later), "liv", "sol").Any(p => p.Status == "fulfilled") &&
            SocialDynamics.Transcript(StoryEngine.Apply(book, later, "b7")) == null,
            "A genuine unanswered clarification can prompt one private follow-up.");
        Console.WriteLine("Passed six perspectives, contextual expression, conflicting motives and an unfinished conversation across reload.");
    }
}
