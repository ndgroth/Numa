using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class InstallationProfileChecks
{
    internal static void Run()
    {
        const string question = "“Is the tide rising?”";
        const string ruling = "“Mira, your access is denied.”";
        const string instruction = "“Please wait.”";
        const string human = "“Beacon recorded a secret.”";
        const string lines = question + " " + ruling + " " + instruction + " " + human;
        static SpokenSpan At(string text, string speaker) =>
            new(lines.IndexOf(text, StringComparison.Ordinal), text.Length, speaker);

        var book = new BookEdition
        {
            Characters =
            [
                new() { Id = "relay", Name = "Beacon" },
                new() { Id = "pilot", Name = "Mira" }
            ],
            Scenes =
            [
                new() { Id = "alternative", Chapter = 1, ViewpointId = "relay", Passage = question,
                    Speech = [At(question, "relay")] },
                new() { Id = "source", Chapter = 1, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = lines, Speech = [At(question, "relay"), At(ruling, "relay"), At(instruction, "relay"),
                        At(human, "pilot"), new(-1, 100, "relay")] },
                new() { Id = "lock", Chapter = 2, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "Beacon measured the tide. Beacon logged the result. Beacon denied Jules access." },
                new() { Id = "closed", Chapter = 3, ViewpointId = "relay", Passage = "The gate remained closed." },
                new() { Id = "rumour", Chapter = 4, ViewpointId = FullBookCompiler.BaselineId,
                    Passage = "Mira wondered if Beacon recorded her. Beacon might have locked the gate." }
            ]
        };
        var identity = new CastIdentityReview(1,
            [new("harbour", "Beacon", [], null), new("navigator", "Mira", [], null),
                new("west", "West", ["Jules"], null), new("east", "East", ["Jules"], null)],
            [new("relay", "Beacon", "harbour", "bound"), new("pilot", "Mira", "navigator", "bound")], [], []);
        var cast = ProfileCast.Create(book, identity, profiles: [new("Beacon", "harbour.md", [], [])],
            register: """
                {"version":1,"groups":[{"characters":[
                    {"id":"harbour","name":"Beacon","kind":"installation","profile":"cast/harbour.md"}
                ]}]}
                """u8.ToArray());
        var points = InstallationProfiles.Analyse(book, cast, CancellationToken.None);
        var first = points.Where(p => p.Chapter == 1).ToArray();
        Check.That(first.Length == 5 && first.Single(p => p.Trait == "voiceShare") is { Value: 75, SceneId: null } &&
            first.Single(p => p.Trait == "questionRate").Value == 33 &&
            first.Single(p => p.Trait == "instructionRate").Value == 33 &&
            first.Single(p => p.Trait == "accessControl").Value == 33 &&
            first.Single(p => p.Trait == "authority") is { TargetId: "pilot" } &&
            points.All(p => p.ActorId == "relay" && p.Step && p.ThroughChapter == p.Chapter &&
                p.Evidence is { Length: > 0 and <= 600 } && !p.Evidence.Contains("secret", StringComparison.Ordinal)),
            "Installation measures cite attributed lines, prefer source narration and keep an explicit decision directional.");
        Check.That(points.Any(p => p is { Chapter: 2, Trait: "monitoring" }) &&
            points.Any(p => p is { Chapter: 2, Trait: "recordKeeping" }) &&
            points.Any(p => p is { Chapter: 3, SceneId: "closed", Trait: "accessControl" }) &&
            points.All(p => p.Chapter < 4 && (p.Chapter == 1 || p.TargetId == null)) &&
            points.Where(p => p.TargetId == null).All(p => InstallationProfiles.Measures.Any(t => t.Key == p.Trait)) &&
            InstallationProfiles.Measures.All(t => ProfileCharacteristic.ValidKey(t.Key) && !t.Directed) &&
            InstallationProfiles.Analyse(book, ProfileCast.Create(book, identity), CancellationToken.None).Count == 0,
            "Only registered installations get operational measures. Rumours and ambiguous people confer no authority.");
        Console.WriteLine("Passed installation speech, operational cues, private routes and named access decisions.");
    }
}
