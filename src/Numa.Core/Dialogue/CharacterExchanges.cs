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

internal sealed record SocialResponse(ScenePerson Person, string Kind, string Memory, Guid? ItemId = null,
    int? RepairedAttemptRevision = null, ScenePerson? OriginalGuard = null);

internal static class CharacterExchanges
{
    internal static StoryAction Offer(BookEdition book, Scene scene, Reading reading, PersonalItem item, ScenePerson person, bool french)
    {
        var returning = item.LentBy == person.Id;
        var cautious = !returning && (UnresolvedAttempt(reading, scene, person) != null || Reluctant(reading, scene, person));
        var sought = person.Agency?.SoughtItems is not { Count: > 0 } wants || wants.Contains(item.Name, StringComparer.OrdinalIgnoreCase);
        var accepts = returning || !cautious && sought && person.Agency?.Offers == "accept";
        var name = item.Name;
        var noun = IncidentalActions.HandoffObject(name);
        var passage = returning ? (french ? $"{person.Name} reprend l’objet « {name} »." : $"{person.Name} takes {noun} back.")
            : cautious ? person.Agency?.CautiousPassage ?? (french ? $"{person.Name} hésite et laisse l’objet dans la main tendue." : $"{person.Name} leaves {noun} in the offered hand.")
            : (sought ? person.Agency?.OfferPassage : null) ?? (accepts ? book.NarrativeStyle?.GiveTemplate?.Replace("{recipient}", person.Name, StringComparison.Ordinal)
                ?? (french ? $"{person.Name} accepte l’objet « {name} »." : $"{person.Name} accepts {noun}.")
                : french ? $"{person.Name} refuse l’objet « {name} »." : $"{person.Name} declines {noun}.");
        var subject = person.SubjectName ?? "the other person";
        var kind = returning ? "returned-item" : accepts ? "received-item" : "declined-offer";
        var memory = returning ? $"{subject} returned {noun}." : accepts ? name : $"Declined {noun} that {subject} offered.";
        return new StoryAction
        {
            Id = $"give-{item.Id:N}-{person.Id}", Label = IncidentalActions.HandoffLabel(item, person, french),
            Aliases = person.Aliases.Append(person.Name).SelectMany(who => new[] { $"give {name} to {who}",
                $"give the {name} to {who}", $"offer {name} to {who}", $"offer the {name} to {who}", $"offer {who} the {name}" }
                .Concat(returning ? new[] { $"return {name} to {who}", $"return the {name} to {who}" } : [])).ToList(),
            Passage = Render(passage, person, name),
            WitnessSummary = returning ? $"returned {noun} to {person.Name}" : $"offered {noun} to {person.Name}",
            CharacterReaction = true, Transfer = accepts ? new(item.Id, person.Id) : null,
            AnswersLoanRequest = returning && DueLoan(scene, reading)?.Item.Id == item.Id,
            SocialResponse = new(person, kind, memory, item.Id)
        };
    }

