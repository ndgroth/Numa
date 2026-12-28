using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class ProfileDictionChecks
{
    internal static void Run()
    {
        static BookEdition Edition(string[] lines, int chapter = 1, bool main = true, string speaker = "liv",
            bool attributed = true)
        {
            var book = ProfileMemoryChecks.Room();
            var opening = book.Scenes[0];
            book.Scenes[0] = new()
            {
                Id = opening.Id, Chapter = 2, Title = "Meeting", Location = "Station", ViewpointId = "sol",
                ViewpointName = opening.ViewpointName, People = opening.People, Passage = "They meet at a station.",
                Actions = [new() { Id = "rest", Label = "Continue", Passage = "Sol waits.", To = "chapter", Minutes = 1 }]
            };
            var spans = new List<SpokenSpan>();
            var patterns = new List<BehaviorPattern>();
            string text = "";
            foreach (var line in lines)
            {
                string quote = "“" + line + "”";
                if (attributed) spans.Add(new(text.Length, quote.Length, speaker));
                patterns.Add(new(speaker, null, "chapter", text.Length, quote.Length,
                    line.EndsWith('?') ? "question" : "speech", true));
                text += quote + " ";
            }
            book.Scenes.Add(new() { Id = "chapter", Chapter = chapter, Title = "Earlier", Location = "In town",
                ViewpointId = main ? "source-narrator" : "sol", ViewpointName = main ? "Narrator" : "Sol",
                People = [new() { Id = speaker, Name = speaker == "liv" ? "Liv" : "Kim" }],
                Passage = text.Length == 0 ? "The tide turns." : text.TrimEnd(),
                Speech = spans, Actions = [new() { Id = "leave", Label = "Leave", Passage = "They leave.", To = "end" }] });
            return book.WithProfileBaseline([new("liv", "sol", "kindness", 2, 0, 94, true)])
                .WithBehaviorPatterns(patterns);
        }

        string[] polite = ["Would you kindly put the sextant down?", "Please, close the gate.",
            "Could you please pass the scarf?", "May I have a word about the shipment?"];
        string[] terse = ["Give me the log.", "Bring the shovel.", "Show me the sextant.", "Put it down."];
        var first = Edition(polite);
        var second = Edition(terse);
        static Reading Ask(BookEdition book, Reading? input = null) =>
            CharacterDialogue.Speak(book, input ?? StoryEngine.Start(book), "liv", "What do you mean?", null).State;
        static string Reply(Reading state) => SocialDynamics.Transcript(state)?.Detail ?? "";
        var invitation = Ask(first);
        var command = Ask(second);
        Check.That(Reply(invitation).Length > 0 && Reply(command).Length > 0 && Reply(invitation) != Reply(command) &&
            SocialDynamics.Transcript(invitation)?.Response == SocialDynamics.Transcript(command)?.Response &&
            !JsonSerializer.Serialize(invitation).Contains("sextant") &&
            !JsonSerializer.Serialize(command).Contains("sextant") &&
            ProfileTimeline.BehaviorBaseline(first, StoryEngine.Start(first), "liv", "sol").Samples == 0 &&
            ProfileTimeline.Episodes(first, StoryEngine.Start(first), "liv", "sol").Count == 0,
            "The same voluntary answer can sound different before a first encounter. A style prior cannot insert a memory or quotation.");

        var empty = Edition([]);
        foreach (var b in new[] { Edition(polite, chapter: 2), Edition(polite, chapter: 3),
            Edition(polite, main: false), Edition(polite, attributed: false), Edition(polite, speaker: "kim"),
            Edition([polite[0], polite[0], polite[0]]), Edition(polite[..2]) })
            Check.That(Reply(Ask(b)) == Reply(Ask(empty)),
                "Current or later chapters, alternate routes, unattributed speech, and another speaker cannot teach this voice.");
        var start = StoryEngine.Start(first);
        var here = first.FindScene(start.SceneId)!;
        var delivered = invitation with { SocialHistory = [],
            CharacterMemories = invitation.CharacterMemories.Where(m =>
                m.CharacterId == "sol" && m.Kind == "said-to" || m.CharacterId == "liv" && m.Kind == "heard-from").ToList() };
        Check.That(ProfileTimeline.PublishedStyle(first, here, delivered, "liv") is { Lines: 4 } &&
            ProfileTimeline.PublishedStyle(first, here, start, "liv") == null &&
            ProfileTimeline.PublishedStyle(first, here, delivered with { ProfileInfluences = [new("liv", null, true)] }, "liv") == null &&
            ProfileTimeline.PublishedStyle(first, here, delivered with { Directives = [new(0, "sol", "freedom", "faithful")] }, "liv") == null &&
            Reply(JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(invitation))!) == Reply(invitation),
            "The literary register honours the profile switch and faithful mode, and a reload keeps the chosen words.");
        var split = first.WithProfileIdentities(new Dictionary<string, IReadOnlyDictionary<int, string>>
            { ["liv"] = new Dictionary<int, string> { [1] = "one", [2] = "two" } });
        Check.That(Reply(Ask(split)) == Reply(Ask(empty)), "A replacement speaker does not inherit someone else's voice.");
        var inclusive = Edition(["We go together.", "Our route lies east.", "We can wait."]);
        var cautious = StoryEngine.Start(inclusive) with { ProfileEdits = [
            new("liv", "sol", "kindness", 2, 0, 0, true), new("liv", "sol", "trust", 2, 0, 5, true)] };
        Reading Pay(Reading before, string words) => CharacterDialogue.Speak(inclusive, before, "liv", words, null).State;
        var firstAsk = Pay(cautious, "What about my pay?");
        var secondAsk = Pay(firstAsk, "When will you pay me?");
        var thirdAsk = Pay(secondAsk, "What about my wages?");
        Check.That(SocialDynamics.Transcript(firstAsk)?.ProfileReaction?.Strategy?.Immediate == "AskForEvidence" &&
            Reply(firstAsk) != Reply(secondAsk) && ProfileTimeline.Expectations(inclusive, thirdAsk, "sol", "liv")
                .Any(e => e.Revision == 3 && e.Expected == "Question" && e.Samples == 2),
            "An inclusive request for evidence remains a question. Alternative wording preserves what the listener learned.");
        Console.WriteLine("Passed anonymous first encounters, chronology, protected roles, sparse evidence, source privacy and reload.");
    }
}
