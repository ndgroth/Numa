using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static class ProfilePersistenceChecks
{
    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    internal static void Run()
    {
        var book = ProfileMemoryChecks.Room();
        book.Scenes[0].Actions.AddRange([
            new() { Id = "step", Label = "Step outside", Passage = "Sol steps out.", To = "yard", Minutes = 10 },
            new() { Id = "long", Label = "Sail to the port", Passage = "Sol sails.", To = "port", Minutes = 90 * 1440 },
            new() { Id = "link", Label = "Continue as Sol", Passage = "The moment passes.", To = "port", Minutes = 90 * 1440 },
            new() { Id = "short", Label = "Cross the deck", Passage = "Sol crosses.", To = "port", Minutes = 3 },
            new() { Id = "rest", Label = "Sit by the boat", Passage = "Sol sits.", Minutes = 2 * 1440 },
            new() { Id = "alert", Label = "Test the bell", Passage = "The bell rings.",
                EmotionalEffect = new("liv", "anxious", "I heard the bell.", "Liv tenses.") }
        ]);
        book.Scenes.Add(new() { Id = "yard", Chapter = 1, Title = "Yard", Location = "Yard", ViewpointId = "sol",
            ViewpointName = "Sol", Passage = "The yard is empty.",
            Actions = [new() { Id = "back", Label = "Return to the pier", Passage = "Sol returns.", To = "pier" }] });
        book.Scenes.Add(new() { Id = "port", Chapter = 26, Title = "Port", Location = "Port", ViewpointId = "sol",
            ViewpointName = "Sol", Passage = "Liv and Sol meet again.", People = [..book.Scenes[0].People],
            Actions = [new() { Id = "pause", Label = "Wait a moment", Passage = "Sol waits.", Minutes = 1 }] });
        // A linked source excerpt is a protected opening. The pending
        // subject can be raised only on a subsequent eligible interaction.
        book.Scenes[0].Actions.Add(new() { Id = "narration", Label = "Follow the crossing", Passage = "The port appears.", To = "full" });
        book.Scenes.Add(new() { Id = "full", Chapter = 26, Title = "Port", Location = "Port",
            ViewpointId = "source-narrator", ViewpointName = "The complete book",
            Passage = "Liv and Sol meet again. The tide turns.",
            Actions = [new() { Id = "enter-port", Label = "Read as Sol", Passage = "Sol arrives.", To = "port" }] });
        book = book.WithProfileBaseline([new("liv", "sol", "respect", 1, 0, 60, true),
            new("liv", null, "anxiety", 1, 0, 25, true)]);
        var start = StoryEngine.Start(book);
        Reading Act(Reading state, string action) => StoryEngine.Apply(book, state, action);
        Reading Clarify(Reading state, string subject) =>
            ProfileRelationshipChecks.Delivered(state, $"What about the {subject}?", $"Which {subject}?", "clarifying");
        static int? Origin(Reading state) => SocialDynamics.Transcript(state)?.ProfileReaction?.EpisodeRevision;
        var first = Clarify(start, "chart");
        var distant = Reload(first);
        // Use the journal format of ordinary intervening local decisions.
        // Building each intermediate menu would conflate replay cost with
        // the test of the bounded history projection itself.
        for (int i = 2; i <= 5000; i++)
            distant.Turns.Add(new() { Revision = i, Minute = i, FromSceneId = "pier", SceneId = "pier",
                Label = "Sit by the boat", Passage = "Sol sits.", ActionId = "rest" });
        distant = Reload(distant with { Revision = 5000, Minute = 5000 });
        var concurrent = Clarify(Reload(first), "compass");
        concurrent = concurrent with { Revision = 5000, Minute = 5000,
            Turns = [..concurrent.Turns, ..distant.Turns.Skip(2)] };
        Check.That(ProfileTimeline.Intentions(book, Reload(concurrent), "liv", "sol")
                .Count(p => p.Kind == "resume" && p.Status == "ready") == 2,
            "Two distinct unanswered questions survive the same five thousand turn journey.");
        var detached = distant with { Turns = [..distant.Turns] };
        detached.Turns[10] = detached.Turns[10] with { SceneId = "yard" };
        var incomplete = distant with { CharacterMemories = distant.CharacterMemories
            .Where(m => m.Kind != "said-to" || m.CharacterId != "liv").ToList() };
        var refused = distant with { CharacterMemories = [..distant.CharacterMemories,
            new("sol", "liv", "said-to", "I decline.", "pier", 800)] };
        var secret = distant with { CharacterMemories = distant.CharacterMemories
            .Select(m => m with { Confidential = true }).ToList() };
        Check.That(ProfileTimeline.Intentions(book, distant, "liv", "sol")
                .Any(p => p is { Kind: "resume", OriginRevision: 1, Status: "ready" }) &&
            Origin(Act(distant, "short")) == 1 &&
            new[] { incomplete, refused, detached, secret }.All(s =>
                ProfileTimeline.Intentions(book, s, "liv", "sol").Count == 0),
            "An old clarification survives 5000 turns only with an intact route, identity and both direct deliveries.");
        var completed = Act(Act(first, "b7"), "b7");
        var back = Act(Act(Reload(completed), "step"), "back");
        var second = Clarify(back, "compass");
        var resumed = Act(Act(Reload(second), "b7"), "b7");
        Check.That(Origin(completed) == first.Revision && Origin(back) == null &&
            Origin(resumed) == second.Revision && Origin(Act(Reload(resumed), "b7")) == null,
            "A new visit permits a different plan while preserving earlier fulfilment.");
        var checks = ProfileTimeline.Opportunities(book, Reload(completed), "liv", "sol");
        var missing = completed with { CharacterMemories = completed.CharacterMemories.Where(m =>
            m.Revision != completed.Revision || m.Kind != "said-to").ToList() };
        Check.That(checks.Any(p => p is { Status: "delivered", OriginRevision: 1, Revision: 3 }) &&
            ProfileTimeline.Opportunities(book, missing, "liv", "sol").All(p => p.Status != "delivered"),
            "The inspector cannot claim delivery with a missing speaker receipt.");
        var later = Act(first, "long");
        var prompt = Act(first, "short");
        Check.That(Origin(later) == first.Revision && Origin(prompt) == first.Revision &&
            ProfileTimeline.Intentions(book, Reload(later), "liv", "sol")
                .Any(p => p is { Kind: "resume", ExpiresMinute: null, Status: "fulfilled" }) &&
            Origin(Act(start, "long")) == null,
            "An unfinished question waits for a real opportunity across 25 chapters or 90 days. A skipped question cannot return.");
        var wary = start with { ProfileEdits = [new("liv", "sol", "dismissiveness", 1, 0, 94, true)] };
        var arrival = Reload(Act(Clarify(wary, "chart"), "link"));
        Reading Speak(Reading input, string question) => CharacterDialogue.Speak(book, input, "liv", question, null).State;
        var same = Speak(arrival, "What about the chart?");
        var different = Speak(arrival, "What about the compass?");
        Check.That(Origin(arrival) == null &&
            ProfileTimeline.Intentions(book, arrival, "liv", "sol").Any(p => p.Status == "ready") &&
            SocialDynamics.Transcript(same) is { Response: "refused", ProfileReaction: { Rule: "reopened", EpisodeRevision: 1 } } &&
            ProfileTimeline.Intentions(book, Reload(same), "liv", "sol").Any(p => p.Status == "fulfilled") &&
            SocialDynamics.Transcript(different)?.ProfileReaction?.Rule != "reopened" &&
            ProfileTimeline.Intentions(book, arrival, "liv", "sol").All(p => p.Status != "fulfilled"),
            "A chapter link preserves the opening. A repeated question can surface the memory without changing the boundary.");
        var concern = Act(start, "q7");
        var sooner = Act(concern, "short");
        var expired = Act(concern, "long");
        Check.That(ProfileTimeline.Intentions(book, sooner, "liv", "sol").Any(p => p.Status != "expired") &&
            ProfileTimeline.Intentions(book, expired, "liv", "sol").All(p => p.Status is "expired" or "fulfilled"),
            "The same chapter distance does not imply the same elapsed time.");

        Reading Alarm(int strength) => Act(start with { ProfileEdits = [new("liv", null, "resilience", 1, 0, strength, true)] }, "alert");
        var fragile = Alarm(5);
        var steady = Alarm(95);
        int? Anxiety(Reading state) => ProfileTimeline.Active(book, state, "liv").Personal("anxiety");
        Check.That(Anxiety(fragile) > Anxiety(steady) && Anxiety(Act(fragile, "short")) > 25 &&
            Anxiety(Act(fragile, "long")) == 25 &&
            ProfileTimeline.Sensitivities(book, fragile, "liv").Single().RecoveryMinutes >
            ProfileTimeline.Sensitivities(book, steady, "liv").Single().RecoveryMinutes &&
            ProfileTimeline.Sensitivities(book, fragile with { CharacterMemories = [] }, "liv").Count == 0,
            "The same verified incident can have different onset and recovery. No receipt means no learned response.");
        Reading Say(Reading state) => CharacterDialogue.Speak(book, state, "liv", "I insist.", null).State;
        var pressure = Say(Say(start));
        var trace = ProfileTimeline.Breakdown(book, Reload(pressure), "liv", "sol", "respect")!;
        Check.That(trace is { Manuscript: 60, Author: 60, Edited: 60, Components.Lasting: < 0 } &&
            trace.Causes.Any(e => e.Lasting && e.ParentRevision == 1) &&
            trace.Components.Total == ProfileTimeline.Active(book, pressure, "liv", "sol").Directed("respect") &&
            ProfileTimeline.Breakdown(book, start, "liv", "sol", "respect")!.Causes.Count == 0,
            "A same-minute escalation links to its cause and the component sum matches the engine after reload.");
        var cooling = Act(Say(start), "rest");
        Check.That(ProfileTimeline.Active(book, cooling, "liv", "sol").Directed("respect") == 56 &&
            ProfileTimeline.Breakdown(book, cooling, "liv", "sol", "respect")?.Components?.Temporary == -4,
            "A loss of respect lasts beyond two days without a change of chapter.");
        var elapsed = start;
        for (int i = 0; i < 4; i++) elapsed = Act(elapsed, "rest");
        var atLimit = Act(elapsed, "alert");
        var settled = Act(atLimit, "rest");
        Check.That(ProfileTimeline.Elapsed(book, atLimit) == ProfileTimeline.Elapsed(book, settled) &&
            Anxiety(atLimit) > 25 && Anxiety(settled) == 25,
            "The chart can reach its final display offset while reaction and recovery still use actual time.");
        var low = pressure with { ProfileEdits = [new("liv", "sol", "respect", 1, 0, 1, true, EditRevision: 0)] };
        var floor = ProfileTimeline.Breakdown(book, low, "liv", "sol", "respect");
        Check.That(floor is { Actual: 0, Components: { Total: 0, Limits: > 0 } },
            "A clipped score still reconciles exactly.");
        Console.WriteLine("Passed 5000-turn, 25-chapter and 90-day separation, repeat visits, verified delivery, recovery and causal links.");
    }
}
