using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ReplyConsequenceChecks
{
    internal static void LiveOffer(BookEdition book, Reading start, string partner)
    {
        var scene = book.FindScene(start.SceneId)!;
        const string words = "I will wait here within 20 minutes.";
        var offered = Reload(CharacterDialogue.Speak(book, start, partner, words, null).State);
        var recall = ReasoningQuestions.Ask(book, offered, "What did I say about the wait?") ??
            throw new InvalidOperationException("The reader could not ask about their own offer.");
        var proposal = Negotiations.Known(offered, scene.ViewpointId).Single(p => p.Status == "offered");
        var waiting = ReasoningQuestions.Ask(book, offered, "Who still needs to answer my offer?");
        Check.That(waiting?.Action.Passage.Contains("Waiting for their answer") == true &&
            waiting.Value.State.Minute == offered.Minute, "identify the respondent without advancing story time");
        var choices = StoryEngine.Available(book, offered);
        var withdraw = choices.SingleOrDefault(a => a.IsReplyFollowUp && a.Id.EndsWith(".withdraw"));
        Check.That(withdraw != null && withdraw.ReplyRecipientId == partner &&
            !choices.Any(a => a.IsReplyFollowUp && a.Id.EndsWith(".accept")) &&
            recall.Action.Passage.Contains(words) &&
            recall.State.Minute == offered.Minute, "direct spoken offers can be recalled and withdrawn by the proposer");
        var missing = offered with { CharacterMemories = offered.CharacterMemories
            .Where(m => m.CharacterId != partner || m.Kind != "heard-from").ToList() };
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book, missing, withdraw!.Id),
            "a bystander's receipt cannot enable a direct negotiation");
        var after = Reload(StoryEngine.Apply(book, recall.State, withdraw!.Id));
        Check.That(Negotiations.Known(after, partner).Single(p => p.Origin == proposal.Origin).Status == "withdrawn" &&
            !StoryEngine.Available(book, after).Any(a => a.Id == withdraw.Id), "withdraw a spoken offer only once");
        Console.WriteLine($"Passed live offer, recall, recipient and withdrawal in {book.Title} chapter {scene.Chapter}.");
    }

    private static async Task ReunionsAsync(PublishedBook edition, PublishedBook negotiation, Reading helped,
        Reading rejected, Reading offered, Reading accepted, string listener, string speaker)
    {
        var grateful = await ChooseAsync(edition, Meet(edition, helped, listener), "thank");
        Check.That(SocialDynamics.Attitude(grateful, speaker, listener) == new SocialAttitude() &&
            Negotiations.Known(grateful, listener).Count == 0 &&
            grateful.CharacterMemories.Any(m => m.CharacterId == speaker && m.Kind == "heard-from" &&
                m.Item.Contains("Thank you")), "express gratitude without assuming a debt or a returned favor");
        var challenged = await ChooseAsync(edition, Meet(edition, rejected, listener), "challenge");
        Check.That(SocialDynamics.Attitude(challenged, listener, speaker).Resentment == 1 &&
            !challenged.SocialHistory.Any(s => s.Response == "apologize"),
            "pushing back does not manufacture an apology");
        var apology = await ChooseAsync(edition, Later(edition, challenged, speaker), "apologize");
        Check.That(SocialDynamics.Attitude(apology, listener, speaker).Resentment == 0,
            "the other person can respond to a challenge at a later meeting");

        Check.That(MenuComposer.Local(negotiation, Meet(negotiation, offered, listener))
            .Count(c => c.ReplyRecipientId == speaker) == 2, "both offer choices reach the same conversation");
        var proposer = Meet(negotiation, offered, speaker);
        var withdrawn = await ChooseAsync(negotiation, proposer, "withdraw");
        Check.That(Negotiations.Known(withdrawn, listener).Single().Status == "withdrawn" &&
            !StoryEngine.Available(negotiation.Book, Later(negotiation, withdrawn, listener)).Any(a => a.IsReplyFollowUp),
            "only a live offer can be withdrawn or accepted");
        var creditor = Later(negotiation, accepted, listener);
        var debtor = Later(negotiation, accepted, speaker);
        var released = await ChooseAsync(negotiation, creditor, "release");
        var admitted = await ChooseAsync(negotiation, debtor, "admit");
        Check.That(Negotiations.Known(released, speaker).Single().Status == "released" &&
            Negotiations.Known(admitted, listener).Single().Status == "broken" &&
            Negotiations.Known(accepted, listener).Single().Status == "accepted" &&
            SocialDynamics.Attitude(admitted, listener, speaker).Trust == -1 &&
            SocialDynamics.Attitude(released, listener, speaker).Trust == 0,
            "release and breach fork from the same accepted promise and preserve the original");
        var action = StoryEngine.Available(negotiation.Book, creditor).Single(a => a.IsReplyFollowUp);
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(negotiation.Book, debtor, action.Id),
            "the person owing the promise cannot release themselves");
        await ClaimAsync(negotiation, accepted, listener, speaker);
        Console.WriteLine("Passed thanks, challenge and later repair, withdrawal, release and admitted breach.");
        var register = SocialDynamicsChecks.Edition(23);
        LiveOffer(register, StoryEngine.Apply(register, StoryEngine.Start(register), "study"), "vela");
    }

    private static async Task ClaimAsync(PublishedBook edition, Reading accepted, string listener, string speaker)
    {
        var book = edition.Book;
        const string claim = "I kept my promise.";
        var swap = StoryEngine.Available(book,accepted).Single(a => a.To != null &&
            edition.Scene(a.To).ViewpointId == speaker && edition.Scene(a.To).Chapter == edition.Scene(accepted.SceneId).Chapter);
        var debtor = Reload(StoryEngine.Apply(book,accepted,swap.Id));
        var said = Reload(CharacterDialogue.Speak(book,debtor,listener,claim,null).State);
        Check.That(!StoryEngine.Available(book,said).Any(a => a.IsReplyFollowUp),
            "a debtor cannot dispute their own report or grant themselves a release");
        var heard = Later(edition,said,listener);
        var dispute = StoryEngine.Suggest(book,heard).Single(a => a.Id.EndsWith(".dispute"));
        var unable = heard with { CharacterMemories=heard.CharacterMemories
            .Where(m => m.CharacterId != listener || m.Item != claim).ToList() };
        foreach (var stale in new[] { unable, heard with { Minute=21 } })
            Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book,stale,dispute.Id),
                "a missing direct receipt or expired duty blocks a stale challenge");
        var released = await ChooseAsync(edition, heard, "release");
        var contested = Reload(StoryEngine.Apply(book,heard,dispute.Id));
        Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book,contested,dispute.Id),
            "a claim can be challenged only once");
        var resolved = await ChooseAsync(edition, contested, "release");
        Check.That(Negotiations.Known(heard,listener).Single().Status=="claimed" &&
            Negotiations.Known(contested,speaker).Single().Status=="disputed" &&
            Negotiations.Known(released,speaker).Single().Status=="released" &&
            Negotiations.Known(resolved,listener).Single().Status=="released" &&
            SocialDynamics.Attitude(contested,listener,speaker)==SocialDynamics.Attitude(heard,listener,speaker),
            "a dispute is neither proof of deceit nor fulfillment, and the creditor can release either path");
    }

    private static Reading Later(PublishedBook edition, Reading current, string actor)
    {
        var next = StoryEngine.Available(edition.Book, current).Single(ReadingControls.Rejoin);
        return Enter(edition, Reload(StoryEngine.Apply(edition.Book, current, next.Id)), actor);
    }
}
