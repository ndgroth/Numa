namespace Numa.Core;

public sealed record ScenePossession(string Id, string Name, string HolderId)
{
    // A reader starting at a later encounter can meet an object already in a
    // different person's hands. Enter never overwrites custody in an ongoing run.
    public string? FirstHolderId { get; init; }
}
public sealed record InitialPlacement(string Id, string Name, string Surface);
public sealed record ItemExchange(string PersonId, string GiveId, string ReceiveId, bool LendGiven = false, bool BorrowReceived = false);
public sealed record ItemHandoff(string ItemId, string FromId, string ToId)
{
    public string? SourceEvent { get; init; }
}
public sealed record SourceHandoff(int EndOffset, string Quote, ItemHandoff Transfer);

internal static class ScenePossessions
{
    internal static bool CanTransfer(Scene scene) =>
        scene.Capabilities?.CanExchange != false && scene.Capabilities?.CanCarry != false;

    internal static bool CanHandOver(Scene scene, Reading state, ItemHandoff handoff) =>
        (handoff.FromId != scene.ViewpointId && handoff.ToId != scene.ViewpointId || CanTransfer(scene)) &&
        CanHandOver(state,handoff) && (handoff.FromId != scene.ViewpointId || scene.Capabilities?.CanUseStorage != false ||
            state.PersonalItems.Any(i => i.SourceId == handoff.ItemId && i.Container == null));

    internal static bool CanHandOver(Reading state, ItemHandoff handoff) => state.PersonalItems.Any(item =>
        item.SourceId == handoff.ItemId && item.HolderId == handoff.FromId && item.Placement is null);

    internal static Reading HandOver(Scene scene, Reading state, ItemHandoff handoff)
    {
        var item = state.PersonalItems.Single(i => i.SourceId == handoff.ItemId &&
            i.HolderId == handoff.FromId && i.Placement is null);
        var moved = item with { HolderId = handoff.ToId, Container = null, Placement = null, LentBy = null };
        var memories = new List<CharacterMemory>(state.CharacterMemories)
        {
            new(handoff.FromId, handoff.ToId, "gave-item", item.Name, scene.Id, state.Revision, ItemId: item.Id),
            new(handoff.ToId, handoff.FromId, "received-item", item.Name, scene.Id, state.Revision, ItemId: item.Id)
        };
        foreach (var witness in scene.People.Where(p => Attention.Sees(scene,handoff.FromId,p.Id) && p.Id != handoff.FromId && p.Id != handoff.ToId))
            memories.Add(new(witness.Id, handoff.FromId, "witnessed-handoff", item.Name, scene.Id, state.Revision, ItemId: item.Id));
        var result = state with { PersonalItems = state.PersonalItems.Select(i => i.Id == item.Id ? moved : i).ToList(), CharacterMemories = memories };
        return handoff.SourceEvent is {} key && !result.Facts.Contains(key) ? result with { Facts = [.. result.Facts.Append(key).Order(StringComparer.Ordinal)] } : result;
    }

    internal static Reading ReadSourceThrough(Scene scene, Reading state, int offset)
    {
        foreach (var source in scene.SourceHandoffs)
        {
            if (source.EndOffset > offset) break;
            var transfer = source.Transfer;
            if (state.Facts.Contains(transfer.SourceEvent!)) continue;
            if (CanHandOver(state, transfer)) state = HandOver(scene, state, transfer);
            else state = state with { Facts = [.. state.Facts.Append(transfer.SourceEvent!).Order(StringComparer.Ordinal)] };
        }
        return state;
    }

    // First encounter establishes custody. Revisiting or switching perspectives
    // preserves every subsequent transfer and placement in this reading.
    internal static Reading Enter(Scene scene, Reading reading)
    {
        if (scene.Possessions.Count == 0) return reading;
        var known = reading.PersonalItems.Select(item => item.SourceId).ToHashSet(StringComparer.Ordinal);
        var added = scene.Possessions.Where(prop => known.Add(prop.Id))
            .Select(prop => new PersonalItem(Guid.NewGuid(), prop.Name, prop.HolderId, scene.Id, OriginalOwnerId: prop.FirstHolderId ?? prop.HolderId)
                { SourceId = prop.Id }).ToArray();
        return added.Length == 0 ? reading : reading with { PersonalItems = [..reading.PersonalItems, ..added] };
    }

    internal static bool CanExchange(Scene scene, Reading state, ItemExchange deal) =>
        CanTransfer(scene) && state.PersonalItems.Any(item => item.SourceId == deal.GiveId && item.HolderId == scene.ViewpointId &&
            (item.Container == null || scene.Capabilities?.CanUseStorage != false)) &&
        state.PersonalItems.Any(item => item.SourceId == deal.ReceiveId && item.HolderId == deal.PersonId);

    internal static Reading Exchange(Scene origin, Reading reading, ItemExchange deal)
    {
        if (!CanExchange(origin, reading, deal)) throw new InvalidOperationException("The items are no longer available for that exchange.");
        var given = reading.PersonalItems.Single(item => item.SourceId == deal.GiveId);
        var received = reading.PersonalItems.Single(item => item.SourceId == deal.ReceiveId);
        var person = origin.People.Single(p => p.Id == deal.PersonId);
        var items = reading.PersonalItems.Select(item =>
            item.Id == given.Id ? item with { HolderId = person.Id, Placement = null, Container = null, LentBy = deal.LendGiven ? origin.ViewpointId : null } :
            item.Id == received.Id ? item with { HolderId = origin.ViewpointId, Placement = null, Container = null, LentBy = deal.BorrowReceived ? person.Id : null } :
            item).ToList();
        return reading with
        {
            PersonalItems = items,
            CharacterMemories = [..reading.CharacterMemories,
                new(person.Id, origin.ViewpointId, "received-item", given.Name, origin.Id, reading.Revision, person.SubjectName, given.Id),
                new(origin.ViewpointId, person.Id, "received-item", received.Name, origin.Id, reading.Revision, person.Name, received.Id),
                new(origin.ViewpointId, person.Id, deal.LendGiven ? "loaned-item" : "gave-item",
                    $"{(deal.LendGiven ? "Lent" : "Gave")} the {given.Name} to {person.Name}.", origin.Id, reading.Revision, person.Name, given.Id),
                new(person.Id, origin.ViewpointId, deal.BorrowReceived ? "loaned-item" : "gave-item",
                    $"{(deal.BorrowReceived ? "Lent" : "Gave")} the {received.Name} to {person.SubjectName ?? "the other person"}.",
                    origin.Id, reading.Revision, person.SubjectName, received.Id)]
        };
    }
}
