using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class CharacterAgencyChecks
{
    internal static void Run()
    {
        var clerk = new ScenePerson { Id = "clerk", Name = "Liv", SubjectName = "Ada",
            Agency = new("accept", "lend") { RefuseWhen = ["locked"] },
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

        static Reading Reload(Reading state) =>
            JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        bool CanApologize(Reading state, string who = "Liv") =>
            StoryEngine.ResolveCustom(book, state, $"say sorry to {who}") != null;
        bool Lends(Reading state) => Act(state, "ask Liv for the chalk").PersonalItems.Single(i => i.Id == chalk.Id).LentBy == clerk.Id;

        var locked = opening with { Facts = ["locked"] };
        var lockedAfter = Act(caught with { Facts = ["locked"] }, "apologize to Liv");
        Check.That(!CanApologize(locked) && !CanApologize(lockedAfter) && !Lends(lockedAfter) &&
            Lends(lockedAfter with { Facts = [] }), "an authored refusal neither creates a grievance nor yields to an apology");
        var observed = caught.CharacterMemories.Single(m => m.Kind == "noticed-attempt");
        Check.That(!CanApologize(opening with { CharacterMemories = [observed] }) &&
            !CanApologize(caught with { CharacterMemories = [observed with { ReceivedAt = caught.Minute + 1 }] }) &&
            !CanApologize(caught with { CharacterMemories = [observed with { ConceptOrigin = 55 }] }) &&
            !CanApologize(caught with { CharacterMemories = [observed with { ReportedBy = porter.Id }] }),
            "future, forgotten and secondhand incidents do not create an apology");

        var twice = IncidentalActions.PickUp(book, caught, new("chalk", null)).State;
        var partial = Reload(Act(twice, "apologise to Liv"));
        var witness = Act(partial, "say sorry to Emil");
        var full = Reload(Act(witness, "apologize to Liv"));
        Check.That(partial.CharacterBeliefs.Single().Strength == 1 && partial.CharacterTraits.Single().Value == 1 &&
            !Lends(partial) && IncidentalActions.ObservableBehavior(first, partial).Contains(clerk.LaterBehavior!) &&
            CanApologize(witness, "Emil") && witness.CharacterBeliefs.Single().Strength == 1 &&
            !CanApologize(full) && Lends(full) && full.CharacterBeliefs.Count == 0 && full.CharacterTraits.Count == 0 &&
            full.CharacterMemories.Where(m => m.Kind == "accepted-apology" && m.CharacterId == clerk.Id)
                .Select(m => m.RepairedAttemptRevision).SequenceEqual([(int?)twice.Revision, caught.Revision]) &&
            CanApologize(full,"Emil") && !CanApologize(Act(full, "apologize to Emil"),"Emil") &&
            twice.CharacterBeliefs.Single().Strength == 2,
            "each acknowledgement repairs one incident for one person after reload and preserves the earlier branch");
        var legacy = Reload(partial with { CharacterMemories = partial.CharacterMemories.Select(m =>
            m with { RepairedAttemptRevision = null }).ToList(), CharacterBeliefs = [], CharacterTraits = [] });
        var repeat = IncidentalActions.PickUp(book, legacy, new("chalk", null)).State;
        Check.That(Lends(legacy) && !CanApologize(legacy) && CanApologize(repeat) &&
            !CanApologize(Reload(Act(repeat, "apologize to Liv"))),
            "legacy broad apologies settle previous attempts while a subsequent incident opens its own grievance");

        var grudge = new SocialChange(0, first.Id, "grudge", clerk.Id, first.ViewpointId, "reaction")
            { Attitude = new() { Resentment = 3 } };
        var wary = opening with { SocialHistory = [grudge] };
        var refused = Act(wary, "offer the apple to Liv");
        var restored = wary with { SocialHistory = [grudge, grudge with { Attitude = new(Trust: 1) { Resentment = 3 } }] };
        Check.That(!CanApologize(wary) && !Lends(wary) && refused.PersonalItems.Single(i => i.Id == apple.Id).HolderId == "ada" &&
            Lends(restored) && Act(restored, "offer the apple to Liv").PersonalItems.Single(i => i.Id == apple.Id).HolderId == clerk.Id,
            "willingness affects voluntary loans and offers independently of the guarded item incident");
        var borrowed = caught with { SocialHistory = [grudge], Facts = ["locked"],
            PersonalItems = [apple with { LentBy = clerk.Id }, chalk] };
        var returned = Act(borrowed, "return the apple to Liv");
        Check.That(returned.PersonalItems.Single(i => i.Id == apple.Id) is { HolderId: "clerk", LentBy: null } &&
            CanApologize(returned) && returned.CharacterBeliefs.Single().Strength == 1 &&
            returned.CharacterTraits.Single().Value == 1 && !Lends(returned with { Facts = [], SocialHistory = [] }),
            "returning a loan is always possible and cannot clear unrelated damage");

        var mistaken = new CharacterExperience(caught.Revision, caught.Minute, first.Id, clerk.Id,
            first.ViewpointId, "identity", "mistaken", "A stranger") { SubjectId = first.ViewpointId };
        var quiet = new Scene { Id = first.Id, ViewpointId = first.ViewpointId, People = [clerk], Actions = first.Actions,
            World = new() { Social = new() { Attention = [new(clerk.Id, "The wall.") { Barrier = "wall", SpeakerId = first.ViewpointId }] } } };
        var isolated = new BookEdition { Id = book.Id, Edition = book.Edition, Scenes = [quiet, next] };
        Check.That(!CanApologize(caught with { ExperienceHistory = [mistaken] }) &&
            CanApologize(caught with { ExperienceHistory = [mistaken with { Minute = caught.Minute + 1 }] }) &&
            StoryEngine.ResolveCustom(isolated, caught, "apologize to Liv") == null,
            "a listener must recognize and hear the speaker before acknowledging an apology");
        var laterClerk = new ScenePerson { Id = clerk.Id, Name = clerk.Name, SubjectName = clerk.SubjectName,
            Agency = clerk.Agency, PickupBeliefKind = "guard-bags", PickupTraitKind = "wary" };
        var french = new BookEdition { Id = book.Id, Edition = book.Edition,
            NarrativeStyle = new() { Voice = new() { Language = "fr" } },
            Scenes = [first, new() { Id = next.Id, ViewpointId = next.ViewpointId, People = [laterClerk], Actions = next.Actions }] };
        var away = Act(caught, "walk-on");
        var apology = StoryEngine.ResolveCustom(french, away, "Je m'excuse auprès de Liv.");
        var acknowledged = StoryEngine.Apply(french, away, apology!);
        Check.That(apology == "apologize-to-clerk" && acknowledged.Turns[^1].Passage.Contains("entend les excuses") &&
            acknowledged.CharacterBeliefs.Count == 0 && acknowledged.CharacterTraits.Count == 0,
            "a French apology in another scene repairs the original guard keys");
    }
}
