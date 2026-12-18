using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ReplyConsequenceChecks
{
    private static async Task DirectRecallAsync(PublishedBook edition, Reading supportive, PublishedBook negotiation,
        Reading alone, Reading deciding, Reading masked, string listener, string speaker)
    {
        static string Ask(PublishedBook book, Reading state, string request)
        {
            var result = ReasoningQuestions.Ask(book.Book, Reload(state), request)
                ?? throw new InvalidOperationException("No recall for " + request);
            Check.That(result.State.Minute == state.Minute && result.State.SceneId == state.SceneId &&
                result.State.CharacterMemories.Count == state.CharacterMemories.Count &&
                result.State.SocialHistory.Count == state.SocialHistory.Count, "no social or time effects from recall");
            return Reload(result.State).Turns.Last().Passage;
        }

        var sent = Ask(edition, supportive, "What did I say to Kit?");
        var heard = Ask(edition, supportive, "What did Kit tell me?");
        var both = Ask(edition, supportive, "Show me my conversation with Kit.");
        Check.That(sent.Contains("Can you help?") && !sent.Contains(Answer) && heard.Contains(Answer) &&
            !heard.Contains("Can you help?") && both.Contains(Answer) && both.Contains("Can you help?") &&
            both.IndexOf("Can you help?", StringComparison.Ordinal) < both.IndexOf(Answer, StringComparison.Ordinal) &&
            Ask(edition, supportive, "What did Kit and I say?") == both &&
            Ask(edition, supportive, "What did we say?") == both,
            "preserve order and separate what I said from what I heard. " + both);
        Check.That(!Ask(edition, masked, "What did Kit tell me?").Contains(Answer) &&
            !Ask(edition, supportive, "What did I hear about the gate?").Contains(Answer) &&
            Ask(negotiation, deciding, "What did Kit say about the gate?").Contains(Offer) &&
            Ask(negotiation, alone, "What did I tell Morgan?").Contains("whether they understood") &&
            !Ask(negotiation, alone, "What did Morgan tell me?").Contains("yourself"),
            "require actual topic matches and distinguish speaking from being understood");

        CharacterMemory Line(string words) => new(listener, speaker, "heard-from", words, supportive.SceneId,
            supportive.Revision, "Kit Lane");
        var mixed = supportive with { CharacterMemories = [.. supportive.CharacterMemories,
            Line("The ferry is late."), Line("A private letter.") with { ReportedBy = speaker },
            Line("Another observer.") with { CharacterId = speaker }, Line("Not yet.") with { Revision = supportive.Revision + 1 },
            Line("Not now.") with { ReceivedAt = supportive.Minute + 1 }, Line("Lost.") with { ConceptOrigin = 5 },
            Line("Incomplete.") with { Kind = "speech-fragment" }, Line("Overheard.") with { Kind = "overheard-speech" },
            Line("The ticket is ready.") with { SubjectId = "second", SubjectName = "Kit Shore" }] };
        var direct = Ask(edition, mixed, "What did I hear directly?");
        Check.That(direct.Contains(Answer) && direct.Contains("ferry") && direct.Contains("ticket") &&
            !new[] { "private", "observer", "Not yet", "Not now", "Lost", "Incomplete", "Overheard" }.Any(direct.Contains) &&
            Ask(edition, mixed, "What did Kit say about the ferry?").Contains("More than one") &&
            Ask(edition, mixed, "What did Kit Lane say about the ferry?").Contains("ferry") &&
            !Ask(edition, mixed, "What did Kit Lane say about the ticket?").Contains("ticket"),
            "keep names separate and exclude indirect, forgotten, future and partial speech");
        var preview = await PreviewNavigation.AdvanceAsync(negotiation, PreviewNavigation.Open(negotiation, deciding),
            null, "What did Kit tell me about the gate?", () => null);
        Check.That(preview.Moments[^1].Text.Contains(Offer) && preview.State.Minute == deciding.Minute &&
            StoryEngine.Available(negotiation.Book, preview.State).Count(a => a.IsReplyFollowUp) == 2,
            "recall through the reader without settling an offer");
        Console.WriteLine("Passed direct speech recall, speaker ambiguity, direction, time, privacy and topic filtering.");
    }
}
