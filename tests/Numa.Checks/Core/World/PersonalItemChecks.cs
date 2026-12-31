using Numa.Core;

namespace Numa.Checks;

internal static class PersonalItemChecks
{
    internal static void Run()
    {
        CheckPlacementIsolation();
        var firstBook = IncidentalActions.ParsePickup("pick up the first book of the shelf");
        Check.That(firstBook?.Name == "first book", "the requested book and its modifier are extracted");
        Check.That(IncidentalActions.ParsePickup("take a slice of toast")?.Name == "slice of toast", "object descriptions retain their contents");
        Check.That(IncidentalActions.IsProtected(new BookEdition(), IncidentalActions.ParsePickup("pick up the key")!), "legacy story-critical keys remain protected");
        var unobservedScene = new Scene { Id = "unobserved", Title = "Office", Location = "Office", Chapter = 1,
            Passage = "A pen is on the table.", IncidentalItems = ["pen"],
            People = [new ScenePerson { Id = "clinician", Name = "Clinician", GuardedItems = ["pen"], NoticesPickup = false }] };
        var unobservedBook = new BookEdition { Id = "unobserved-book", Edition = "1.0", AllowIncidentalItems = true, Scenes = [unobservedScene] };
        var unobservedState = new Reading { Id = Guid.NewGuid(), BookId = unobservedBook.Id, Edition = unobservedBook.Edition, SceneId = unobservedScene.Id };
        var unobserved = IncidentalActions.PickUp(unobservedBook, unobservedState, IncidentalActions.ParsePickup("steal the pen")!).State;
        Check.That(unobserved.PersonalItems.Single().Name == "pen" && unobserved.PersonalItems.Single().OriginalOwnerId == "clinician" &&
            !IncidentalActions.CanAttempt(unobservedBook, unobservedScene, unobserved, IncidentalActions.ParsePickup("take the pen")!) &&
            unobserved.CharacterMemories.Count == 0 && unobserved.CharacterBeliefs.Count == 0,
            "an unobserved attempt does not create a witness or a belief");
        Console.WriteLine("Passed pickup parsing, unwitnessed custody and placement isolation across viewpoints.");
    }

    private static void CheckPlacementIsolation()
    {
        var prop = new ScenePossession("shop-stamp", "brass stamp", "clerk");
        var clerk = new ScenePerson { Id = "clerk", Name = "The clerk" };
        var office = new Scene { Id = "office", Title = "Office", Location = "Office", PlaceId = "shop-office", ViewpointId = clerk.Id,
            Surfaces = ["drawer", "desk"], Possessions = [prop], Actions = [new() { Id = "leave", To = "upstairs" }] };
        var upstairs = new Scene { Id = "upstairs", Title = "Office", Location = "Office", ViewpointId = "visitor",
            Surfaces = ["drawer", "desk"], IncidentalItems = ["stamp"], Actions = [new() { Id = "visit", To = "visitor-office" }] };
        var visitor = new Scene { Id = "visitor-office", PlaceId = office.PlaceId, Location = "Office", ViewpointId = "visitor",
            People = [clerk], Surfaces = ["drawer", "desk"], Possessions = [prop], Actions = [new() { Id = "leave", To = upstairs.Id }] };
        var book = new BookEdition { Id = "shop", Edition = "1.0", AllowIncidentalItems = true, Scenes = [office, upstairs, visitor] };
        var stamp = new PersonalItem(Guid.NewGuid(), prop.Name, clerk.Id, office.Id, OriginalOwnerId: clerk.Id) { SourceId = prop.Id };
        var state = new Reading { Id = Guid.NewGuid(), SceneId = office.Id, Edition = book.Edition, BookId = book.Id, PersonalItems = [stamp] };
        var placed = IncidentalActions.TryPlace(book, office, state, "put the stamp in the drawer")!.Value.State;
        var away = StoryEngine.Apply(book, placed, "leave");
        Check.That(!IncidentalActions.VisiblePlacements(upstairs, away, "drawer", inside: true).Any() &&
            !IncidentalActions.CanAttempt(book, upstairs, away, IncidentalActions.ParsePickup("retrieve the stamp from the drawer")!) &&
            IncidentalActions.CanAttempt(book, upstairs, away, IncidentalActions.ParsePickup("take a stamp")!),
            "an identically named office has separate furniture and can supply its own ordinary stamp");
        var returned = StoryEngine.Apply(book, away, "visit");
        Check.That(returned.PersonalItems.Count == 1 && returned.PersonalItems.Single().HolderId is null &&
            !IncidentalActions.VisiblePlacements(visitor, returned).Any() && !IncidentalActions.VisiblePlacements(visitor, returned, "drawer").Any() &&
            !IncidentalActions.CanAttempt(book, visitor, returned, IncidentalActions.ParsePickup("take the polished brass stamp")!),
            "an authored possession cannot reappear in its first owner's hand or be duplicated by renaming it");
        var inspected = SceneObservation.TryObserve(book, new WorldGuide(), returned, "look inside the drawer")!.Value;
        Check.That(inspected.Action.Passage == "The brass stamp is in the drawer." &&
            IncidentalActions.MemoriesFor(visitor, inspected.State).Single() == "Saw the brass stamp in the drawer.",
            "opening the container establishes a past observation without revealing who put the stamp there");
        var recovered = IncidentalActions.PickUp(book, inspected.State, IncidentalActions.ParsePickup("retrieve the stamp from the drawer")!).State;
        Check.That(recovered.PersonalItems.Single() is { HolderId: "visitor", Placement: null, SourceId: "shop-stamp" } moved &&
            moved.Id == stamp.Id && !IncidentalActions.VisiblePlacements(visitor, recovered, "drawer", inside: true).Any(),
            "another viewpoint can remove the original authored item from the drawer");
    }
}
