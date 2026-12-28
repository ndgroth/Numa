using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class EncounterCoverageChecks
{
    internal static Task RunAsync()
    {
        const string text = "Ara holds the chart toward Pilot. Kit watches both of them.";
        var book = new BookEdition
        {
            Id = "southbank", Edition = "2.0", Title = "Harbour", Author = "Author", StartScene = "u6",
            Cover = "cover.png", Description = "A port.",
            FormatVersion = BookEdition.DeliberationFormat,
            NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Characters = [new() { Id = "a", Name = "Ara" }, new() { Id = "k", Name = "Kit" },
                new() { Id = "p", Name = "Sam", Aliases = ["Pilot"], Portrait = "pilot.png" }, new() { Id = "s", Name = "Sil",
                    Communication = new() { Speaks = [] } }],
            Scenes = [
                new() { Id = "u6", Chapter = 4, Title = "Port", Location = "Door", ViewpointId = "a",
                    ViewpointName = "Ara", Passage = text,
                    Actions = [
                        new() { Id = "t4", Label = "Wait for the boat", Passage = "Pilot’s boat passes beyond the breakwater." },
                        new() { Id = "h7", Label = "Check the chart", Passage = "Ara traces the shoreline on the chart." },
                        new() { Id = "q3", Label = "Read the signature", Passage = "Ara reads Sam's name.", To = "d3" },
                        new() { Id = "r8", Label = "Cross the yard", Passage = "Ara crosses the yard.", To = "d3" },
                        new() { Id = "n", Label = "Leave", Passage = "Ara leaves.", To = "p2" }] },
                new() { Id = "d3", Chapter = 4, Title = "Shed", Location = "Yard", ViewpointId = "a",
                    ViewpointName = "Ara", Passage = "Ara reaches the shed.",
                    Actions = [new() { Id = "f1", Label = "Go back", Passage = "Ara returns to the port.", To = "u6" }] },
                new() { Id = "p2", Chapter = 5, Title = "Road", Location = "Road", ViewpointId = "a",
                    ViewpointName = "Ara", Passage = "The road is empty.", Ending = true }
            ]
        };
        book.Validate();
        var edition = new PublishedBook(book, new(), "same-edition", new Dictionary<string, string>());
        var approval = JsonSerializer.SerializeToNode(new
        {
            version = 1, bookId = book.Id, edition = book.Edition, digest = edition.Digest,
            scenes = new[] { new
            {
                sceneId = "u6", viewpointId = "a", chapter = 4,
                evidence = new { start = 0, length = text.Length, sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))) },
                contacts = new[]
                {
                    new { personId = "p", name = "Pilot", subjectName = "Ara", mode = "conversation", observesActions = false },
                    new { personId = "k", name = "Kit", subjectName = "Ara", mode = "audience", observesActions = true }
                }
            } }
        })!;
        static byte[] Encode(JsonNode node) => JsonSerializer.SerializeToUtf8Bytes(node);
        var additions = EncounterCoverage.Read(edition, Encode(approval));
        Check.That(additions["u6"] is [
            { Id: "p", Name: "Pilot", HearsSpeech: true, CanConverse: true, Aliases.Count: 0 },
            { Id: "k", HearsSpeech: true, CanConverse: false, ObservesActions: true }] &&
            book.Scenes[0].People.Count == 0 &&
            EncounterCoverage.Audit(book) is [{ SceneId: "u6", PreparedContact: false, ScriptedSpeech: false }, { SceneId: "d3" }],
            "A reviewed local audience and conversation are separate. Discovery and loading leave the original edition untouched.");
        var projected = edition.Book.WithReviewedContacts(additions);
        var reading = StoryEngine.Start(projected);
        var scene = projected.FindScene(reading.SceneId)!.At(reading);
        var partner = CharacterDialogue.Partners(scene).Single();
        var contact = CharacterReality.ContactId(scene, partner);
        var past = reading with { ExperienceHistory = [new(0, 0, "u6", "a", "identity", "identity",
            "recognized", "Kit") { SubjectId = "k" }] };
        var disguised = past with { ExperienceHistory = [new(0, 0, "u6", "a", "identity", "identity",
            "alias", "Pilot") { SubjectId = "p" }] };
        var disclosure = scene.Actions.Single(a => a.Id == "q3");
        var invented = new StoryAction { Id = disclosure.Id, Label = disclosure.Label, Passage = disclosure.Passage };
        Check.That(StoryEngine.Available(projected, past).Contains(disclosure) &&
            !StoryEngine.Available(projected, disguised).Contains(disclosure) &&
            CharacterReality.Concealed(scene, past, disclosure.Passage) &&
            !CharacterReality.Eligible(scene, past, invented) && !CharacterReality.Eligible(scene, reading, invented),
            "A new local contact preserves a published reveal. An explicit disguise or invented action still protects the name.");
        Check.That(partner is { Id: "p", Name: "Pilot", Aliases.Count: 0 } && contact != partner.Id &&
            CharacterReality.Contact(scene, contact) == partner.Id &&
            DialogueCast.Portrait(scene, reading, partner.Id, "pilot.png") == null &&
            DialogueCast.For(projected, scene).Single(p => p.Id == "p") is { Name: "Pilot", Portrait: null } &&
            CharacterDialogue.QuotedRequest(scene, "Ask Pilot, “Can we go?”") is { Target: "p", Words: "Can we go?" } &&
            CharacterDialogue.QuotedRequest(scene, "Ask Sam, “Can we go?”") == null &&
            CharacterDialogue.QuotedRequest(scene, "Ask Kit, “Can we go?”") == null &&
            !CharacterDialogue.Contacts(book.FindScene("u6")!.At(reading)).Any(),
            "The live role can speak to the local address alone. Neither a private name, a portrait nor an audience becomes available.");
        var asked = CharacterDialogue.Speak(projected, reading, partner.Id, "Where can we go?", null).State;
        var again = CharacterDialogue.Speak(projected, asked, partner.Id, "Where can we go?", null).State;
        Check.That(SocialDynamics.Transcript(asked) is { Response: "clarifying", Detail: { } first } &&
            SocialDynamics.Transcript(again) is { Response: "clarifying", Detail: { } second } &&
            first != second && !first.Contains("Sam") && !second.Contains("Sam") &&
            ProfileTimeline.Perception(projected, again, "a", "p") == null,
            "The same public address can answer twice without recycling the same line or acquiring a private identity.");

        void Invalid(Action<JsonNode> edit)
        {
            var change = approval.DeepClone();
            edit(change);
            Check.Throws<InvalidDataException>(() => EncounterCoverage.Read(edition, Encode(change)),
                "Only a current, bounded and attributable conversation may change the eligible audience.");
        }
        Invalid(x => x["version"] = 2);
        Invalid(x => x["digest"] = "stale");
        Invalid(x => x["scenes"]![0]!["chapter"] = 5);
        Invalid(x => x["scenes"]![0]!["evidence"]!["sha256"] = new string('0', 64));
        Invalid(x => x["scenes"]![0]!["evidence"]!["length"] = 12);
        Invalid(x => x["scenes"]![0]!["contacts"]![0]!["name"] = "Unknown newcomer");
        Invalid(x => x["scenes"]![0]!["contacts"]![0]!["personId"] = "a");
        Invalid(x => x["scenes"]![0]!["contacts"]![0]!["mode"] = "remote");
        Invalid(x => x["scenes"]![0]!["contacts"]![1]!["personId"] = "p");
        Invalid(x =>
        {
            var speaker = x["scenes"]![0]!["contacts"]![0]!;
            speaker["personId"] = "s";
            speaker["name"] = "Sil";
        });
        Limits(edition with { Book = projected });
        Console.WriteLine("Passed encounter evidence, audience, alias, local departure and speech-channel checks.");
        return Task.CompletedTask;
    }

    private static void Limits(PublishedBook edition)
    {
        var book = edition.Book;
        var port = book.FindScene("u6")!;
        byte[] Data(string action = "t4", string[]? ids = null, string? digest = null, string? hash = null)
        {
            var passage = port.Actions.Single(a => a.Id == action).Passage;
            return JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1, bookId = book.Id, edition = book.Edition, digest = digest ?? edition.Digest,
                stops = new[] { new { sceneId = port.Id, actionId = action, departures = ids ?? ["p"],
                    sha256 = hash ?? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passage))) } }
            });
        }
        foreach (var invalid in new[] { Data("r8"), Data(ids: ["s"]), Data(ids: ["p", "p"]), Data(ids: ["a"]),
            Data(digest: "stale"), Data(hash: new string('0', 64)) })
            Check.Throws<InvalidDataException>(() => EncounterLimits.Read(edition, invalid),
                "A departure requires an exact local outcome and a current contact in this publication.");

        var limits = EncounterLimits.Read(edition, Data());
        Check.That(limits["u6"]["t4"] is ["p"] && EncounterLimits.Read(edition, Data(ids: ["k"]))["u6"]["t4"] is ["k"],
            "A listener can leave independently of the partner.");
        var limited = book.WithContactLimits(limits);
        var start = StoryEngine.Start(limited);
        var ordinary = StoryEngine.Apply(limited, start, "h7");
        var departed = StoryEngine.Apply(limited, start, "t4");
        var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(departed))!;
        Scene At(Reading reading) => limited.FindScene(reading.SceneId)!.At(reading);
        Reading Return(Reading reading) => StoryEngine.Apply(limited, StoryEngine.Apply(limited, reading, "r8"), "f1");
        bool Pilot(Reading reading) => CharacterDialogue.Partners(At(reading)).Any(p => p.Id == "p");
        var outcome = departed.Turns.Single();
        Check.That(Pilot(departed with { Turns = [outcome with { Passage = "The boat stays at the wharf." }] }) &&
            Pilot(departed with { Turns = [outcome with { Attempt = new("departure", "boat", "failure", 10, 87, null) }] }),
            "An action ID alone cannot establish that the participant left.");
        Check.That(Pilot(start) && Pilot(ordinary) && Pilot(Return(ordinary)) && !Pilot(departed) && !Pilot(saved) &&
            At(saved).People is [{ Id: "k", HearsSpeech: true }] && !Pilot(StoryEngine.Apply(limited, saved, "h7")) &&
            Pilot(Return(saved)) && CharacterDialogue.Partners(port.At(saved)).Any(p => p.Id == "p") &&
            StoryEngine.Available(limited, start).Select(a => a.Id).SequenceEqual(StoryEngine.Available(book, start).Select(a => a.Id)),
            "A completed local departure lasts through reload and later choices in that visit. Other visits and menus are unchanged.");
    }
}
