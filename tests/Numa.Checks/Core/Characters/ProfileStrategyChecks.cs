using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileStrategyChecks
{
    internal static void Run()
    {
        var book = ProfileMemoryChecks.Room().WithProfileBaseline([new("liv", null, "anxiety", 1, 0, 89, true)]);
        var start = StoryEngine.Start(book);
        static Reading Ask(Reading prior, string topic, bool company = false) =>
            ProfileRelationshipChecks.Delivered(prior, topic, "Which one?", "clarifying", company);
        static Reading Reload(Reading state) =>
            JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        var first = Ask(start, "When will I get paid?");
        var aside = Reload(Ask(first, "What about the astrolabe?"));
        var second = Ask(aside, "What about my wages?");
        var resumed = Reload(Ask(second, "Have you forgotten the money you owe me?"));
        var subjects = ProfileTimeline.Subjects(book, resumed, "liv", "sol");
        Check.That(subjects.Count == 2 && subjects[0] is { Label: "Payment", Exchanges: 3, Questions: 3,
                FirstRevision: 1, LastRevision: 4, Status: "awaiting clarification" } &&
            subjects[1].FirstRevision == 2 && !JsonSerializer.Serialize(subjects).Contains("astrolabe") &&
            ProfileTimeline.Intentions(book, aside, "liv", "sol").Count(p => p.Kind == "resume" &&
                p.Status is "pending" or "ready") == 2 &&
            ProfileTimeline.Intentions(book, resumed, "liv", "sol").Count(p => p.Kind == "resume" &&
                p.Status is "pending" or "ready") == 2,
            "An unrelated topic must leave a prior question open. A paraphrase supersedes only its own earlier plan.");
        var no = ProfileRelationshipChecks.Delivered(aside, "Could we discuss my salary?", "No.", "refused");
        var plans = ProfileTimeline.Intentions(book, no, "liv", "sol");
        Check.That(plans.Any(p => p.OriginRevision == 2 && p.Status is "pending" or "ready") &&
            plans.All(p => p.OriginRevision != 1 || p.Status == "abandoned") &&
            ProfileTimeline.Subjects(book, no, "liv", "sol").First().Status == "declined" &&
            ProfileTimeline.Subjects(book, first, "liv", "sol").Single().Status == "awaiting clarification",
            "A specific refusal follows the original subject and cannot cancel other subjects or contaminate a fork.");
        var reminder = ProfileRelationshipChecks.Delivered(resumed, "You still haven't paid me.", "I'll check.", "acknowledged");
        Check.That(ProfileTimeline.Subjects(book, reminder, "liv", "sol").First() is { Exchanges: 4, Questions: 3 } &&
            ProfileTimeline.Expectations(book, reminder, "sol", "liv").All(e => e.Revision != reminder.Revision),
            "An assertion may discuss the same debt but cannot be scored as an answer to a comparable question.");
        var different = Ask(resumed, "What about the money I owe you?");
        var unusual = Ask(different, "Can we talk about the astrolabe?");
        var missing = unusual with { CharacterMemories = [] };
        Check.That(ProfileTimeline.Subjects(book, unusual, "liv", "sol") is
                [{ FirstRevision: 2, Exchanges: 2 }, { FirstRevision: 5, Exchanges: 1 }, { Exchanges: 3 }] &&
            ProfileTimeline.Subjects(book, missing, "liv", "sol").Count == 0 &&
            ProfileTimeline.Expectations(book, resumed, "sol", "liv").Any(e => e.Revision == 4 && e.Samples == 2),
            "Preserve unfamiliar terms, separate reversed obligations, require receipts and score a forecast against earlier replies only.");
        SocialChange? Speak(Reading state, string words) =>
            SocialDynamics.Transcript(CharacterDialogue.Speak(book, state, "liv", words, null).State);
        var control = Speak(start, "When will you pay me?");
        var changed = Speak(Reload(second), "When will you pay me?");
        var stopped = Speak(resumed, "When will you pay me?");
        var refusal = Speak(start with { ProfileEdits = [new("liv", "sol", "dismissiveness", 1, 0, 96, true)] },
            "When will you pay me?");
        Check.That(control?.ProfileReaction?.Strategy is { Attempts: 0 } &&
            changed?.ProfileReaction?.Strategy is { Attempts: 2, Immediate: "CheckUnderstanding" } &&
            stopped?.ProfileReaction?.Strategy is { Attempts: 3, Immediate: "Defer" } &&
            refusal?.ProfileReaction?.Strategy is { Immediate: "Decline" } decision &&
            decision.Alternatives.Skip(1).All(o => o.Block == "boundary") &&
            !JsonSerializer.Serialize(changed.ProfileReaction).Contains("wages"),
            $"Verify tactics, fallback, protected refusals and private receipts. Observed {control?.ProfileReaction?.Strategy}, {changed?.ProfileReaction?.Strategy}, {stopped?.ProfileReaction?.Strategy}, {refusal?.ProfileReaction?.Strategy}.");
        var guarded = start with { ProfileEdits = [new("liv", "sol", "dismissiveness", 1, 0, 94, true)] };
        Reading Tell(Reading state, string words) => CharacterDialogue.Speak(book, state, "liv", words, null).State;
        var pressed = Tell(guarded, "I insist.");
        var overloaded = Tell(pressed, "I insist.");
        var repaired = Tell(pressed, "I'm sorry.");
        const string question = "What do you mean?";
        var limit = Speak(Reload(overloaded), question);
        var acknowledge = Speak(Reload(repaired), question);
        Check.That(limit is { Response: "refused", ProfileReaction.Strategy.Immediate: "EndExchange" } &&
            acknowledge is { Response: "refused", ProfileReaction.Strategy.Immediate: "Acknowledge" } &&
            limit.Detail != acknowledge.Detail && Speak(guarded, question)?.ProfileReaction?.Strategy?.Immediate == "Decline",
            "A listener can acknowledge an apology or ask to stop after pressure while still declining.");
        Console.WriteLine("Passed concurrent subjects, different wording, direction, refusal, strategy change and abandonment.");
    }
}
