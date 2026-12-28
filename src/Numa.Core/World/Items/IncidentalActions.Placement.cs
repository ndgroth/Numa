using System.Text.RegularExpressions;

namespace Numa.Core;

public static partial class IncidentalActions
{
    // A scene without an explicit shared place remains private to that scene.
    internal static string Place(Scene scene) => scene.PlaceId is { } id ? $"place:{id}" : $"scene:{scene.Id}";

    internal static bool VisibleInScene(Scene scene, Reading state, string sourceId)
    {
        var item = state.PersonalItems.FirstOrDefault(i => i.SourceId==sourceId);
        if (item is null) return WorldRules.CanSense(scene,scene.ViewpointId,"sight") && scene.InitialPlacements.Any(p=>p.Id==sourceId);
        return VisibleInScene(scene,item);
    }

    internal static bool PlacedLocally(Scene scene, PersonalItem item) =>
        item.Placement is { } placed && placed.PlaceId==Place(scene) &&
        (scene.Surfaces.Count==0 || scene.Surfaces.Contains(placed.Surface,StringComparer.OrdinalIgnoreCase));

    internal static bool VisibleInScene(Scene scene, PersonalItem item)
    {
        if (item.Consumed) return false;
        if (item.HolderId==scene.ViewpointId) return true;
        if (!WorldRules.CanSense(scene,scene.ViewpointId,"sight")) return false;
        if (item.Placement is { } placed) return placed.Preposition=="on" && PlacedLocally(scene,item);
        return item.Container is null && scene.People.Any(p=>p.Id==item.HolderId);
    }

    internal static bool ValidSurface(string? name) => name is { Length: > 0 and <= 60 } && name == name.Trim() && ItemName().IsMatch(name);

