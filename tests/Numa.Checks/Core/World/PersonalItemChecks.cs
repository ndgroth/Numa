using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PersonalItemChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        CheckPlacementIsolation();
        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var reader = new ReaderLibrary(catalog, store, new TestIdentity("reader-a", registered: true), writer, menus);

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
        var book = await reader.StartAsync("gold-rush");
        book = await reader.CustomAsync(book.Id, book.Revision, "use keys");
        book = await reader.CustomAsync(book.Id, book.Revision, "take-room");
        book = await reader.CustomAsync(book.Id, book.Revision, "reach-thursday");
        book = await reader.CustomAsync(book.Id, book.Revision, "pick up the first book of the shelf");
        Check.That(book.Inventory.Contains("first book"), "a book picked up from the shelf is carried");
        if (catalog.Current("gold-rush").Scene("charts").PlaceId is not null)
        {
            var beforePlacement = book.History.Count - 1;
            var original = (await store.GetAsync("reader-a", book.Id)).Save.State.PersonalItems.Single();
            book = await reader.CustomAsync(book.Id, book.Revision, "put the book in my pocket");
            Check.That((await store.GetAsync("reader-a", book.Id)).Save.State.PersonalItems.Single() is { Container: "pocket" } pocketed &&
                pocketed.Id == original.Id, "stowing a carried item by its short name preserves its identity");
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.CustomAsync(book.Id, book.Revision, "put the book on the hall table"),
                "Max cannot reach the hall table from the library");
            book = await reader.CustomAsync(book.Id, book.Revision, "leave the book on the library table");
            Check.That(!book.Inventory.Contains("first book"), "setting the book down removes it from carried inventory");
            var placedSnapshot = book.History.Count - 1;
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.CustomAsync(book.Id, book.Revision, "take the first book from the shelf"),
                "the original copy cannot be duplicated at its former place");
            book = await reader.CustomAsync(book.Id, book.Revision, "read-letter");
            book = await reader.CustomAsync(book.Id, book.Revision, "look on the library table");
            Check.That(book.Paragraphs.Any(p => p.Contains("The first book is on the library table.")), "another library scene shows the placed copy");
            book = await reader.CustomAsync(book.Id, book.Revision, "retrieve the book from the library table");
            var reclaimed = (await store.GetAsync("reader-a", book.Id)).Save.State.PersonalItems.Single();
            Check.That(reclaimed.Id == original.Id && reclaimed.Placement is null && reclaimed.HolderId == original.HolderId, "retrieval preserves the particular copy");
            var oldBranch = await reader.ForkAsync(book.Id, beforePlacement);
            var newBranch = await reader.ForkAsync(book.Id, placedSnapshot);
            Check.That(oldBranch.Inventory.Contains("first book") && !newBranch.Inventory.Contains("first book") &&
                (await store.GetAsync("reader-a", newBranch.Id)).Save.State.PersonalItems.Single().Placement?.Surface == "library table",
                "forking on either side of placement restores the correct custody");
        }

        var reading = await reader.StartAsync("gold-rush");
        reading = await reader.CustomAsync(reading.Id, reading.Revision, "use keys");
        reading = await reader.CustomAsync(reading.Id, reading.Revision, "take-room");
        var observedFork = await reader.ForkAsync(reading.Id, reading.History.Count - 1);
        observedFork = await reader.CustomAsync(observedFork.Id, observedFork.Revision, "follow-graham");
        var observed = await store.GetAsync("reader-a", observedFork.Id);
        Check.That(observed.Save.State.CharacterMemories.Any(m => m.CharacterId == "graham-pike" && m.Kind == "witnessed-action"),
            "an explicitly observable action is remembered by the witness");
        reading = await reader.CustomAsync(reading.Id, reading.Revision, "send-arrival");
        var privateMessage = await store.GetAsync("reader-a", reading.Id);
        Check.That(!privateMessage.Save.State.CharacterMemories.Any(m => m.CharacterId == "graham-pike" && m.Item.Contains("Karla", StringComparison.OrdinalIgnoreCase)),
            "a nearby person does not automatically learn the content or recipient of a private message");
        reading = await reader.CustomAsync(reading.Id, reading.Revision, "consider-household-wages");
        var beforePickup = await store.GetAsync("reader-a", reading.Id);
        reading = await reader.CustomAsync(reading.Id, reading.Revision, "put the toast in my pocket");
        var saved = await store.GetAsync("reader-a", reading.Id);
        Check.That(reading.Inventory.Contains("toast") && saved.Save.State.PersonalItems.Single().Container == "pocket",
            "a plausible object and its pocket location are saved");
        Check.That(saved.Save.State.SceneId == beforePickup.Save.State.SceneId && saved.Save.State.Minute == beforePickup.Save.State.Minute &&
            saved.Save.State.Facts.SequenceEqual(beforePickup.Save.State.Facts) && saved.Revision == beforePickup.Revision + 1,
            "an incidental pickup records a turn without advancing the story, clock or plot facts");
        var beforeGive = reading.History.Count - 1;
        reading = await reader.CustomAsync(reading.Id, reading.Revision, "return-to-garden-path");
        var gift = reading.Choices.Single(choice => choice.Label == "Give the toast to Graham Pike");
        var beforeGift = await store.GetAsync("reader-a", reading.Id);
        reading = await reader.ChooseAsync(reading.Id, reading.Revision, gift.Id);
        saved = await store.GetAsync("reader-a", reading.Id);
        Check.That(!reading.Inventory.Contains("toast") && saved.Save.State.PersonalItems.Single().HolderId == "graham-pike" &&
            saved.Save.State.CharacterMemories.Any(m => m.CharacterId == "graham-pike" && m.Kind == "received-item"),
            "the recipient acquires the object and remembers receiving it");
        Check.That(saved.Save.State.SceneId == beforeGift.Save.State.SceneId && saved.Save.State.Minute == beforeGift.Save.State.Minute &&
            saved.Save.State.Facts.SequenceEqual(beforeGift.Save.State.Facts), "an incidental gift does not advance the arc or clock");
        var giftFork = await reader.ForkAsync(reading.Id, beforeGive);
        var forkData = await store.GetAsync("reader-a", giftFork.Id);
        Check.That(giftFork.Inventory.Contains("toast") && !forkData.Save.State.CharacterMemories.Any(m => m.Kind == "received-item"),
            "forking before a gift restores the object and does not inherit the later memory");

        var visit = await reader.StartAsync("gold-rush", "personal-objects-alternate");
        visit = await reader.CustomAsync(visit.Id, visit.Revision, "put the toast in my handbag");
        visit = await reader.CustomAsync(visit.Id, visit.Revision, "go to the clinic");
        var beforeAttempt = visit.History.Count - 1;
        var sceneBeforeAttempt = await store.GetAsync("reader-a", visit.Id);
        visit = await reader.CustomAsync(visit.Id, visit.Revision, "try to steal the clinician's pen");
        var afterAttempt = await store.GetAsync("reader-a", visit.Id);
        Check.That(visit.Paragraphs.Any(p => p.Contains("slaps", StringComparison.OrdinalIgnoreCase)) &&
            !visit.Inventory.Any(item => item.Contains("pen", StringComparison.OrdinalIgnoreCase)) &&
            afterAttempt.Save.State.CharacterMemories.Any(m => m.CharacterId == "tatiana-von-gorev" && m.Kind == "noticed-attempt") &&
            afterAttempt.Save.State.CharacterBeliefs.Any(b => b.CharacterId == "tatiana-von-gorev" && b.Kind == "guard-belongings") &&
            afterAttempt.Save.State.CharacterTraits.Any(t => t.CharacterId == "tatiana-von-gorev" && t.Kind == "guarded"),
            "a noticed attempt is stopped, remembered and changes the clinician's belief");
        Check.That(afterAttempt.Save.State.SceneId == sceneBeforeAttempt.Save.State.SceneId && afterAttempt.Save.State.Minute == sceneBeforeAttempt.Save.State.Minute &&
            afterAttempt.Save.State.Facts.SequenceEqual(sceneBeforeAttempt.Save.State.Facts), "an observed attempt changes personal context without advancing the arc");
        visit = await reader.CustomAsync(visit.Id, visit.Revision, "finish the appointment");
        Check.That(visit.Paragraphs.Any(p => p.Contains("keeps her pen close", StringComparison.OrdinalIgnoreCase)) &&
            visit.Choices.Any(choice => choice.Label.Contains("about what happened", StringComparison.Ordinal)),
            "the clinician's later observable behaviour and choices reflect the memory");
        visit = await reader.CustomAsync(visit.Id, visit.Revision, "give toast to doctor von gorev");
        var afterGift = await store.GetAsync("reader-a", visit.Id);
        Check.That(!visit.Inventory.Contains("toast") && afterGift.Save.State.PersonalItems.Single().HolderId == "tatiana-von-gorev",
            "the reader can give the carried toast to a present clinician");
        visit = await reader.CustomAsync(visit.Id, visit.Revision, "follow von gorev");
        Check.That(visit.ViewpointName == "Dr. Tatiana Von Gorev" && visit.Inventory.Contains("toast") &&
            visit.KnownFacts.Any(f => f.Contains("Nika", StringComparison.Ordinal) && f.Contains("pen", StringComparison.OrdinalIgnoreCase)) &&
            visit.KnownFacts.Any(f => f.Contains("Cautious", StringComparison.Ordinal) && f.Contains("Nika", StringComparison.Ordinal)) &&
            visit.KnownFacts.All(f => !f.Contains("Max Morrow", StringComparison.Ordinal)),
            "the clinician can recall the attempt and receipt under the name she knows");
        var attemptFork = await reader.ForkAsync(visit.Id, beforeAttempt);
        var before = await store.GetAsync("reader-a", attemptFork.Id);
        Check.That(before.Save.State.CharacterMemories.Count == 0 && before.Save.State.CharacterBeliefs.Count == 0 && before.Save.State.CharacterTraits.Count == 0 &&
            attemptFork.Inventory.Contains("toast"), "forking before an attempt restores character memories, beliefs and inventory");
        Check.That((await reader.GetAsync(visit.Id)).History.Count > attemptFork.History.Count, "forking leaves the original reading intact");
        var (aiWriter, aiMenus) = ProviderStub.Services(http, true);
        var aiReader = new ReaderLibrary(catalog, new MemoryStore(), new TestIdentity("reader-a", registered: true), aiWriter, aiMenus);
        stub.Reply = (instruction, input) => instruction.Contains("Decide whether", StringComparison.Ordinal)
            ? input.GetProperty("item").GetString() == "biscuit" ? """{"plausible":true}""" : """{"plausible":false}"""
            : """{}""";
        var inferred = await aiReader.StartAsync("gold-rush", "personal-objects-alternate");
        inferred = await aiReader.CustomAsync(inferred.Id, inferred.Revision, "take a biscuit");
        Check.That(inferred.Inventory.Contains("biscuit") && stub.LastModel == "test/reasoning" &&
            !stub.LastInput.TryGetProperty("protectedTerms", out _),
            "the reasoning model can approve an unlisted plausible object");
        await Check.ThrowsAsync<InvalidOperationException>(() => aiReader.CustomAsync(inferred.Id, inferred.Revision, "take a unicorn"),
            "a rejected implausible object is not added");
        Check.That(!(await aiReader.GetAsync(inferred.Id)).Inventory.Contains("unicorn"), "rejected objects do not change the reading");
        stub.Reply = (instruction, input) => input.TryGetProperty("observations", out _) ? """{"choices":["choice-1","choice-2"]}""" : """{}""";
        inferred = await aiReader.CustomAsync(inferred.Id, inferred.Revision, "go to the clinic");
        Check.That(inferred.Choices.Any(choice => choice.Label.Contains("Give the biscuit to Dr.", StringComparison.Ordinal)),
            "a usable carried item remains suggested even if the model omits it");
        Console.WriteLine("Passed incidental objects, gifts, witnessed actions, character memory and forks.");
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
