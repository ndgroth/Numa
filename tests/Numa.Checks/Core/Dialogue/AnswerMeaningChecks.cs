using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class AnswerMeaningChecks
{
    internal static void Run()
    {
        var archive = Edition("archive", "The amber quill or the violet quill?",
            ["The amber quill.", "A sundrift."], ["The violet quill.", "The night reed."]);
        var orchard = Edition("orchard", "The mossfruit or the moon pear?",
            ["The mossfruit."], ["The moon pear.", "A sundrift."]);
        var pending = Ask(archive);
        var saved = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(pending))!;
        var other = Ask(orchard);
        const string answer = "It's the sundrift.";
        Check.That(SocialDynamics.AnswerTarget(archive.Scenes[0], saved, answer)?.Target == "guide" &&
            Reply(archive, saved, answer) == "left" && Reply(orchard, other, answer) == "right" &&
            Reply(archive, saved, "The first one.") == "left" && Reply(archive, saved, "Not the amber quill.") == "right",
            "an alternate phrase follows the heard question in each book, including after reload and with reversed rules");
        var partial = Speak(archive, saved, "I think it's the night reed.");
        Check.That(Last(partial).Response == "partial" && Reply(archive, partial, "The violet quill.") == "right" &&
            Last(saved).Response == "pending", "qualifying a local alias leaves room for confirmation on this branch");
        try
        {
            SocialDynamics.AnswerTarget(archive.Scenes[0], saved, "It's the quill.");
            throw new InvalidOperationException("The shared name cannot choose the colour.");
        }
        catch (ClarificationNeeded pendingChoice)
        {
            Check.That(pendingChoice.Options.Count == 2 && Last(saved).Response == "pending",
                "a shared term requests clarification without answering");
        }

        var harbour = Edition("harbour", "The ferry or the cost?",
            ["The ferry.", "Vela follows Olin."], ["The cost."]);
        var question = Ask(harbour);
        foreach (var phrase in new[] { "The boat.", "The price.", "The sundrift.", "Olin follows Vela.",
            "The ferry cost.", "The ferry and leave.", "If it's the ferry." })
            Check.That(SocialDynamics.AnswerTarget(harbour.Scenes[0], question, phrase) == null &&
                Last(Speak(harbour, question, phrase)).Response == "pending",
                "a different book's alias, an unsupported paraphrase or a changed assertion cannot answer " + phrase);

        var crossing = Edition("crossing", "The boat or the ferry?", ["The small boat."], ["The old ferry."]);
        var choice = Ask(crossing);
        Check.That(Reply(crossing, choice, "I mean the boat.") == "left" &&
            Reply(crossing, choice, "The ferry.") == "right" && Reply(crossing, choice, "The second one.") == "right",
            "two words for related things can name separate alternatives in a particular story");
    }

    private static Reading Ask(BookEdition book) => StoryEngine.Apply(book, StoryEngine.Start(book), "listen");
    private static SocialChange Last(Reading state) => state.SocialHistory.Last(h => h.Inquiry != null);
    private static Reading Speak(BookEdition book, Reading state, string words) =>
        CharacterDialogue.Speak(book, state, "guide", words, null).State;
    private static string? Reply(BookEdition book, Reading state, string words) =>
        SocialDynamics.Transcript(Speak(book, state, words))?.Key;

    internal static BookEdition Edition(string id, string question, string[] first, string[] second)
    {
        var book = new BookEdition
        {
            Id = id, Title = id, Edition = "1.0", FormatVersion = 19, Author = "Writer", Cover = "cover.png",
            StartScene = "room", Description = question, IncidentalPolicy = new(),
            NarrativeStyle = new() { Perspective = "Third person", Tense = "Past", Tone = "Quiet" },
            Scenes = [new()
            {
                Id = "room", ViewpointId = "ren", ViewpointName = "Ren", Title = "Inside", Location = "Room",
                Passage = "The guide waited for Ren.",
                People = [new() { Id = "guide", Name = "Iris", SubjectName = "Ren", CanConverse = true, HearsSpeech = true }],
                Actions = [
                    new() { Id = "listen", Label = "Listen", Passage = "Ren listened." },
                    new() { Id = "wait", Label = "Wait", Passage = "Ren waited." }
                ],
                World = new() { Social = new() { Conversations = [
                    new("which", "selection", [new("guide", "ren", "say", question)]) { ActionId = "listen",
                        Answers = [new("answered", second) { Reply = "right" }, new("answered", first) { Reply = "left" }] },
                    new("left", "selection", [new("guide", "ren", "say", "The first, then.")]) { ActionId = "wait" },
                    new("right", "selection", [new("guide", "ren", "say", "The second, then.")]) { ActionId = "wait" }
                ] } }
            }]
        };
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book, JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()).Book;
    }
}
