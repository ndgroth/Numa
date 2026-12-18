using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ReplyConsequenceChecks
{
    private static async Task CounteroffersAsync(BookCatalog catalog, PublishedBook edition, Reading deciding, string proposer, string debtor)
    {
        var book = edition.Book;
        Reading Revise(int minutes) => Reload(CharacterDialogue.Speak(book, deciding, debtor,
            $"Only if you check the gate within {minutes} minutes.", null).State);
        var changed = Revise(30);
        var pending = Negotiations.Known(changed, proposer).Single();
        Check.That(pending is { Status: "countered", Deadline: 30 } && pending.Proposer == proposer &&
            pending.Debtor == debtor, "new terms preserve the worker and change the respondent");
        var withdrawn = await ChooseAsync(edition, changed, "withdraw");
        Check.That(Negotiations.Known(withdrawn, debtor).Single().Status == "withdrawn" &&
            StoryEngine.Available(book,changed).Count(c => c.IsReplyFollowUp) == 1, "only the latest proposer can withdraw");
        var next = Later(edition, changed, debtor);
        var query = ReasoningQuestions.Ask(book, next, "Which counteroffers need my answer?");
        Check.That(query?.State.Minute == next.Minute && query?.Action.Passage.Contains("Your answer needed") == true &&
            query?.Action.Passage.Contains("check the gate") == true, "asking for my decisions does not take story time");
        var actions = StoryEngine.Available(book,next).Where(a => a.IsReplyFollowUp).ToArray();
        Check.That(actions.Length == 2 && actions.All(a => a.ReplyAgreementOrigin == pending.Origin &&
            a.ReplyRecipientId == proposer && a.Label.Contains("minute 30")), "only the revised terms may be answered");
        var accept = actions.Single(a => a.Id.EndsWith(".accept"));
        var lost = next with { CharacterMemories = next.CharacterMemories
            .Where(m => m.CharacterId != proposer || !m.Item.StartsWith("Only if")).ToList() };
        var masked = next with { ExperienceHistory = [new(next.Revision, next.Minute, next.SceneId, debtor,
            "stranger", "identity", "unknown", "A stranger") { SubjectId = proposer }] };
        var stale = Later(edition,Revise(31),debtor);
        foreach (var invalid in new[] { lost, masked, stale, next with { Minute = 31 } })
            Check.Throws<InvalidOperationException>(() => StoryEngine.Apply(book,invalid,accept.Id),
                "missing evidence, hidden identity, superseded or expired terms cannot be accepted");
        var late = next with { Minute = 31 };
        Check.That(Negotiations.Hear(book,edition.Scene(next.SceneId),late,debtor,proposer,"I accept.") == late,
            "free speech cannot accept an expired offer either");
        var accepted = await ChooseAsync(edition,next with { Minute = 30 },"accept");
        var declined = await ChooseAsync(edition,next,"decline");
        Check.That(Negotiations.Known(accepted,proposer).Single() is { Status: "accepted", Deadline: 30 } &&
            Negotiations.Known(declined,proposer).Single().Status == "declined",
            "answer at the inclusive deadline or decline the same counteroffer in a different branch");
        await AgreementNotebookChecks.RunAsync(catalog, edition, next, proposer, pending.Origin);

        // A composed answer occurs in the same revision as the initial offer.
        var council = SocialDynamicsChecks.Edition(23);
        var learned = StoryEngine.Apply(council,StoryEngine.Start(council),"study");
        var live = Reload(CharacterDialogue.Speak(council,learned,"vela","I will ring the bell by minute 5.",
            "Only if you ring the bell by minute 9.").State);
        var yes = StoryEngine.Available(council,live).Single(a => a.IsReplyFollowUp && a.Id.EndsWith(".accept"));
        var resolved = Reload(StoryEngine.Apply(council,live,yes.Id));
        Check.That(Negotiations.Known(resolved,"vela").Single() is { Status: "accepted", Deadline: 9 },
            "an immediate spoken counteroffer takes precedence over the original offer");
        Console.WriteLine("Passed counteroffer decisions, shared memory, changed terms, branch isolation and immediate dialogue.");
    }
}
