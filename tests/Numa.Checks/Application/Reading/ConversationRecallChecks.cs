using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConversationRecallChecks
{
    internal static async Task RunAsync()
    {
        var book = SocialDynamicsChecks.Edition(23);
        book.Validate();
        var edition = new PublishedBook(book, new WorldGuide(), "recall", new Dictionary<string, string>());
        static CharacterMemory Line(string kind, string words, int minute) =>
            new("ori", "vela", kind, words, "chamber", 0, "Vela Dale") { ObservedAt = minute };
        var state = StoryEngine.Start(book) with
        {
            Minute = 12,
            CharacterMemories =
            [
                Line("heard-from", "The key is in Paris.", 5),
                Line("heard-from", "At the bridge.", 2),
                Line("said-to", "Wait for me!", 3),
                Line("heard-from", "We’ll leave together.", 5),
                Line("sent-signal", "raise the flag", 6),
                Line("unshared-speech", "I’ll stay.", 7) with { Confidential = true },
                Line("observed-signal", "shakes her head", 8),
                Line("heard-from", "Do not show.", 0) with { Confidential = true },
                Line("heard-from", "Do not show.", 0) with { ReceivedAt = 13 },
                Line("observed-signal", "Do not show.", 13),
                Line("sent-signal", "Do not show.", 1) with { Revision = 1 },
                Line("heard-from", "Do not show.", 10) with { CharacterId = "tam" },
                Line("heard-from", "Do not show.", 10) with { ReportedBy = "vela" },
                Line("observed-signal", "Do not show.", 10) with { ConceptOrigin = 5 },
                Line("sent-signal", "Do not show.", 10) with { Confidential = true },
                Line("overheard-speech", "Do not show.", 10),
                Line("speech-fragment", "Do not show.", 10)
            ]
        };
        async Task<string> Ask(string question)
        {
            var start = PreviewNavigation.Open(edition, state);
            var result = await PreviewNavigation.AdvanceAsync(edition, start, null, question,
                () => throw new InvalidOperationException("Unexpected provider call for " + question));
            var reloaded = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(result.State))!;
            var turn = reloaded.Turns.Single();
            Check.That(turn.ActionId == CharacterRecall.ActionId && reloaded.Minute == state.Minute &&
                reloaded.SceneId == state.SceneId && reloaded.CharacterMemories.Count == state.CharacterMemories.Count &&
                reloaded.SocialHistory.Count == state.SocialHistory.Count && !turn.Passage.Contains("Do not show.") &&
                result.Moments[^1].Text.Contains(turn.Passage), "safe, replayable recall for " + question);
            return turn.Passage;
        }

        async Task Only(string expected, params string[] questions)
        {
            foreach (var question in questions)
            {
                var answer = await Ask(question);
                Check.That(answer.Contains(expected) && state.CharacterMemories
                    .All(m => m.Item == expected || !answer.Contains(m.Item)), $"one matching memory for {question} Got {answer}");
            }
        }
        await Only("At the bridge.", "What did Vela first say to me?", "What was the first thing Vela told me?",
            "Que m’a dit Vela en premier ?", "Quels ont été les premiers mots de Vela ?");
        await Only("We’ll leave together.", "What did Vela last tell me?", "What were Vela’s last words to me?",
            "What did Vela say to me last?", "Qu’est-ce que Vela m’a dit en dernier ?");
        await Only("The key is in Paris.", "What did Vela first say about the key?", "What did Vela last tell me about the key?",
            "Que m’a dit Vela en dernier à propos de Paris ?");
        await Only("Wait for me!", "What did I first say to Vela?", "What were my first words to Vela?",
            "Qu’ai-je dit à Vela en premier ?", "Quels étaient mes premiers mots à Vela ?");
        await Only("I’ll stay.", "What did I last tell Vela?", "What did I say to Vela last?", "Qu’ai-je dit à Vela en dernier ?");
        Check.That((await Ask("Qu’ai-je dit à Vela en dernier ?")).Contains("si mon interlocuteur a compris"),
            "unshared speech preserves uncertainty in French");
        await Only("raise the flag", "What signals did I send to Vela?", "Quels signes ai-je faits à Vela ?");
        await Only("shakes her head", "What gestures did I see from Vela?", "Quels gestes ai-je vus de la part de Vela ?");
        var gestures = await Ask("Show me the signals with Vela.");
        Check.That(gestures.Contains("raise the flag") && gestures.Contains("shakes her head") &&
            !gestures.Contains("Wait for me!") && !(await Ask("What did we say?")).Contains("raise the flag"),
            "separate signals and speech");
        var silent = CharacterDialogue.Speak(book, StoryEngine.Start(book), "vela", "nods", null, "signal").State;
        Check.That(ReasoningQuestions.Ask(book, silent, "What did I signal to Vela?")?.Action.Passage.Contains("nods") == true &&
            ReasoningQuestions.Ask(book, silent, "What did I first say to Vela?")?.Action.Passage.Contains("nods") == false,
            "a live gesture remains a signal even without a shared language");

        var ambiguous = state with { CharacterMemories = [.. state.CharacterMemories,
            Line("sent-signal", "wave", 11) with { SubjectId = "tam", SubjectName = "Vela Grey" }] };
        Check.That(ReasoningQuestions.Ask(book, ambiguous, "What did Vela first say about the key?")?.Action.Passage
                .Contains("More than one") == true &&
            ReasoningQuestions.Ask(book, ambiguous, "Que m’a dit Vela en premier ?")?.Action.Passage
                .Contains("Plusieurs") == true &&
            ReasoningQuestions.Ask(book, ambiguous, "What did Vela Dale first say?")?.Action.Passage
                .Contains("At the bridge.") == true, "check identity before dates, direction, topic or channel");
        var many = state with { CharacterMemories = [.. Enumerable.Range(1, 9)
            .Select(i => Line("heard-from", $"Phrase {i}.", i))] };
        var recent = ReasoningQuestions.Ask(book, many, "What did Vela say?")!.Value.Action.Passage;
        Check.That(!recent.Contains("Phrase 3.") && recent.Contains("Phrase 4.") && recent.Contains("Phrase 9.") &&
            ReasoningQuestions.Ask(book, many, "What did Vela say first?")!.Value.Action.Passage.Contains("Phrase 1."),
            "first reaches beyond the ordinary six-line review");
        foreach (var request in new[] { "Tell Vela about the bridge", "Signal to Vela", "Fais signe à Vela", "Dis à Vela de partir" })
            Check.That(ReasoningQuestions.Ask(book, state, request) == null, "leave live requests alone");
        Console.WriteLine("Passed first and last exchanges, signals, topic, direction, ambiguity, disclosure and bilingual recall.");
    }
}
