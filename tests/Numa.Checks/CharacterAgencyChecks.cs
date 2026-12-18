using Numa.Core;

namespace Numa.Checks;

internal static class CharacterAgencyChecks
{
    internal static void Run()
    {
        var clerk = new ScenePerson { Id = "clerk", Name = "Liv", SubjectName = "Ada", Agency = new("accept", "lend"),
            ObservesActions = true, GuardedItems = ["chalk"], NoticesPickup = true, PickupReaction = "Liv covers the chalk.", LaterBehavior = "Liv keeps the chalk close." };
        var porter = new ScenePerson { Id = "porter", Name = "Emil", SubjectName = "Ada", Agency = new("decline", "decline",
            OfferPassage: "Emil points to his full hands."), ObservesActions = true };
        var first = new Scene { Id = "quay", Location = "Quay", Title = "Quay", ViewpointId = "ada",
            People = [clerk, porter], IncidentalItems = ["chalk"], Possessions = [new("chalk-stub", "chalk", "clerk")],
            Actions = [new StoryAction { Id = "walk-on", Label = "Walk on", Passage = "Ada steps onto the landing.", To = "landing" }] };
        var next = new Scene { Id = "landing", Location = "Landing", Title = "Landing", ViewpointId = "ada", People = [clerk],
            Actions = [new StoryAction { Id = "return-to-quay", Label = "Walk to the quay", Passage = "The quay comes into view.", To = first.Id }] };
        var book = new BookEdition { Id = "agency", Edition = "1.0", AllowIncidentalItems = true, Scenes = [first, next] };
        var chalk = new PersonalItem(Guid.NewGuid(), "chalk", "clerk", first.Id, OriginalOwnerId: "clerk") { SourceId = "chalk-stub" };
        var apple = new PersonalItem(Guid.NewGuid(), "apple", "ada", first.Id);
        var concealed = new PersonalItem(Guid.NewGuid(), "letter", "clerk", first.Id);
        var opening = new Reading { Id = Guid.NewGuid(), BookId = book.Id, Edition = book.Edition, SceneId = first.Id,
            PersonalItems = [apple, chalk, concealed], CharacterMemories =
            [new("clerk", "porter", "received-item", "letter", first.Id, 0, "Emil", concealed.Id)] };

        Reading Act(Reading r, string input) => StoryEngine.Apply(book, r, StoryEngine.ResolveCustom(book, r, input)
            ?? throw new InvalidOperationException($"Unavailable choice '{input}'"));
        var declined = Act(opening, "offer the apple to Emil");
        Check.That(declined.PersonalItems.Single(i => i.Id == apple.Id).HolderId == "ada" &&
            declined.Turns[^1].Passage == "Emil points to his full hands.", "a busy person's refusal leaves the item with its holder");
        var accepted = Act(opening, "offer the apple to Liv");
        Check.That(accepted.PersonalItems.Single(i => i.Id == apple.Id).HolderId == "clerk" &&
            StoryEngine.ResolveCustom(book, accepted, "ask Liv for the apple") is not null &&
            StoryEngine.ResolveCustom(book, accepted, "ask Liv for the letter") is null,
            "giving an object establishes who received it, while someone else's private exchange stays undisclosed");
        var caught = IncidentalActions.PickUp(book, opening, new("chalk", null)).State;
        var cautious = Act(caught, "ask Liv for the chalk");
        Check.That(cautious.PersonalItems.Single(i => i.Id == chalk.Id).HolderId == "clerk" && cautious.SceneId == first.Id &&
            StoryEngine.ResolveCustom(book, cautious, "apologize to Emil") is not null, "a noticed attempt changes both the owner's loan decision and a witness's recollection");
        var repaired = Act(cautious, "apologize to Liv");
        var loan = Act(repaired, "borrow chalk from Liv");
        Check.That(loan.PersonalItems.Single(i => i.Id == chalk.Id) is { HolderId: "ada", LentBy: "clerk" } &&
            loan.CharacterMemories.Any(m => m.Kind == "noticed-attempt") &&
            !IncidentalActions.ObservableBehavior(first, loan).Any(), "an acknowledged apology restores an ordinary loan without erasing its history");
        var reunion = Act(loan, "walk-on");
        Check.That(IncidentalActions.ObservableBehavior(next, reunion).Contains("Liv asks for the chalk back."), "a lender initiates the later conversation");
        Check.That(StoryEngine.Suggest(book, reunion).Any(a => a.AnswersLoanRequest), "the menu lets the reader answer the lender's request");
        var settled = Act(reunion, "return the chalk to Liv");
        Check.That(settled.PersonalItems.Single(i => i.Id == chalk.Id) is { HolderId: "clerk", LentBy: null } &&
            !IncidentalActions.ObservableBehavior(next, settled).Any() && settled.SceneId == next.Id, "returning the same item settles the reminder without moving the plot");
    }
}
