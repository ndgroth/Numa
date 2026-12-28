using System.Text.RegularExpressions;

namespace Numa.Core;

public sealed record PickupIntent(string Name, string? Container, string? Source = null, bool Particular = true, bool ExistingOnly = false)
{
    public bool PersonalStorageRequest { get; init; }
    internal bool FromStorage { get; init; }
    internal bool HeldOnly { get; init; }
    internal string? SourcePreposition { get; init; }
    internal bool French { get; init; }
}

public static partial class IncidentalActions
{
    internal const int MaximumItems = 40;
    public static PickupIntent? ParsePickup(string request)
    {
        var text = request.Trim();
        if (text.Length is 0 or > 200 || Compound().IsMatch(text) || text.Any(char.IsControl)) return null;
        if (text.Contains('«') || text.Contains('“'))
        {
            bool inFrench = text.Contains('«');
            var choice = (inFrench ? FrenchStorageChoice() : EnglishStorageChoice()).Match(text);
            return choice.Success ? new PickupIntent(choice.Groups["item"].Value, choice.Groups["container"].Value, ExistingOnly: true)
                { French = inFrench, HeldOnly = true, PersonalStorageRequest = !inFrench } : null;
        }
        var match = MoveStoredItem().Match(text);
        if (!match.Success) match = StorePattern().Match(text);
        if (!match.Success) match = WithdrawPattern().Match(text);
        if (!match.Success) match = TakePattern().Match(text);
        var french = !match.Success;
        if (french) match = FrenchMoveStoredItem().Match(text);
        if (!match.Success) match = FrenchStore().Match(text);
        if (!match.Success) match = FrenchRetrieval().Match(text);
        if (!match.Success) match = FrenchTake().Match(text);
        if (!match.Success) return null;
        string? container = match.Groups["container"].Success ? match.Groups["container"].Value.ToLowerInvariant() : null;
        var objectPhrase = match.Groups["item"].Value.Trim().ToLowerInvariant();
        var name = WithoutArticle(objectPhrase,french);
        if (name.Length is < 2 or > 60 || !ItemName().IsMatch(name)) return null;
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 6 || words[0] is "it" or "them" or "ça" or "cela" or "out" || Qualifier().IsMatch(name)) return null;
        var source = match.Groups["source"].Value.Trim().ToLowerInvariant();
        var personal = match.Groups["worn"].Success;
        if (personal && match.Groups["position"].Value.ToLowerInvariant() is "sur" or "off") return null;
        var position = match.Groups["position"].Value.ToLowerInvariant() switch
        {
            "sur" or "on" or "off" => "on",
            "dans" or "out of" => "in",
            _ => null
        };
        return new(name, container, source.Length == 0 ? null : source,
            objectPhrase.Split(' ',2)[0] is not ("a" or "an" or "some" or "un" or "une" or "des"),
            personal || match.Groups["retrieve"].Success || french && source.Length!=0)
        {
            PersonalStorageRequest=match.Groups["personal"].Success,FromStorage=personal,
            SourcePreposition=position,French=french
        };
    }

    public static bool IsProtected(BookEdition book, PickupIntent intent)
    {
        var terms = book.IncidentalPolicy?.ProtectedTerms ?? LegacyIncidentalPolicy.ProtectedTerms.AsEnumerable();
        return terms.Any(term => Regex.IsMatch(intent.Name, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(term)}(?![\p{{L}}\p{{N}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    // A final adjective or complement in a French noun phrase is not
    // evidence for a new object with a different noun or a different owner.
    private static bool SameKind(string item,PickupIntent intent) => intent.French
        ? item.Equals(intent.Name,StringComparison.OrdinalIgnoreCase)
        : Head(item)==Head(intent.Name);

    public static bool IsLocallyPlausible(BookEdition book, Scene scene, PickupIntent intent, Reading? state = null)
    {
        var head = Head(intent.Name);
        bool Known(string item) => SameKind(item,intent);
        if (scene.IncidentalItems.Any(Known)) return true;
        if (scene.People.Any(p => p.GuardedItems.Any(Known))) return true;
        if (book.IncidentalPolicy is { } policy)
        {
            if (policy.Environments.Any(environment => scene.Environments.Contains(environment.Id, StringComparer.Ordinal) &&
                environment.Objects.Any(Known))) return true;
            if (!policy.CommonObjects.Any(Known)) return false;
        }
        else if (intent.French || !LegacyIncidentalPolicy.CommonObjects.Contains(head, StringComparer.OrdinalIgnoreCase)) return false;
        var passage = state is null ? scene.Passage : SceneContinuity.Passage(scene,state);
        if (Regex.IsMatch(passage, $@"\b{Regex.Escape(intent.French ? intent.Name : head)}s?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return true;
        return book.IncidentalPolicy is null && LegacyIncidentalPolicy.FitsEnvironment(scene, head);
    }

    public static bool CanAttempt(BookEdition book, Scene scene, Reading reading, PickupIntent intent, bool inferPersonalStorage = false)
    {
        scene = scene.At(reading);
        if (scene.Capabilities?.CanCarry == false || intent.Container is not null && scene.Capabilities?.CanUseStorage == false)
            return false;
        var storage = StorageName(scene,intent,inferPersonalStorage);
        if (intent.Container==null && !Embodiment.CanHold(scene,reading)) return false;
        if ((!book.AllowIncidentalItems && !scene.AllowIncidentalItems) || scene.Ending ||
            (intent.Container is not null && storage is null))
            return false;
        var carried = CarriedMatches(scene, reading, intent);
        if (intent.HeldOnly && (carried is not [{ Container: null } held] || held.Name != intent.Name ||
            storage == null || storage != intent.Container || !scene.Containers.Contains(storage))) return false;
        if (intent.FromStorage)
        {
            if (scene.Capabilities?.CanUseStorage == false || carried is not [{ Container: not null }]) return false;
            if (intent.Container == null) return true;
            // A move needs two real storage places. Never let a plausibility
            // check create a missing source or destination for it.
            if (LocalContainer(scene,intent.Source!) == null || LocalContainer(scene,intent.Container) == null)
                return false;
        }
        if (carried.Length > 0) return carried.Length == 1 && intent.Container is not null &&
            !string.Equals(carried[0].Container, storage, StringComparison.OrdinalIgnoreCase) &&
            PhysicalItems.Fits(book,scene,reading,storage!,true,carried[0].Name,carried[0].Id);
        var placed = ReachableItems(scene, reading, intent);
        if (placed.Length > 0) return placed.Length == 1 && PhysicalItems.Type(book,placed[0].Name)?.Portable != false &&
            (placed[0].Id != Guid.Empty || reading.PersonalItems.Count < MaximumItems) &&
            (storage is null || PhysicalItems.Fits(book,scene,reading,storage,true,placed[0].Name,placed[0].Id));
        if (intent.ExistingOnly || IsProtected(book, intent)) return false;
        if (scene.World is { OutOfReach.Count: > 0 } world &&
            scene.Possessions.Any(item=>world.OutOfReach.Contains(item.Id) && MatchesObject(item.Name,intent.Name,intent.French)))
            return false;
        if (!PhysicalItems.CanIntroduce(book,scene,reading,intent.Name) ||
            storage is not null && !PhysicalItems.Fits(book,scene,reading,storage,true,intent.Name)) return false;
        if (intent.Source is not null && LocalSurface(scene, reading, intent.Source) is null &&
            (scene.Surfaces.Count > 0 || !SurfaceNoun().IsMatch(intent.Source))) return false;
        if (MissingParticular(book, scene, reading, intent)) return false;
        var owner = GuardingPerson(scene, reading, intent);
        if (owner is not null && reading.PersonalItems.Any(item => item.OriginalOwnerId == owner.Id && item.HolderId != owner.Id &&
            SameKind(item.Name,intent))) return false;
        return reading.PersonalItems.Count < MaximumItems || owner is not null && reading.PersonalItems.Any(item =>
            item.OriginalOwnerId == owner.Id && item.HolderId == owner.Id && SameKind(item.Name,intent));
    }

    public static bool IsCarried(Scene scene, Reading reading, PickupIntent intent) => CarriedMatches(scene, reading, intent).Length == 1;

    private static PersonalItem[] CarriedMatches(Scene scene, Reading reading, PickupIntent intent)
    {
        if (intent.Source is not null && !intent.FromStorage) return [];
        var held=reading.PersonalItems.Where(i=>!i.Consumed && i.HolderId==scene.ViewpointId);
        if (intent.FromStorage)
        {
            if (intent.Source==null || scene.Capabilities?.CanUseStorage==false) return [];
            var source=LocalContainer(scene,intent.Source) ?? intent.Source;
            held=held.Where(i=>string.Equals(i.Container,source,StringComparison.OrdinalIgnoreCase));
        }
        return MatchingItems(scene,held,intent.Name,intent.French);
    }

    public static (StoryAction Action, Reading State) PickUp(BookEdition book, Reading reading, PickupIntent intent, bool plausibilityConfirmed = false,
        bool storageConfirmed = false)
    {
        var scene = book.FindScene(reading.SceneId)?.At(reading) ?? throw new InvalidOperationException("The saved scene is unavailable.");
        if (reading.BookId != book.Id || reading.Edition != book.Edition || reading.Revision != reading.Turns.Count ||
            !CanAttempt(book, scene, reading, intent,storageConfirmed))
            throw new InvalidOperationException("That object is not available to pick up here.");
        if (intent.Container != null) intent=intent with { Container=StorageName(scene,intent,storageConfirmed) };
        if (CarriedMatches(scene, reading, intent) is [var held])
        {
            if (intent.FromStorage && intent.Container == null)
            {
                var take = new StoryAction
                {
                    Id="withdraw-incidental-item",
                    Label=intent.French ? $"Sortir {held.Name} ({held.Container})" : $"Take the {held.Name} from my {held.Container}",
                    Passage=intent.French ? $"En main · {held.Name}" : $"The {held.Name} is taken out of the {held.Container}.",
                    WitnessSummary=$"took the {held.Name} out of the {held.Container}",
                    ItemUpdate=held with { Container=null }
                };
                return (take,StoryEngine.ApplyResolved(book,reading,take));
            }
            var stow=Stow(book,held,intent.Container!,intent.French);
            return (stow, StoryEngine.ApplyResolved(book,reading,stow));
        }
        if (ReachableItems(scene, reading, intent) is [var placed])
            return Retrieve(book, reading, scene, placed, intent.Container,intent.French);
        if (!IsLocallyPlausible(book, scene, intent, reading) && !plausibilityConfirmed)
            throw new InvalidOperationException("That object is not available to pick up here.");
        if (reading.Revision == int.MaxValue)
            throw new InvalidOperationException("This turn exceeds the supported revision range.");
        var owner = GuardingPerson(scene, reading, intent);
        if (owner is not null && owner.NoticesPickup)
        {
            var attempted = new StoryAction { Id = "attempt-incidental-item", Label = $"Try to take the {intent.Name}",
                Passage = owner.PickupReaction!, Speech = owner.PickupSpeech };
            var next = StoryEngine.ApplyResolved(book,reading,attempted);
            var revision = next.Revision;
            var prior = reading.CharacterBeliefs.FirstOrDefault(b => b.CharacterId == owner.Id && b.SubjectId == scene.ViewpointId && b.Kind == owner.PickupBeliefKind);
            var beliefs = reading.CharacterBeliefs.Where(b => b != prior).ToList();
            beliefs.Add(new CharacterBelief(owner.Id, scene.ViewpointId, owner.PickupBeliefKind, Math.Min((prior?.Strength ?? 0) + 1, 10), owner.PickupBeliefDescription ?? prior?.Description));
            var oldTrait = reading.CharacterTraits.FirstOrDefault(t => t.CharacterId == owner.Id && t.SubjectId == scene.ViewpointId && t.Kind == owner.PickupTraitKind);
            var traits = reading.CharacterTraits.Where(t => t != oldTrait).ToList();
            traits.Add(new CharacterTrait(owner.Id, scene.ViewpointId, owner.PickupTraitKind, Math.Min((oldTrait?.Value ?? 0) + 1, 10), owner.PickupTraitDescription ?? oldTrait?.Description));
            var witnesses = scene.People.Where(person => Attention.Sees(scene,scene.ViewpointId,person.Id) && person.Id != owner.Id && person.Id != scene.ViewpointId)
                .Select(person => new CharacterMemory(person.Id, scene.ViewpointId, person.Agency is null ? "witnessed-action" : "witnessed-attempt", $"reached for the {intent.Name}", scene.Id, revision, person.SubjectName));
            return (attempted, next with {
                CharacterMemories = [.. next.CharacterMemories, new(owner.Id, scene.ViewpointId, "noticed-attempt", intent.Name, scene.Id, revision, owner.SubjectName), .. witnesses], CharacterBeliefs = beliefs, CharacterTraits = traits });
        }
        var existing = owner is null ? null : reading.PersonalItems.FirstOrDefault(item => item.OriginalOwnerId == owner.Id &&
            item.HolderId == owner.Id && SameKind(item.Name,intent));
        var item = existing is null ? new PersonalItem(Guid.NewGuid(), intent.Name, scene.ViewpointId, scene.Id, intent.Container, owner?.Id)
            { OriginSurface = intent.Particular ? LocalSurface(scene, reading, intent.Source) ?? intent.Source : null,
                AcquiredMinute = reading.Minute }
            : existing with { HolderId = scene.ViewpointId, Container = intent.Container };
        var location = intent.Container is null ? "kept close" : $"put in the {intent.Container}";
        var fallback = intent.French ? intent.Container is null ? $"En main · {item.Name}" : $"Rangement · {item.Name} ({intent.Container})" :
            $"The {item.Name} is picked up and {location}.";
        var template = intent.Container is null ? book.NarrativeStyle?.PickupTemplate : book.NarrativeStyle?.StoreTemplate;
        var action = new StoryAction { Id = "take-incidental-item", Label = intent.French ? $"Prendre {item.Name}" : $"Pick up the {item.Name}",
            WitnessSummary = $"picked up the {item.Name}",
            Passage = Render(template, fallback, item.Name, intent.Container, null), ItemUpdate = item };
        return (action, StoryEngine.ApplyResolved(book,reading,action));
    }

    private static StoryAction Stow(BookEdition book,PersonalItem held,string container,bool french,string? responseId=null)=>new()
    {
        Id=responseId ?? "stow-incidental-item", FollowUp=responseId==null ? null : FollowUpKind.Store,
        Label=french ? $"Ranger {held.Name} ({container})" : $"Put the {held.Name} in the {container}",
        Passage=Render(book.NarrativeStyle?.StoreTemplate,french ? $"Rangement · {held.Name} ({container})" :
            $"The {held.Name} is put in the {container}.",held.Name,container,null),
        WitnessSummary=$"put the {held.Name} in the {container}",
        ItemUpdate=held with {Container=container}
    };

    internal static StoryAction? StowHeld(BookEdition book, Scene scene, Reading state, bool fragileOnly = false,
        string? forAction = null)
    {
        if(scene.Containers.Count==0 || scene.Capabilities?.CanUseStorage==false)return null;
        bool fr=StoryEnvironment.French(book);
        foreach(var item in state.PersonalItems)
        {
            if(item.HolderId!=scene.ViewpointId || item.Container!=null || item.Consumed || item.Placement!=null)continue;
            if (fragileOnly && PhysicalItems.Type(book, item.Name)?.Fragile != true) continue;
            foreach(var container in scene.Containers.Take(8))
            {
                var intent=new PickupIntent(item.Name,container){PersonalStorageRequest=true,French=fr};
                if(CanAttempt(book,scene,state,intent) && CarriedMatches(scene,state,intent) is [var match] &&
                    match.Id==item.Id && StorageName(scene,intent,false) is {} target)
                {
                    var subject=string.Join('\n',item.SourceId,item.OriginSceneId,item.Name,target);
                    if (forAction != null)
                    {
                        // Keep the tool needed for the intended action within reach.
                        var packed = ReadingWithItemStored(state, item, target);
                        if (scene.World?.Laws?.Any(law => law.Governs.Contains(forAction) &&
                            !law.HasTool(book, scene, packed)) == true) continue;
                        subject += "\n" + forAction + "\n" + item.Id.ToString("N");
                    }
                    var key=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(subject));
                    var prefix = forAction == null ? "stow-weather-" : "stow-before-";
                    return Stow(book,item,target,fr,prefix+Convert.ToHexStringLower(key[..12]));
                }
            }
        }
        return null;

        static Reading ReadingWithItemStored(Reading state, PersonalItem held, string container) =>
            state with { PersonalItems = state.PersonalItems.Select(i =>
                i.Id == held.Id ? i with { Container = container } : i).ToList() };
    }

    public static IEnumerable<string> ObservableBehavior(Scene scene, Reading reading) =>
        scene.People.Where(person => person.LaterBehavior is not null && reading.CharacterBeliefs.Any(b =>
                b.CharacterId == person.Id && b.SubjectId == scene.ViewpointId && b.Kind == person.PickupBeliefKind && b.Strength > 0))
            .Select(person => person.LaterBehavior!).Concat(CharacterExchanges.Initiative(scene, reading));

    public static IEnumerable<string> MemoriesFor(Scene scene, Reading reading) =>
        RecentMemories(scene, reading).Select(memory => KnowledgeHistory.Describe(reading, memory));

    internal static IEnumerable<CharacterMemory> RecentMemories(Scene scene, Reading reading) =>
        reading.CharacterMemories.AsEnumerable().Reverse()
            .Where(memory => memory.CharacterId == scene.ViewpointId && memory.Revision <= reading.Revision &&
                KnowledgeHistory.LearnedMinute(reading, memory) <= reading.Minute && ReadingConcepts.Remembered(reading, memory))
            .Take(20).Reverse();

    internal static string MemoryDescription(CharacterMemory memory) => memory.Kind switch
        {
            "said-to" when memory.ReportedSpeech => $"Instruction to {memory.SubjectName ?? "the other person"} · {memory.Item}",
            "heard-from" when memory.ReportedSpeech => $"Instruction from {memory.SubjectName ?? "the other person"} · {memory.Item}",
            "overheard-speech" when memory.ReportedSpeech => $"Overheard instruction from {memory.SubjectName ?? "the speaker"} · {memory.Item}",
            "said-to" => $"Said to {memory.SubjectName ?? "the other person"}: “{memory.Item}”",
            "unshared-speech" => $"Said “{memory.Item}” to {memory.SubjectName ?? "the other person"} without clear understanding.",
            "unfamiliar-speech" => $"Heard {memory.SubjectName ?? "someone"} speak without understanding the words.",
            "speech-fragment" => $"Only these words were audible from {memory.SubjectName ?? "the speaker"} · “{memory.Item}”",
            "visible-exchange" => $"Saw {memory.SubjectName ?? "someone"} speaking, out of earshot.",
            "sent-signal" => $"Signal to {memory.SubjectName ?? "the other participant"}: {memory.Item}",
            "observed-signal" => $"Observed a signal from {memory.SubjectName ?? "the other participant"}: {memory.Item}",
            "heard-from" => $"Heard {memory.SubjectName ?? "the other person"} say: “{memory.Item}”",
            "overheard-speech" => $"Overheard {memory.SubjectName ?? "the speaker"} say: “{memory.Item}”",
            "emotional-encounter" => memory.Item,
            "noticed-attempt" => $"Saw {memory.SubjectName ?? "the other person"} try to take {memory.Item}.",
            "received-item" => $"Received {memory.Item} from {memory.SubjectName ?? "the other person"}.",
            "declined-offer" or "declined-request" or "loaned-item" or "accepted-apology" or "returned-item" or "gave-item" => memory.Item,
        "observed-detail" or "anticipation" => memory.Item,
            "character-detail" => $"Earlier description — {memory.Item}",
            "event-observation" or "account-observed" => memory.Item,
            "account-correction" when memory.ReportedBy != null => $"Heard a correction from {memory.SubjectName ?? "the speaker"}: {memory.Item}",
            "account-correction" => memory.Item,
            "account-inferred" or "account-mistaken" => $"Inferred: {memory.Item}",
            "account-heard" => $"Heard {memory.SubjectName ?? "the speaker"} report: {memory.Item}",
            "fixture-observation" => $"“{memory.Item}” (observed earlier)",
            "heard-action" => $"{memory.SubjectName ?? "The other person"} {memory.Item} within earshot.",
            "witnessed-action" when memory.TriggerActionId!=null => memory.Item,
            _ => $"Saw that {memory.SubjectName ?? "the other person"} {memory.Item}."
        };

    public static IEnumerable<string> BeliefsFor(Scene scene, Reading reading) =>
        reading.CharacterBeliefs.Where(belief => belief.CharacterId == scene.ViewpointId && belief.Strength > 0 && (belief.Description is not null || belief.Kind == "guard-belongings"))
            .Select(belief => belief.Description ?? $"Cautious about belongings around {reading.CharacterMemories.LastOrDefault(memory => memory.CharacterId == belief.CharacterId && memory.SubjectId == belief.SubjectId && memory.Kind == "noticed-attempt")?.SubjectName ?? "the other person"}.");

    public static IEnumerable<string> TraitsFor(Scene scene, Reading reading) =>
        reading.CharacterTraits.Where(trait => trait.CharacterId == scene.ViewpointId && trait.Value > 0 && (trait.Description is not null || trait.Kind == "guarded"))
            .Select(trait => trait.Description ?? "More guarded about personal belongings after the incident.")
            .Concat(EmotionalContinuity.FeelingsFor(scene,reading));

    internal static IReadOnlyList<StoryAction> Transfers(BookEdition book, Scene scene, Reading reading)
    {
        var actions = new List<StoryAction>();
        // Earlier editions may record their narrative perspective in French
        // without a separate manuscript voice. Keep the alternate command
        // as an alias so previously saved suggestions still work.
        var french = StoryEnvironment.French(book) ||
            book.NarrativeStyle is { Voice: null } style &&
            style.Perspective.EndsWith(" personne", StringComparison.OrdinalIgnoreCase);
        foreach (var item in reading.PersonalItems.Where(item => !item.Consumed && item.HolderId == scene.ViewpointId &&
            (item.Container is null || scene.Capabilities?.CanUseStorage != false)))
        foreach (var person in scene.People.Where(person => person.Id != scene.ViewpointId))
        {
            if (person.Agency is not null || item.LentBy == person.Id)
            {
                var offer = CharacterExchanges.Offer(book, scene, reading, item, person, french);
                if (!french) offer.Aliases.Add(HandoffLabel(item, person, true));
                actions.Add(offer);
                continue;
            }
            var names = person.Aliases.Append(person.Name);
            var subject = HandoffObject(item.Name);
            actions.Add(new StoryAction
            {
                Id = $"give-{item.Id:N}-{person.Id}", Label = HandoffLabel(item, person, french),
                WitnessSummary = $"handed {subject} to {person.Name}",
                Aliases = names.SelectMany(name => new[] { $"give {item.Name} to {name}", $"give the {item.Name} to {name}" })
                    .Append(HandoffLabel(item, person, !french)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Passage = Render(book.NarrativeStyle?.GiveTemplate, french
                    ? $"{person.Name} prend l’objet « {item.Name} »."
                    : $"{person.Name} takes {subject}.", item.Name, null, person.Name),
                Transfer = new ItemTransfer(item.Id, person.Id)
            });
        }
        return actions;
    }

    internal static IReadOnlyList<StoryAction> Reactions(Scene scene, Reading reading) =>
        scene.People.Where(person => person.LaterBehavior is not null && CharacterDialogue.CanConvey(scene,scene.ViewpointId,person.Id) &&
            reading.CharacterBeliefs.Any(b =>
                b.CharacterId == person.Id && b.SubjectId == scene.ViewpointId && b.Kind == person.PickupBeliefKind && b.Strength > 0))
            .Select(person => new StoryAction
            {
                Id = $"discuss-belongings-{person.Id}", Label = $"Ask {person.Name} about what happened",
                WitnessSummary = $"asked {person.Name} about the incident",
                Aliases = person.Aliases.Append(person.Name).SelectMany(name => person.GuardedItems.SelectMany(item =>
                    person.Agency is null ? new[] { $"ask {name} about the {item}", $"ask {name} for the {item}" } : [$"ask {name} about the {item}"])).ToList(),
                Passage = person.LaterBehavior!, CharacterReaction = true
            }).ToList();

    private static string Head(string name)
    {
        var words = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var head = words[^1].ToLowerInvariant();
        return head.Length > 3 && head.EndsWith('s') ? head[..^1] : head;
    }

    private static string Render(string? template, string fallback, string item, string? container, string? recipient) =>
        template is null ? fallback : template.Replace("{item}", item, StringComparison.Ordinal)
            .Replace("{container}", container ?? "", StringComparison.Ordinal)
            .Replace("{recipient}", recipient ?? "", StringComparison.Ordinal);

    [GeneratedRegex(@"^(?:please\s+)?(?:i\s+)?(?:(?:try|want|would\s+like)\s+to\s+)?(?:pick\s+up|(?<retrieve>retrieve)|take|grab|collect|steal|steel)\s+(?<item>.+?)(?:\s+(?:(?:from|(?<position>out of)|(?<position>off)(?:\s+of)?)\s+(?:(?:the|a|(?<worn>my))\s+)?(?<source>[\p{L}\p{N}'’ -]{1,60})|(?:of|(?<position>on))\s+(?:the|a|my)\s+(?<source>shelf|table|desk|counter|floor|rack)))?[.!]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TakePattern();
    [GeneratedRegex(@"^(?:please\s+)?(?:i\s+)?(?<retrieve>pull|remove|take out)\s+(?<item>.+?)\s+(?:from|(?<position>out of))\s+(?:(?:the|(?<worn>my))\s+)?(?<source>[\p{L}\p{N}'’ -]{1,60})[.!]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WithdrawPattern();
    [GeneratedRegex(@"^(?:please\s+)?(?:i\s+)?(?:(?:try|want|would\s+like)\s+to\s+)?(?:put|slip|tuck|place|store|stow)\s+(?<item>.+?)\s+(?:in|into|inside)\s+(?:(?<personal>my)|the)\s+(?<container>[\p{L}\p{N}'’ -]{1,60})[.!]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StorePattern();
    [GeneratedRegex(@"^(?:the|a|an|my|some)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Article();
    [GeneratedRegex(@"^[\p{L}\p{N}'’ -]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ItemName();
    [GeneratedRegex(@"\b(?:and|then|or|not|don['’]t|do not|without|if|unless|but|et|puis|ou|ensuite|ne|pas|jamais|sans|si|sauf|mais)\b|[,;:]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Compound();
    [GeneratedRegex(@"\b(?:behind|under|before|after|with|using|from|into|out of|instead|while|look at|glance at|(?:photograph|photo|picture) of|sur|dans|derrière|sous|avant|après|avec|depuis|pendant|pour)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Qualifier();
}
