using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConductEvidenceChecks
{
    internal static void Run()
    {
        const string gesture = "Noa tend le médaillon à Ren.";
        const string spoken = "Je connais cette marque.";
        const string passage = "Un 🛶 figure au revers. " + gesture + " Noa pense à sa sœur. «" + spoken + "»";
        const string other = "Noa referme la main.";
        var book = new BookEdition
        {
            Id = "rivage", Edition = "1.1", Title = "Le quai", Author = "Auteur", Cover = "cover.png",
            FormatVersion = BookEdition.DeliberationFormat, Description = "Au port.", StartScene = "u6",
            NarrativeStyle = new() { Tense = "Present", Perspective = "Third", Tone = "Quiet" },
            IncidentalPolicy = new(),
            Characters = [new() { Id = "n", Name = "Noa" }, new() { Id = "r", Name = "Ren" },
                new() { Id = "o", Name = "Ori" }, new() { Id = "a", Name = "Ada" }],
            Scenes = [
                new() { Id = "u6", Chapter = 1, Title = "Le quai", Location = "Port", ViewpointId = "n",
                    ViewpointName = "Noa", Passage = "Ren et Ori regardent Noa. Ada écoute.",
                    People = [new() { Id = "r", Name = "Ren", SubjectName = "Noa", ObservesActions = true },
                        new() { Id = "o", Name = "Ori", SubjectName = "Noa", ObservesActions = true },
                        new() { Id = "a", Name = "Ada", SubjectName = "Noa", HearsSpeech = true }],
                    Actions = [new() { Id = "t4", Label = "Montrer le médaillon à Ren", Passage = passage, To = "x3" },
                        new() { Id = "f1", Label = "Fermer la main", Passage = other, To = "x3" },
                        new() { Id = "p9", Label = "Partir", Passage = "Noa part.", To = "x3" }] },
                new() { Id = "x3", Chapter = 2, Title = "Fin", Location = "Port", ViewpointId = "n",
                    ViewpointName = "Noa", Passage = "Le soleil se couche.", Ending = true }]
        };
        book.Validate();
        var edition = new PublishedBook(book, new(), new string('A', 64), new Dictionary<string, string>());
        static object Citation(string text, string excerpt) => new
        {
            start = text.IndexOf(excerpt, StringComparison.Ordinal), length = excerpt.Length,
            sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(excerpt)))
        };
        var register = JsonSerializer.SerializeToNode(new
        {
            version = 1, bookId = book.Id, edition = book.Edition, digest = edition.Digest,
            actions = new object[] {
                new { sceneId = "u6", actionId = "t4", evidence = Citation(passage, gesture), targetId = "r" },
                new { sceneId = "u6", actionId = "f1", evidence = Citation(other, other) } }
        })!;
        static byte[] Encode(JsonNode node) => JsonSerializer.SerializeToUtf8Bytes(node);
        var actions = ConductEvidence.Read(edition, Encode(register));
        Check.That(actions is [{ Excerpt: gesture, TargetId: "r" }, { Excerpt: other, TargetId: null }],
            "UTF-16 offsets after a supplementary character select exactly the reviewed gesture and optional target.");
        var linked = book.WithVisibleActions(actions);
        var opening = StoryEngine.Start(linked);
        var shown = StoryEngine.Apply(linked, opening, "t4");
        var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(shown))!;
        var seen = saved.CharacterMemories.Where(m => m.Kind == "witnessed-action").ToArray();
        Check.That(seen.Select(m => m.CharacterId).Order().SequenceEqual(["o", "r"]) &&
            seen.All(m => m is { Revision: 1, SubjectId: "n", SceneId: "u6", TriggerActionId: "t4", Item: gesture }) &&
            !StoryEngine.Apply(linked, opening, "p9").CharacterMemories.Any(m => m.Kind == "witnessed-action") &&
            !StoryEngine.Apply(book, opening, "t4").CharacterMemories.Any(m => m.Kind == "witnessed-action"),
            "Only actual watchers receive the excerpt. The unselected action, thoughts and quotation grant no observation.");

        void Reject(Action<JsonNode> edit)
        {
            var change = register.DeepClone();
            edit(change);
            Check.Throws<InvalidDataException>(() => book.WithVisibleActions(ConductEvidence.Read(edition, Encode(change))),
                "Only intact cited, uniquely bound, nonverbal gestures are valid.");
        }
        Reject(x => x["digest"] = "stale");
        Reject(x => x["version"] = 2);
        Reject(x => x["actions"]![0]!["actionId"] = "p9");
        Reject(x => x["actions"]![0]!["targetId"] = "absent");
        Reject(x => x["actions"]![0]!["trait"] = "attention");
        Reject(x => x["actions"]![0]!["evidence"]!["sha256"] = new string('0', 64));
        Reject(x => x["actions"]![0]!["evidence"]!["start"] = int.MaxValue);
        Reject(x => x["actions"]![0]!["evidence"] = JsonSerializer.SerializeToNode(Citation(passage, spoken)));
        Reject(x => x["actions"]![1] = x["actions"]![0]!.DeepClone());
        Check.Throws<InvalidDataException>(() => ConductEvidence.Read(edition, new byte[ConductEvidence.MaximumBytes + 1]),
            "Oversize registers fail before parsing.");
        Check.Throws<OperationCanceledException>(() => ConductEvidence.Read(edition, Encode(register), new(true)),
            "Cancellation prevents binding.");
        Console.WriteLine("Passed visible action citations, sightlines, targets, reload and publication checks.");
    }
}