    private static string? LocalSurface(Scene scene, Reading state, string? name)
    {
        if (!ValidSurface(name)) return null;
        var exact = scene.Surfaces.Find(surface => surface.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        if (scene.Surfaces.Count > 0)
        {
            var matches = scene.Surfaces.Where(surface => ShortNameMatches(surface, name!)).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
        // Older packages can use an ordinary surface explicitly named in the current passage.
        return SurfaceNoun().IsMatch(name!) && Regex.IsMatch(SceneContinuity.Passage(scene,state), $@"\b{Regex.Escape(name!)}\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ? name : null;
    }

    private static bool ShortNameMatches(string name, string candidate) =>
        name.Equals(candidate, StringComparison.OrdinalIgnoreCase) || name.EndsWith(" " + candidate, StringComparison.OrdinalIgnoreCase) ||
        Head(name).Equals(candidate, StringComparison.OrdinalIgnoreCase);

    private static string? LocalContainer(Scene scene, string name)
    {
        var exact=scene.Containers.Find(c=>c.Equals(name,StringComparison.OrdinalIgnoreCase));
        if (exact!=null) return exact;
        var matches=scene.Containers.Where(c=>ShortNameMatches(c,name)).Take(2).ToArray();
        return matches.Length==1 ? matches[0] : null;
    }

    private static string? StorageName(Scene scene, PickupIntent intent, bool infer)
    {
        if (intent.Container is not {} name) return null;
        if (LocalContainer(scene,name) is {} prepared) return prepared;
        if (!infer || !scene.AllowInferredPersonalStorage || !intent.PersonalStorageRequest ||
            scene.ViewpointId=="source-narrator" || scene.Containers.Any(c=>ShortNameMatches(c,name))) return null;
        return IsPersonalStorageName(name) ? name : null;
    }

    // Recognition alone grants neither ownership nor access to a container.
    public static bool IsPersonalStorageName(string name) =>
        name is "pocket" or "apron pocket" or "coat pocket" or "jacket pocket" or "trouser pocket" or
        "shirt pocket" or "skirt pocket" or "pouch" or "bag" or "handbag" or "satchel" or "backpack" or
        "poche" or "sac" or "sac à main" or "sac à dos" or "sacoche" or "pochette";

    internal static IEnumerable<PersonalItem> PlacedHere(Scene scene, Reading state)
    {
        var place = Place(scene);
        foreach (var item in state.PersonalItems)
            if (PlacedLocally(scene,item))
                yield return item;
        // Untouched objects live in the edition. Allocate one reading-owned item only
        // when it is first picked up, however many rooms the reader passes through.
        foreach (var prop in scene.InitialPlacements)
            if (state.PersonalItems.All(i => i.SourceId != prop.Id))
                yield return new PersonalItem(Guid.Empty,prop.Name,null,scene.Id) { SourceId=prop.Id, OriginSurface=prop.Surface,
                    Placement=new(place,prop.Surface,"on") };
    }

    private static bool MatchesObject(string item,string name,bool french) =>
        item.Equals(name,StringComparison.OrdinalIgnoreCase) || (french
            ? item.StartsWith(name+" ",StringComparison.OrdinalIgnoreCase)
            : ShortNameMatches(item,name));

    private static PersonalItem[] MatchingItems(Scene scene, IEnumerable<PersonalItem> items, string name,bool french)
    {
        var named = scene.InitialPlacements.Where(p => p.Name.Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (named.Length > 0) return items.Where(item => named.Any(p => p.Id == item.SourceId)).ToArray();
        return MatchingNames(items, name, french);
    }

    // A query about carried items must not depend on similarly named props
    // in the room. Keep the same exact-name preference as physical actions.
    internal static PersonalItem[]? InventoryMatches(IEnumerable<PersonalItem> items, string phrase, bool french)
    {
        var name = WithoutArticle(phrase, french);
        if (name.Length is 0 or > 60 || Compound().IsMatch(name) || !ItemName().IsMatch(name)) return null;
        return MatchingNames(items, name, french);
    }

    private static PersonalItem[] MatchingNames(IEnumerable<PersonalItem> items, string name, bool french)
    {
        var matches = items.Where(item => MatchesObject(item.Name,name,french)).ToArray();
        var exact = matches.Where(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        return exact.Length > 0 ? exact : matches;
    }

    private static PersonalItem[] ReachableItems(Scene scene, Reading reading, PickupIntent intent)
    {
        if (intent.FromStorage) return [];
        var items = PlacedHere(scene, reading);
        if (intent.Source is not null)
        {
            var source = LocalSurface(scene, reading, intent.Source) ?? intent.Source;
            items = items.Where(item => item.Placement!.Surface.Equals(source, StringComparison.OrdinalIgnoreCase) &&
                (intent.SourcePreposition==null || intent.SourcePreposition==item.Placement.Preposition));
        }
        else items = items.Where(item => item.Placement!.Preposition == "on");
        return MatchingItems(scene, items.Where(item => item.SourceId == null ||
            scene.World?.OutOfReach.Contains(item.SourceId) != true), intent.Name,intent.French);
    }

    public static bool CanRetrieve(Scene scene, Reading reading, PickupIntent intent) => ReachableItems(scene, reading, intent).Length == 1;

    internal static void ClarifyPickup(BookEdition book,Scene scene,Reading state,string input)
    {
        if (!WorldRules.CanSense(scene,scene.ViewpointId,"sight") ||
            ParsePickup(input) is not { Container:null,FromStorage:false } pickup || IsCarried(scene,state,pickup)) return;
        var matches=ReachableItems(scene,state,pickup);
        if (matches.Length<2) return;
        var options=new List<string>();
        foreach (var item in matches.Where(i=>i.Placement!.Preposition=="on").Take(32))
        {
            var surface=item.Placement!.Surface;
            var label=pickup.French ? $"Prendre {item.Name} sur {surface}" : $"Pick up the {item.Name} from the {surface}";
            if (StoryEngine.NamesPreparedAction(book,state,label) ||
                ParsePickup(label) is not { } exact || !CanAttempt(book,scene,state,exact) ||
                ReachableItems(scene,state,exact) is not [var selected] || selected!=item) continue;
            options.Add(label);
            if (options.Count==StoryEngine.MaximumSuggestions) break;
        }
        if (options.Count>0) throw new ClarificationNeeded(options,pickup.French
            ? "Quel objet voulez-vous prendre ?" : "Which object do you want to take?");
    }

    private static ScenePerson? GuardingPerson(Scene scene, Reading state, PickupIntent intent)
    {
        var candidates = scene.People.Where(p => p.Id != scene.ViewpointId && p.GuardedItems.Any(name => SameKind(name,intent)));
        // Prefer the person actually holding the particular object when several people guard the same kind of item.
        return candidates.OrderByDescending(p => state.PersonalItems.Any(i => i.HolderId == p.Id && i.SourceId is not null &&
            i.OriginalOwnerId == p.Id && SameKind(i.Name,intent))).FirstOrDefault();
    }

    private static bool MissingParticular(BookEdition book, Scene scene, Reading state, PickupIntent intent)
    {
        var source = LocalSurface(scene, state, intent.Source) ?? intent.Source;
        if (scene.InitialPlacements.Any(p => MatchesObject(p.Name,intent.Name,intent.French))) return true;
        foreach (var item in state.PersonalItems)
        {
            if (item.SourceId is not null && SameKind(item.Name,intent))
            {
                var associatedHere = scene.Possessions.Any(p => p.Id == item.SourceId) || item.HolderId == scene.ViewpointId ||
                    scene.People.Any(p => p.Id == item.HolderId) || item.Placement?.PlaceId == Place(scene);
                var sameName = item.Name.Equals(intent.Name, StringComparison.OrdinalIgnoreCase);
                if (associatedHere || sameName && intent.Particular)
                {
                    var guard = GuardingPerson(scene, state, intent);
                    if (guard is null || intent.Source is not null || item.Container is not null ||
                        item.HolderId != guard.Id || item.OriginalOwnerId != guard.Id) return true;
                }
            }
            if (!intent.Particular || !MatchesObject(item.Name,intent.Name,intent.French)) continue;
            if (item.Placement?.PlaceId == Place(scene)) return true;
            if (item.OriginSurface is null || source is not null && !source.Equals(item.OriginSurface, StringComparison.OrdinalIgnoreCase))
                continue;
            var origin = book.Scenes.Find(s => s.Id == item.OriginSceneId);
            if (origin is not null && Place(origin) == Place(scene)) return true;
        }
        return false;
    }

    public static (StoryAction Action, Reading State)? TryPlace(BookEdition book, Scene scene, Reading state, string request)
    {
        scene = scene.At(state);
        if (request.Length > 200 || Compound().IsMatch(request) || request.Any(char.IsControl)) return null;
        var match = PlacePattern().Match(request.Trim());
        var french = !match.Success;
        if (french) match = FrenchPlace().Match(request.Trim());
        if (!match.Success) return null;
        var surfaceName = match.Groups["surface"].Value.Trim().ToLowerInvariant();
        var preposition = match.Groups["preposition"].Value.ToLowerInvariant() is "on" or "onto" or "sur" ? "on" : "in";
        if (match.Groups["personal"].Success) return null;
        if (preposition == "in" && (surfaceName.StartsWith("my ", StringComparison.OrdinalIgnoreCase) ||
            LocalContainer(scene,surfaceName) is not null)) return null;
        if (scene.Ending || scene.Capabilities?.CanCarry == false || !book.AllowIncidentalItems && !scene.AllowIncidentalItems)
            throw new InvalidOperationException("An object cannot be set down here.");
        var surface = LocalSurface(scene, state, surfaceName) ?? throw new InvalidOperationException("That surface is not within reach here.");
        var name = WithoutArticle(match.Groups["item"].Value,french).ToLowerInvariant();
        if (name.Length==0 || !ItemName().IsMatch(name)) return null;
        var items = MatchingItems(scene, state.PersonalItems.Where(i => i.HolderId == scene.ViewpointId),name,french);
        if (items.Length != 1) throw new InvalidOperationException("Choose one particular object you are carrying.");
        if (items[0].Container is not null && scene.Capabilities?.CanUseStorage == false)
            throw new InvalidOperationException("This character cannot access that container here.");
        if (preposition == "in" && !PhysicalItems.Fits(book,scene,state,surface,false,items[0].Name))
            throw new InvalidOperationException("There is no room for that item there.");
        var item = items[0] with { HolderId = null, Container = null, Placement = new(Place(scene), surface, preposition) };
        var template = preposition == "in" ? book.NarrativeStyle?.PlaceInTemplate : book.NarrativeStyle?.PlaceOnTemplate;
        var action = new StoryAction { Id = "place-incidental-item",
            Label = french ? $"Déposer {item.Name} ({surface})" : $"Leave the {item.Name} {preposition} the {surface}",
            Passage = template?.Replace("{item}", item.Name, StringComparison.Ordinal).Replace("{surface}", surface, StringComparison.Ordinal) ?? Describe(item,french),
            WitnessSummary = $"left the {item.Name} {preposition} the {surface}", ItemUpdate = item };
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }

    private static (StoryAction Action, Reading State) Retrieve(BookEdition book, Reading state, Scene scene, PersonalItem item, string? container,bool french)
    {
        var surface = item.Placement!.Surface;
        var receipt = french ? container is null ? $"En main · {item.Name}" : $"Rangement · {item.Name} ({container})" :
            $"The {item.Name} is taken from the {surface}" + (container is null ? "." : $" and put in the {container}.");
        if (book.NarrativeStyle is { RetrieveTemplate: { } take } style && (container is null || style.StoreTemplate is not null))
        {
            receipt = take.Replace("{item}", item.Name, StringComparison.Ordinal).Replace("{surface}", surface, StringComparison.Ordinal);
            if (container is not null) receipt += " " + Render(style.StoreTemplate, "", item.Name, container, null);
        }
        var action = new StoryAction { Id = "retrieve-incidental-item",
            Label = french ? $"Reprendre {item.Name} ({surface})" : $"Pick up the {item.Name} from the {surface}",
            Passage = receipt,
            WitnessSummary = $"picked up the {item.Name} from the {surface}",
            ItemUpdate = item with { Id = item.Id == Guid.Empty ? Guid.NewGuid() : item.Id, HolderId = scene.ViewpointId,
                Container = container, Placement = null, AcquiredMinute = item.AcquiredMinute ?? state.Minute } };
        return (action,StoryEngine.ApplyResolved(book,state,action));
    }

    public static IEnumerable<string> VisiblePlacements(Scene scene, Reading state, string? target = null, bool inside = false, bool remembered = false) =>
        DescribePlacements(scene,state,target,inside,remembered,false);

    internal static IEnumerable<string> DescribePlacements(Scene scene, Reading state, string? target = null, bool inside = false,
        bool remembered = false,bool french=false)
    {
        if (!WorldRules.CanSense(scene,scene.ViewpointId,"sight")) return [];
        var items = PlacedHere(scene, state);
        if (target is not null)
        {
            var surface = LocalSurface(scene, state, target) ?? target;
            items = items.Where(i => i.Placement!.Preposition == (inside ? "in" : "on") &&
                (i.Placement.Surface.Equals(surface, StringComparison.OrdinalIgnoreCase) || !inside && ShortNameMatches(i.Name, target)));
        }
        else items = items.Where(i => i.Placement!.Preposition == "on");
        if (french) return items.Select(i => Describe(i,true));
        return remembered ? items.Select(i => $"Saw the {i.Name} {i.Placement!.Preposition} the {i.Placement.Surface}.") : items.Select(i=>Describe(i,false));
    }

    public static IEnumerable<(string Name, string Surface)> SurfaceObjects(Scene scene, Reading state) =>
        WorldRules.CanSense(scene,scene.ViewpointId,"sight")
            ? PlacedHere(scene, state).Where(i => i.Placement!.Preposition == "on").Select(i => (i.Name, i.Placement!.Surface)) : [];

    private static string Describe(PersonalItem item,bool french) => french
        ? $"{item.Placement!.Surface} · {(item.Placement.Preposition=="in" ? "à l’intérieur" : "en surface")} · {item.Name}"
        : $"The {item.Name} is {item.Placement!.Preposition} the {item.Placement.Surface}.";

    [GeneratedRegex(@"^(?:please\s+)?(?:i\s+)?(?:put|place|leave|set|lay|drop)\s+(?:down\s+)?(?<item>.+?)(?:\s+down)?\s+(?<preposition>on|onto|in|into|inside)\s+(?:the\s+|a\s+|an\s+)?(?<surface>[\p{L}\p{N}'’ -]{1,60})[.!]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlacePattern();

    [GeneratedRegex(@"\b(?:table|desk|counter|shelf|bookshelf|floor|bench|drawer|cupboard|box|rack|tray|bureau|comptoir|étagère|sol|banc|tiroir|placard|boîte|coffret|plateau)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SurfaceNoun();
}
