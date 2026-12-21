using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CommitmentQuestionChecks
{
    private static SocialChange Duty(int id, string debtor, string terms, int? due, string status = "accepted",
        bool hidden = false)
    {
        var creditor = debtor == "ori" ? "vela" : "ori";
        return new(0, "chamber", $"agreement-{id}", debtor, creditor, "agreement")
        {
            Promise = new(id, debtor, creditor, terms, due, status)
                { Audience = hidden ? ["vela"] : ["ori", "vela"] }
        };
    }

    internal static async Task RunAsync()
    {
        var book = SocialDynamicsChecks.Edition(23);
        book.Validate();
        var edition = new PublishedBook(book, new WorldGuide(), "deadlines", new Dictionary<string, string>());
        var state = StoryEngine.Start(book) with
        {
            Minute = 12,
            SocialHistory =
            [
                Duty(1, "ori", "Count the chairs", 12),
                Duty(2, "vela", "Open the hall", 12),
                Duty(3, "ori", "Carry the chairs", 13),
                Duty(4, "vela", "Collect the tickets", 42),
                Duty(5, "ori", "Close the hall", 43),
                Duty(6, "vela", "Leave a note", null),
                Duty(7, "ori", "Pack the books", null, "offered"),
                Duty(8, "vela", "Check the gate", 10),
                Duty(8, "vela", "Private completion", 10, "fulfilled", hidden: true),
                Duty(9, "ori", "Return the key", 10, "overdue"),
                Duty(10, "ori", "Old terms", 12, "fulfilled"),
                Duty(11, "vela", "Secret instructions", 12, hidden: true),
                Duty(12, "ori", "Count the coins", 11, "disputed")
            ]
        };
        async Task<string> Ask(string question)
        {
            var start = PreviewNavigation.Open(edition, state);
            var result = await PreviewNavigation.AdvanceAsync(edition, start, null, question,
                () => throw new InvalidOperationException($"A deadline review should not call a provider for “{question}”."));
            var answer = result.Moments[^1].Text;
            Check.That(result.State.Minute == 12 && result.State.Turns.Single().ActionId == CharacterRecall.ActionId &&
                !answer.Contains("Private completion") && !answer.Contains("Old terms") && !answer.Contains("Secret instructions"),
                "recall uses this viewpoint's known commitments without advancing time for " + question);
            return answer;
        }

        foreach (var phrase in new[] { "What's due now?", "Qu’est-ce qui est dû maintenant ?",
            "Which commitments are due next?", "Quels engagements arrivent à échéance en premier ?" })
        {
            var answer = await Ask(phrase);
            Check.That(answer.Contains("Count the chairs") && answer.Contains("Open the hall") &&
                !answer.Contains("Carry the chairs") && !answer.Contains("Check the gate"),
                "include both parties tied at the current deadline for " + phrase);
        }
        foreach (var phrase in new[] { "What is due in the next 30 minutes?",
            "Quels engagements arrivent à échéance dans les 30 prochaines minutes\u202f?" })
        {
            var answer = await Ask(phrase);
            Check.That(answer.Contains("Carry the chairs") && answer.Contains("Collect the tickets") &&
                !answer.Contains("Count the chairs") && !answer.Contains("Close the hall") &&
                answer.IndexOf("Carry", StringComparison.Ordinal) < answer.IndexOf("Collect", StringComparison.Ordinal),
                "include the end of the future window in deadline order for " + phrase);
        }
        foreach (var phrase in new[] { "Which promises have no deadline ?", "Quelles promesses n’ont pas d’échéance ?" })
        {
            var answer = await Ask(phrase);
            Check.That(answer.Contains("Leave a note") && !answer.Contains("Pack the books") &&
                !answer.Contains("Count the chairs"), "an undated offer is not an agreed promise");
        }
        foreach (var phrase in new[] { "Which outcomes are still unconfirmed after the deadline?",
            "Quels résultats restent à confirmer après l’échéance ?" })
        {
            var answer = await Ask(phrase);
            Check.That(answer.Contains("Check the gate") && answer.Contains("Count the coins") &&
                !answer.Contains("Return the key") && !answer.Contains("Open the hall"),
                "distinguish unresolved outcomes from an observed missed deadline");
            if (phrase.StartsWith("Quels", StringComparison.Ordinal))
                Check.That(answer.Contains("résultat non confirmé") && answer.Contains("réalisation contestée"),
                    "French status wording preserves the original terms");
        }
        var mine = await Ask("What is my next deadline?");
        Check.That(mine.Contains("Count the chairs") && !mine.Contains("Open the hall"),
            "the existing personal deadline question keeps its narrower meaning");
        Check.That((await Ask("What is due in the next 1 minute?")).Contains("Carry the chairs") &&
            (await Ask("What is due in the next 1441 minutes?")).Contains("1,440") &&
            (await Ask("Quelles sont les échéances dans les 0 prochaines minutes ?")).Contains("1 440"),
            "bound the review interval without advancing the clock");
        foreach (var invalid in new[] { "What is due in the next -30 minutes?", "What is due in the next 1.5 minutes?",
            "What is due in the next 30 minutes if the bell rings?" })
            Check.That(ReasoningQuestions.Ask(book, state, invalid) == null, "reject malformed or qualified interval " + invalid);
        Console.WriteLine("Passed bilingual deadline reviews, next ties, time windows, undated promises and unverified outcomes.");
    }
}
