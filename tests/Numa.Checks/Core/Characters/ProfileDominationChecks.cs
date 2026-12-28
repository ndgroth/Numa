using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ProfileDominationChecks
{
    internal static void Run()
    {
        var original = ProfileMemoryChecks.Room();
        original.Scenes[0].Actions.Add(new() { Id = "command", Label = "Order Liv to wait", Passage = "Sol speaks." });
        var old = new ProfilePoint("sol", "liv", "femdom", 1, 0, 81, true);
        var shared = old with { Trait = "domination" };
        var legacy = original.WithProfileBaseline([old]);
        var neutral = original.WithProfileBaseline([shared]);
        var start = StoryEngine.Start(neutral);
        Check.That(ProfileCharacteristic.Defaults.Count == 88 &&
            ProfileCharacteristic.For("liv").Count(c => c.Label == "Domination") == 1 &&
            ProfileCharacteristic.Find("Femdom interest") == ProfileCharacteristic.Find("Domination") &&
            ProfileCharacteristic.Defaults.All(t => t.Key != "femdom") &&
            ProfileCharacteristic.Find("Domination") is { Key: "domination", Directed: true },
            "There is one shared directed dimension, including legacy imports.");
        var plain = ProfileTimeline.Active(neutral, start, "sol", "liv");
        var specific = ProfileTimeline.Active(legacy, start, "sol", "liv");
        Check.That(plain.Directed("domination") == 81 && plain.Directed("femdom") == null &&
            plain.Directed("authority") == null && plain.Directed("coerciveness") == null &&
            specific.Directed("domination") == 81 && specific.Directed("femdom") == 81 &&
            ProfileTimeline.Active(legacy, start, "liv", "sol").Directed("domination") == null &&
            ProfileTimeline.Graph(legacy, start, "sol", "domination", 1, 0) is [{ Actual: 81 }] &&
            ProfileTimeline.Resolve(legacy, start, "sol", "liv", "domination").Single().Trait == "femdom",
            "A specific source keeps its own key. Ordinary domination implies no specific preference or reciprocal interest.");
        const string ordinary = "Sol's desire to dominate Liv shaped the election.";
        const string explicitText = "Sol's interest in female dominance with Liv was mentioned.";
        var scene = neutral.FindScene(start.SceneId)!;
        Check.That(ProfileTimeline.NarrativeCadence(neutral, scene, start, ordinary) == ProfileCadence.Descriptive &&
            ProfileTimeline.NarrativeCadence(neutral, scene, start, explicitText) != ProfileCadence.Descriptive &&
            ProfileTimeline.NarrativeCadence(legacy, legacy.FindScene(start.SceneId)!, start, explicitText) == ProfileCadence.Descriptive &&
            ProfileTimeline.Psychology(neutral, start, "sol", "liv").Motivations.Any(m =>
                m.Factors.Any(f => f.Trait == "domination" && f.Directed)) &&
            StoryEngine.Available(legacy, start).Select(c => c.Id).SequenceEqual(StoryEngine.Available(neutral, start).Select(c => c.Id)),
            "A political contest can use the general motive without introducing intimate context or unlocking an act.");
        var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(start with
        {
            ProfileEdits = [old with { Value = 0, EditRevision = 0 }]
        }))!;
        var edit = shared with { Value = 67 };
        Check.That(ProfileTimeline.Active(legacy, saved, "sol", "liv").Directed("domination") == 0 &&
            CharacterProfileService.Adjust(saved.ProfileEdits!, edit, false, 8, 0) is [{ Trait: "femdom", Value: 67 }] &&
            CharacterProfileService.Adjust(saved.ProfileEdits!, edit, true, 8, 0).Count == 0 &&
            ProfileTimeline.BindToSource(legacy, edit).Trait == "femdom" &&
            ProfileTimeline.BindToSource(neutral, edit).Trait == "domination" &&
            ProfileTimeline.BindToSource(legacy, edit with { ActorId = "liv", TargetId = "sol" }).Trait == "domination",
            "Editing, removal and reload share a single key and preserve zero without leaking a subtype between people.");
        Check.Throws<InvalidDataException>(() => new ProfilePointValidator(legacy).ValidateAuthorPoints([old, shared]),
            "Two synonyms cannot provide independent author scores at the same moment.");
        Console.WriteLine("Passed neutral domination, legacy specialisation, direction, author and private edits, disclosure and reload.");
    }
}