    internal static IEnumerable<StoryAction> Requests(BookEdition book, Scene scene, Reading reading)
    {
        foreach (var person in scene.People.Where(p => p.Agency is not null && p.Id != scene.ViewpointId))
        {
            if (!CharacterDialogue.TryLanguage(scene,scene.ViewpointId,person.Id,out var language)) continue;
            var incident = UnresolvedAttempt(reading, scene, person);
            if (incident != null && !person.Masked &&
                CharacterReality.Identity(reading,person.Id,scene.ViewpointId) is not { State: not "recognized" })
            {
                var french = StoryEnvironment.French(book);
                var words = french ? "Je vous présente mes excuses." : "I'm sorry.";
                if (Attention.Full(scene, reading, scene.ViewpointId, person.Id, language, words, "say", null,
                    reading.Revision, [], namedListener: true))
                    yield return Apology(book, person, incident, french);
            }
            if (!ScenePossessions.CanTransfer(scene)) continue;
            var cautious = incident != null || Reluctant(reading, scene, person) ||
                person.Agency?.RequestPassage == null && CharacterDeliberation.Withdrawn(book,reading,person.Id,scene.ViewpointId);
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

    private static bool Reluctant(Reading reading, Scene scene, ScenePerson person) =>
        person.Agency?.RefuseWhen.Any(reading.Facts.Contains) == true ||
        !Negotiations.Willing(reading, person.Id, scene.ViewpointId);

    private static CharacterMemory? UnresolvedAttempt(Reading reading, Scene scene, ScenePerson person)
    {
        HashSet<int>? repaired = null;
        for (int i = reading.CharacterMemories.Count - 1; i >= 0; i--)
        {
            var memory = reading.CharacterMemories[i];
            if (memory.CharacterId != person.Id || memory.SubjectId != scene.ViewpointId ||
                memory.Kind is not ("noticed-attempt" or "witnessed-attempt" or "accepted-apology") ||
                memory.ReportedBy != null || !KnowledgeHistory.Current(reading, memory) ||
                KnowledgeHistory.LearnedMinute(reading, memory) > reading.Minute) continue;
            if (memory.Kind == "accepted-apology")
            {
                if (memory.RepairedAttemptRevision is not int revision) break;
                (repaired ??= []).Add(revision);
            }
            else if (repaired?.Contains(memory.Revision) != true) return memory;
        }
        return null;
    }

    private static StoryAction Apology(BookEdition book, ScenePerson person, CharacterMemory incident, bool french)
    {
        // A later encounter may use different guard keys. A witness did not
        // acquire the owner's belief or trait when the attempt was observed.
        var guard = incident.Kind == "noticed-attempt"
            ? book.FindScene(incident.SceneId)?.People.Find(p => p.Id == person.Id) : null;
        return new StoryAction
        {
            Id = $"apologize-to-{person.Id}",
            Label = french ? $"Présenter mes excuses à {person.Name}" : $"Apologize to {person.Name}",
            Aliases = person.Aliases.Append(person.Name).SelectMany(n => new[] { $"apologize to {n}", $"apologise to {n}",
                $"say sorry to {n}", $"présenter mes excuses à {n}", $"m'excuser auprès de {n}", $"je m'excuse auprès de {n}" }).ToList(),
            CharacterReaction = true, Audible = true,
            Passage = french ? $"{person.Name} entend les excuses et acquiesce d’un signe de tête."
                : $"{person.Name} hears the apology and acknowledges it with a nod.",
            WitnessSummary = french ? $"a présenté ses excuses à {person.Name}" : $"apologized to {person.Name}",
            SocialResponse = new(person, "accepted-apology", french
                ? $"{person.SubjectName ?? "L’autre personne"} a présenté ses excuses pour l’incident."
                : $"{person.SubjectName ?? "The other person"} apologized for the incident.",
                RepairedAttemptRevision: incident.Revision, OriginalGuard: guard)
        };
    }

    internal static Reading Remember(Reading reading, Scene scene, SocialResponse exchange)
    {
        var person = exchange.Person;
        var memories = new List<CharacterMemory>(reading.CharacterMemories)
        {
            new(person.Id, scene.ViewpointId, exchange.Kind, exchange.Memory, scene.Id, reading.Revision, person.SubjectName, exchange.ItemId)
                { RepairedAttemptRevision = exchange.RepairedAttemptRevision }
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
        if (exchange.OriginalGuard is { } guard)
        {
            var belief = reading.CharacterBeliefs.Find(b => b.CharacterId == person.Id &&
                b.SubjectId == scene.ViewpointId && b.Kind == guard.PickupBeliefKind);
            var trait = reading.CharacterTraits.Find(t => t.CharacterId == person.Id &&
                t.SubjectId == scene.ViewpointId && t.Kind == guard.PickupTraitKind);
            return reading with { CharacterMemories = memories, PersonalItems = items,
                CharacterBeliefs = reading.CharacterBeliefs.Where(b => b != belief || b.Strength > 1)
                    .Select(b => b == belief ? b with { Strength = b.Strength - 1 } : b).ToList(),
                CharacterTraits = reading.CharacterTraits.Where(t => t != trait || t.Value > 1)
                    .Select(t => t == trait ? t with { Value = t.Value - 1 } : t).ToList() };
        }
        return reading with { CharacterMemories = memories, PersonalItems = items };
    }

    private static string Render(string passage, ScenePerson person, string item) =>
        passage.Replace("{item}", item, StringComparison.Ordinal).Replace("{person}", person.Name, StringComparison.Ordinal);
}
