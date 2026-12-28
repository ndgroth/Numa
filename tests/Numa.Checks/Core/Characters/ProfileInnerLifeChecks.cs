using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileInnerLifeChecks
{
    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    internal static void Run()
    {
        Appraisals();
        Learning();
        Persistence();
        Console.WriteLine("Passed listener appraisals, layered effects, time-dependent inertia, context, habits, planning and forecast revision.");
    }

    private static void Appraisals()
    {
        var book = ProfileMemoryChecks.Room().WithProfileBaseline([
            new("liv", "sol", "kindness", 1, 0, 60), new("liv", "sol", "compassion", 1, 0, 91),
            new("liv", "sol", "affection", 1, 0, 80), new("liv", "sol", "loyalty", 1, 0, 76),
            new("liv", "sol", "dependence", 1, 0, 77), new("liv", "sol", "contempt", 1, 0, 55),
            new("liv", "sol", "authority", 1, 0, 80), new("liv", "sol", "cruelty", 1, 0, 81),
            new("liv", null, "selfControl", 1, 0, 91)]);
        var open = StoryEngine.Start(book);
        Reading Apologise(Reading state) => CharacterDialogue.Speak(book, state, "liv", "I'm sorry.", null).State;
        var kind = Apologise(open);
        var wary = Apologise(open with { ProfileEdits = [new("liv", "sol", "suspicion", 1, 0, 100, true)] });
        var after = kind with { ProfileEdits = [new("liv", "sol", "suspicion", 1, 0, 100, true, EditRevision: kind.Revision)] };
        ProfileInterior Mind(Reading s) => ProfileTimeline.InnerLife(book, s, "liv", "sol");
        var first = Mind(kind);
        Check.That(first.Appraisals is [{ Impulse: "listen", Basis.Trait: "compassion" }] &&
            Mind(wary).Appraisals is [{ Impulse: "verify" }] && Mind(after).Appraisals.SequenceEqual(first.Appraisals) &&
            first.Layers.Any(l => l.Layer == "Mood") && first.Identity.Any(i => i.Aspect == "Exercise of power") &&
            first.Relationship?.Measures.Any(m => m.Quality == "Desire for proximity") == true &&
            ProfileTimeline.Active(book, kind, "liv", "sol").Directed("kindness") == 61 &&
            ProfileTimeline.Active(book, open, "liv", "sol").Directed("kindness") == 60 &&
            Mind(kind with { CharacterMemories = [] }).Appraisals.Count == 0 &&
            Mind(kind with { ProfileInfluences = [new("liv", "sol", true)] }).Appraisals.Count == 0,
            "The same apology can be received differently. It needs a delivery, respects historical edit revisions and stays private.");
        var expired = kind with { Minute = kind.Minute + 4 * 1440 };
        Check.That(Mind(expired).Layers.Count == 0 && Mind(expired).Appraisals.Count == 1,
            "An interpretation survives the fading mood.");
        var group = ProfileMemoryChecks.Room(true).WithProfileBaseline([
            new("liv", "sol", "contempt", 1, 0, 90), new("liv", null, "selfControl", 1, 0, 90)]);
        var publicCase = StoryEngine.Start(group);
        Check.That(ProfileTimeline.Perspectives(group, publicCase, "liv", "sol")
                .Any(p => p is { Trait: "contempt", Actual: 90, Presentation.LikelyDisplay: < 90, Impression: null }),
            "The setting can shape a possible display without manufacturing testimony.");
    }

    private static void Learning()
    {
        var book = ProfileMemoryChecks.Room().WithProfileBaseline([new("liv", null, "anxiety", 1, 0, 87)]);
        var initial = StoryEngine.Start(book);
        static Reading Continue(Reading s, string input, bool company = false) =>
            ProfileRelationshipChecks.Delivered(s, input, "Which one?", "clarifying", company);
        var state = initial;
        for (int i = 0; i < 5; i++) state = Continue(state, "I insist.");
        var habit = ProfileTimeline.Habits(book, state, "liv", "sol");
        var surprise = Continue(Reload(state), "I apologise.");
        var revised = Continue(surprise, "I apologise.");
        var seen = ProfileTimeline.TestedExpectations(book, surprise, "liv", "sol");
        Check.That(habit.Any(h => h is { After: "Question", Expected: "Pressure", Samples: 4,
                FollowUp: "Question", Later: "Pressure" }) &&
            seen.First() is { Expected: "Pressure", Actual: "Apology", PredictedAt: 5, ObservedAt: 6 } &&
            ProfileTimeline.TestedExpectations(book, Reload(surprise), "liv", "sol").SequenceEqual(seen) &&
            ProfileTimeline.Habits(book, revised, "liv", "sol").All(h => h.Expected != "Pressure") &&
            ProfileTimeline.Habits(book, state with { CharacterMemories = [] }, "liv", "sol").Count == 0 &&
            ProfileTimeline.Habits(book, state, "kim", "sol").Count == 0,
            "A listener can predict a repeated sequence, be mistaken and revise without informing an outsider.");
        var response = CharacterDialogue.Speak(book, Reload(state), "liv", "Which map do you need?", null).State;
        var receipt = SocialDynamics.Transcript(response)?.ProfileReaction?.Strategy;
        Check.That(receipt?.Alternatives.Any(a => a.Projection is { Expected: "Pressure", Later: "Pressure" }) == true &&
            !JsonSerializer.Serialize(receipt).Contains("Which map") &&
            JsonSerializer.Serialize(SocialDynamics.Transcript(Reload(response))?.ProfileReaction?.Strategy) == JsonSerializer.Serialize(receipt),
            $"An eligible decision retains its bounded consequence comparison after a reload. {JsonSerializer.Serialize(receipt)}");
    }

    private static void Persistence()
    {
        BookEdition Disposition(int center) => ProfileMemoryChecks.Room().WithProfileBaseline([
            new("sol", "liv", "coerciveness", 1, 0, 35, true),
            new("sol", "liv", "coerciveness", 1, 1, center, true),
            new("sol", "liv", "coerciveness", 1, 2, 35, true)]);
        var settled = Disposition(35);
        var volatileBook = Disposition(80);
        var prior = StoryEngine.Apply(settled, StoryEngine.Apply(settled, StoryEngine.Start(settled), "b7"), "b7");
        var result = ProfileRelationshipChecks.Delivered(prior, "I insist.", "No.", "refused");
        int? Score(BookEdition b) => ProfileTimeline.Active(b, result, "sol", "liv").Directed("coerciveness");
        Check.That(Score(settled) < Score(volatileBook) &&
            ProfileTimeline.Persistence(settled, result, "sol", "liv", "coerciveness") is { Resistance: 85 } &&
            ProfileTimeline.Persistence(volatileBook, result, "sol", "liv", "coerciveness") is { Resistance: 15 },
            "A historically stable disposition changes less in response to the same event.");
        var weeks = settled.Scenes[0].Actions;
        weeks.Add(new() { Id = "rest-days", Label = "Wait for the tide", Passage = "Several days pass.", Minutes = 4 * 1440 });
        for (int i = 0; i < 7; i++)
            result = ProfileRelationshipChecks.Delivered(StoryEngine.Apply(settled, result, "rest-days"),
                "I insist.", "No.", "refused");
        var retained = ProfileTimeline.Persistence(settled, Reload(result), "sol", "liv", "coerciveness");
        Check.That(retained is { Stage: "Sustained change", Retained: > 6, Days: 28, Experiences: 8 },
            $"A long experience keeps developing after the chapter chart reaches its last minute. Observed {retained}.");
        var revised = result with { ProfileEdits = [new("sol", "liv", "coerciveness", 1,
            ProfileTimeline.Elapsed(settled, result), 24, true, EditRevision: result.Revision)] };
        Check.That(ProfileTimeline.Active(settled, revised, "sol", "liv").Directed("coerciveness") == 24,
            "An explicit edit can interrupt a sustained change.");
    }
}
