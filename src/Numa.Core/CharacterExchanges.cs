namespace Numa.Core;

// These are dispositions for this encounter. The passages are outward responses, suitable
// for the current viewpoint. The private evidence for them stays in the authoring draft.
public sealed record CharacterAgency(string Offers, string Requests, string? OfferPassage = null,
    string? RequestPassage = null, string? CautiousPassage = null, List<string>? SoughtItems = null)
{
    public List<string> RefuseWhen { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Offers is "accept" or "decline" && Requests is "lend" or "decline"
        && (SoughtItems is null || SoughtItems.Count <= 12 && SoughtItems.All(n => !string.IsNullOrWhiteSpace(n) && n.Length <= 60))
        && new[] { OfferPassage, RequestPassage, CautiousPassage }.All(s => s is null || s.Length <= 500 && !string.IsNullOrWhiteSpace(s));
}

internal sealed record SocialResponse(ScenePerson Person, string Kind, string Memory, Guid? ItemId = null);

internal static class CharacterExchanges
{
    internal static StoryAction Offer(BookEdition book, Scene scene, Reading reading, PersonalItem item, ScenePerson person, bool french)
    {
        var returning = item.LentBy == person.Id;
        var cautious = !returning && IsCautious(reading, scene, person);
        var sought = person.Agency?.SoughtItems is not { Count: > 0 } wants || wants.Contains(item.Name, StringComparer.OrdinalIgnoreCase);
        var accepts = returning || !cautious && sought && person.Agency?.Offers == "accept";
        var name = item.Name;
        var passage = returning ? (french ? $"{person.Name} reprend l’objet « {name} »." : $"{person.Name} takes the {name} back.")
            : cautious ? person.Agency?.CautiousPassage ?? (french ? $"{person.Name} hésite et laisse l’objet dans la main tendue." : $"{person.Name} leaves the {name} in the offered hand.")
            : (sought ? person.Agency?.OfferPassage : null) ?? (accepts ? book.NarrativeStyle?.GiveTemplate?.Replace("{recipient}", person.Name, StringComparison.Ordinal)
                ?? (french ? $"{person.Name} accepte l’objet « {name} »." : $"{person.Name} accepts the {name}.")
                : french ? $"{person.Name} refuse l’objet « {name} »." : $"{person.Name} declines the {name}.");
        var subject = person.SubjectName ?? "the other person";
        var kind = returning ? "returned-item" : accepts ? "received-item" : "declined-offer";
        var memory = returning ? $"{subject} returned the {name}." : accepts ? name : $"Declined the {name} that {subject} offered.";
        return new StoryAction
        {
            Id = $"give-{item.Id:N}-{person.Id}", Label = IncidentalActions.HandoffLabel(item, person, french),
            Aliases = person.Aliases.Append(person.Name).SelectMany(who => new[] { $"give {name} to {who}",
                $"give the {name} to {who}", $"offer {name} to {who}", $"offer the {name} to {who}", $"offer {who} the {name}" }
                .Concat(returning ? new[] { $"return {name} to {who}", $"return the {name} to {who}" } : [])).ToList(),
            Passage = Render(passage, person, name),
            WitnessSummary = returning ? $"returned the {name} to {person.Name}" : $"offered the {name} to {person.Name}",
            CharacterReaction = true, Transfer = accepts ? new(item.Id, person.Id) : null,
            AnswersLoanRequest = returning && DueLoan(scene, reading)?.Item.Id == item.Id,
            SocialResponse = new(person, kind, memory, item.Id)
        };
    }

    internal static IEnumerable<StoryAction> Requests(Scene scene, Reading reading)
    {
        foreach (var person in scene.People.Where(p => p.Agency is not null && p.Id != scene.ViewpointId))
        {
            if (!CharacterDialogue.CanConvey(scene,scene.ViewpointId,person.Id)) continue;
            var cautious = IsCautious(reading, scene, person);
            if (cautious)
                yield return new StoryAction { Id = $"apologize-to-{person.Id}", Label = $"Apologize to {person.Name}",
                    Aliases = person.Aliases.Append(person.Name).SelectMany(n => new[]{ $"apologize to {n}", $"apologise to {n}", $"say sorry to {n}" }).ToList(),
                    CharacterReaction = true, Passage = $"{person.Name} hears the apology and acknowledges it with a nod.",
                    Audible = true, WitnessSummary = $"apologized to {person.Name}", SocialResponse = new(person, "accepted-apology", $"{person.SubjectName ?? "The other person"} apologized for the incident.") };
            if (!ScenePossessions.CanTransfer(scene)) continue;
            foreach (var item in reading.PersonalItems.Where(i => i.HolderId == person.Id && IsKnownPossession(scene, reading, person, i)))
            {
                var name = item.Name;
                var lends = !cautious && person.Agency!.Requests == "lend" && (item.LentBy is null || item.LentBy == scene.ViewpointId);
                var passage = cautious ? person.Agency!.CautiousPassage ?? $"{person.Name} holds on to the {name}."
                    : item.LentBy is not null && item.LentBy != scene.ViewpointId ? $"{person.Name} keeps the borrowed {name} safe for its owner."
                    : person.Agency!.RequestPassage ?? (lends ? $"{person.Name} hands over the {name}." : $"{person.Name} keeps the {name}.");
                var subject = person.SubjectName ?? "the other person";
                yield return new StoryAction { Id = $"ask-{person.Id}-{item.Id:N}", Label = $"Ask {person.Name} to lend the {name}",
                    Aliases = person.Aliases.Append(person.Name).SelectMany(n => new[] { $"ask {n} for the {name}", $"ask {n} to borrow the {name}", $"borrow the {name} from {n}", $"borrow {name} from {n}" }).ToList(),
                    CharacterReaction = true, Passage = Render(passage, person, name), Audible = true, WitnessSummary = $"asked {person.Name} to lend the {name}",
                    Transfer = lends ? new(item.Id, scene.ViewpointId) : null,
                    SocialResponse = new(person, lends ? "loaned-item" : "declined-request", lends ? $"Lent the {name} to {subject}." : $"{subject} asked to borrow the {name} and was refused.", item.Id) };
            }
        }
    }

    private static bool IsKnownPossession(Scene scene, Reading reading, ScenePerson person, PersonalItem item) =>
        item.Container is null && (item.SourceId is not null && scene.Possessions.Any(p => p.Id == item.SourceId && p.HolderId == person.Id)
            || item.OriginalOwnerId == person.Id && person.GuardedItems.Contains(item.Name, StringComparer.OrdinalIgnoreCase)
            || reading.CharacterMemories.Any(m => m.CharacterId == scene.ViewpointId && m.SubjectId == person.Id &&
                m.ItemId == item.Id && m.Kind is "gave-item" or "loaned-item" or "returned-item")
            || reading.CharacterMemories.Any(m => m.CharacterId == person.Id && m.SubjectId == scene.ViewpointId &&
                m.ItemId == item.Id && m.Kind == "received-item"));

    internal static IEnumerable<string> Initiative(Scene scene, Reading reading)
    {
        if (DueLoan(scene, reading) is { } loan && CharacterDialogue.CanConvey(scene,loan.Lender.Id,scene.ViewpointId))
            yield return $"{loan.Lender.Name} asks for the {loan.Item.Name} back.";
    }

    private static (ScenePerson Lender, PersonalItem Item)? DueLoan(Scene scene, Reading reading)
    {
        foreach (var item in reading.PersonalItems.Where(i => i.HolderId == scene.ViewpointId && i.LentBy is not null))
        {
            var lender = scene.People.FirstOrDefault(p => p.Id == item.LentBy);
            if (lender is null) continue;
            var loan = reading.CharacterMemories.LastOrDefault(m => m.Kind == "loaned-item" && m.CharacterId == lender.Id && m.ItemId == item.Id);
            if (loan is null || loan.SceneId == scene.Id && !reading.Turns.Any(t => t.Revision > loan.Revision &&
                t.SceneId == scene.Id && t.FromSceneId != scene.Id)) continue;
            return (lender, item);
        }
        return null;
    }

    private static bool IsCautious(Reading reading, Scene scene, ScenePerson person)
    {
        if (person.Agency?.RefuseWhen.Any(reading.Facts.Contains) == true) return true;
        var last = reading.CharacterMemories.LastOrDefault(m => m.CharacterId == person.Id && m.SubjectId == scene.ViewpointId &&
            m.Kind is "noticed-attempt" or "witnessed-attempt" or "accepted-apology" or "returned-item");
        return last?.Kind is "noticed-attempt" or "witnessed-attempt";
    }

    internal static Reading Remember(Reading reading, Scene scene, SocialResponse exchange)
    {
        var person = exchange.Person;
        var memories = new List<CharacterMemory>(reading.CharacterMemories)
        {
            new(person.Id, scene.ViewpointId, exchange.Kind, exchange.Memory, scene.Id, reading.Revision, person.SubjectName, exchange.ItemId)
        };
        var items = reading.PersonalItems;
        if (exchange.ItemId is { } id && exchange.Kind is "received-item" or "returned-item" or "loaned-item")
        {
            var name = items.Single(i => i.Id == id).Name;
            var borrowed = exchange.Kind == "loaned-item";
            memories.Add(new(scene.ViewpointId, person.Id, borrowed ? "received-item" : "gave-item",
                borrowed ? name : $"Handed the {name} to {person.Name}.", scene.Id, reading.Revision, person.Name, id));
        }
        if (exchange.Kind is "loaned-item" or "returned-item")
            items = items.Select(i => i.Id != exchange.ItemId ? i : i with {
                LentBy = exchange.Kind == "returned-item" || i.LentBy == scene.ViewpointId ? null : person.Id }).ToList();
        if (exchange.Kind is "accepted-apology" or "returned-item")
            return reading with { CharacterMemories = memories, PersonalItems = items,
                CharacterBeliefs = reading.CharacterBeliefs.Where(b => !(b.CharacterId == person.Id && b.SubjectId == scene.ViewpointId && b.Kind == person.PickupBeliefKind)).ToList(),
                CharacterTraits = reading.CharacterTraits.Where(t => !(t.CharacterId == person.Id && t.SubjectId == scene.ViewpointId && t.Kind == person.PickupTraitKind)).ToList() };
        return reading with { CharacterMemories = memories, PersonalItems = items };
    }

    private static string Render(string passage, ScenePerson person, string item) =>
        passage.Replace("{item}", item, StringComparison.Ordinal).Replace("{person}", person.Name, StringComparison.Ordinal);
}
