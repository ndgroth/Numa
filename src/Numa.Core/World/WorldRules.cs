namespace Numa.Core;

public static class WorldRules
{
    // Missing profiles preserve ordinary perception. An explicitly empty list
    // models a participant unable to register anything during this encounter.
    public static bool CanSense(Scene scene,string actor,string sense)
    {
        if (scene.World is not { } world) return true;
        var senses = actor == scene.ViewpointId ? world.Senses : world.WitnessSenses.GetValueOrDefault(actor);
        return senses == null || senses.Contains(sense,StringComparer.OrdinalIgnoreCase);
    }

    public static bool Watches(Scene scene,ScenePerson person) =>
        person.ObservesActions && CanSense(scene,person.Id,"sight") && Attention.Sightline(scene,scene.ViewpointId,person.Id);

    internal static bool Listens(Scene scene,ScenePerson person) =>
        person.HearsSpeech && CanSense(scene,person.Id,"hearing");

    internal static bool Active(Reading state,string kind) => state.Environment is { } current &&
        (current.Kind == kind || kind == "rain" && current.Kind == "storm" && current.Ambient == "rain");

    private static bool Blocked(Reading state,IReadOnlyList<string> kinds) =>
        state.Environment != null && kinds.Any(kind => Active(state,kind));

    public static int Duration(Scene scene,StoryAction action) =>
        action.To != null && scene.World?.Routes.FirstOrDefault(r => r.ActionId == action.Id) is { } route
            ? route.Minutes : action.Minutes;

    // Distances are literal story measures. They never imply a travel speed.
    // Use the entire live eligibility check before naming any connection.
    public static IEnumerable<string> RouteDescriptions(BookEdition book,Scene scene,Reading state)
    {
        if (scene.Id != state.SceneId || scene.World is not { Routes.Count:>0 } world ||
            !world.Routes.Any(r=>r.Distance != null)) yield break;
        var choices = StoryEngine.Available(book,state);
        foreach (var route in world.Routes)
            if (route.Distance != null && choices.FirstOrDefault(a=>a.Id==route.ActionId) is { } action)
                yield return $"{action.Label} · {route.Distance} · {route.Minutes} min";
    }

    public static bool CanReach(Scene scene,Reading state,string sourceId)
    {
        var item = state.PersonalItems.Find(i=>i.SourceId == sourceId);
        if (item?.HolderId == scene.ViewpointId)
            return !item.Consumed && (item.Container is null || scene.Capabilities?.CanUseStorage != false);
        if (scene.World?.OutOfReach.Contains(sourceId) == true) return false;
        return item == null ? scene.InitialPlacements.Any(p=>p.Id==sourceId) :
            item is { Consumed:false, HolderId:null, Placement.Preposition:"on" } && IncidentalActions.PlacedLocally(scene,item);
    }

    public static string? ItemCondition(Reading state,string sourceId) => state.ItemConditions?.GetValueOrDefault(sourceId);

    public static IReadOnlyDictionary<string,string>? ConditionsAt(Reading state,int revision)
    {
        if (state.Revision == revision) return state.ItemConditions;
        var result = state.PreviousVolume?.Conditions?.ToDictionary(StringComparer.Ordinal) ?? new(StringComparer.Ordinal);
        var changes = state.MediaChanges is { } media
            ? media.TakeWhile(change => change.Revision <= revision).Select(change => change.Conditions)
            : state.Turns.Take(revision).Select(turn => turn.ConditionChanges);
        foreach (var change in changes)
        {
            if (change == null) continue;
            foreach (var (id,value) in change)
                if (value == null) result.Remove(id); else result[id]=value;
        }
        return result.Count == 0 ? null : result;
    }

    internal static bool AtInitialSurface(Scene scene,Reading state,string id)
    {
        if (scene.InitialPlacements.FirstOrDefault(p=>p.Id==id) is not { } initial) return false;
        var item = state.PersonalItems.Find(i=>i.SourceId==id);
        return item == null || item is { Consumed:false, HolderId:null, Placement.Preposition:"on" } &&
            item.Placement.PlaceId == IncidentalActions.Place(scene) &&
            item.Placement.Surface.Equals(initial.Surface,StringComparison.OrdinalIgnoreCase);
    }

    internal static bool UnderExposure(Scene scene, Reading state, string id) =>
        state.Environment!=null && AtInitialSurface(scene,state,id) &&
        scene.World?.Exposures.Any(e=>e.ItemId==id && Active(state,e.Environment))==true;

    internal static bool Eligible(BookEdition book,Scene scene,Reading state,StoryAction action)
    {
        if (!SiteRoutine.CanFinish(book,scene,state,action)) return false;
        if (scene.World is not { } world) return true;
        if (!OpportunityWindows.Eligible(scene, state, action.Id) ||
            !ContextualReasoning.Eligible(book, scene, state, action.Id)) return false;
        if (!CharacterGrowth.Eligible(scene,state,action.Id)) return false;
        if (world.Laws?.Any(l=>l.Governs.Contains(action.Id) && !l.Permits(book,scene,state))==true) return false;
        if (world.Routes.FirstOrDefault(r=>r.ActionId == action.Id) is { } route &&
            (Blocked(state,route.BlockedBy) || route.RequiresFact != null && !state.Facts.Contains(route.RequiresFact)))
            return false;
        if (world.Requirements.FirstOrDefault(r=>r.ActionId == action.Id) is not { } requirement) return true;
        if (Blocked(state,requirement.BlockedBy) ||
            requirement.Sense != null && !CanSense(scene,scene.ViewpointId,requirement.Sense)) return false;
        if (requirement.ItemId is { } item && (!CanReach(scene,state,item) ||
            requirement.BlockedCondition is { } blocked && string.Equals(ItemCondition(state,item),blocked,StringComparison.OrdinalIgnoreCase)))
            return false;
        if (requirement.RestoreItemId is not { } restore) return true;
        return ItemCondition(state,restore) != null && CanReach(scene,state,restore) &&
            !UnderExposure(scene,state,restore);
    }

    // Exposure is a physical effect, regardless of who can perceive it. No
    // inventory object is allocated for an untouched placement. Conditions
    // follow the stable item across custody changes, scene exits and forks.
    internal static Reading Resolve(Scene origin,Scene destination,Reading state,StoryAction action)
    {
        if (action.Attempt?.ToolId != null)
        {
            var experience = new CharacterMemory(origin.ViewpointId, origin.ViewpointId, "observed-detail",
                action.Label + " — " + action.Passage, origin.Id, state.Revision);
            state = state with { CharacterMemories = [..state.CharacterMemories, experience] };
        }
        Dictionary<string,string?>? changes = null;
        if (action.Attempt is { Condition: { } condition } change)
            changes = new(StringComparer.Ordinal) { [change.Target]=condition };
        if (origin.World?.Requirements.FirstOrDefault(r=>r.ActionId == action.Id)?.RestoreItemId is { } id &&
            state.ItemConditions != null && origin.Actions.Contains(action))
        {
            changes = new(StringComparer.Ordinal) { [id] = null };
        }
        if (state.Environment is { } current && destination.World is { Exposures.Count:>0 } world)
        {
            foreach (var exposure in world.Exposures)
            {
                if (!Active(state,exposure.Environment) ||
                    exposure.Environment != current.Kind && world.Exposures.Any(r=>r.ItemId==exposure.ItemId && r.Environment==current.Kind) ||
                    !AtInitialSurface(destination,state,exposure.ItemId)) continue;
                if (ItemCondition(state,exposure.ItemId)==exposure.Condition)
                {
                    changes?.Remove(exposure.ItemId);
                    continue;
                }
                (changes ??= new(StringComparer.Ordinal))[exposure.ItemId] = exposure.Condition;
            }
        }
        if (changes is not { Count:>0 }) return state;
        Dictionary<string,string> changed = state.ItemConditions is { } prior ? new(prior,StringComparer.Ordinal) : new(StringComparer.Ordinal);
        foreach (var (key,value) in changes)
            if (value == null) changed.Remove(key); else changed[key]=value;
        state.Turns[^1] = state.Turns[^1] with { ConditionChanges=changes };
        return state with { ItemConditions=changed.Count == 0 ? null : changed };
    }

    internal static bool Perceivable(Scene scene,Reading state,PerceptionCue cue) =>
        CanSense(scene,scene.ViewpointId,cue.Sense) && !Blocked(state,cue.BlockedBy) &&
        (cue.When==null || CharacterReality.Meets(state,scene.ViewpointId,cue.When));

    public static bool HasVisibleItemCondition(Scene scene,Reading state) =>
        state.ItemConditions is { Count:>0 } changed && CanSense(scene,scene.ViewpointId,"sight") &&
        changed.Keys.Any(id => IncidentalActions.VisibleInScene(scene,state,id));

    public static IEnumerable<string> Observations(Scene scene,Reading state,string? sense = null)
    {
        if (scene.ViewpointId=="source-narrator" || scene.Id=="choose-viewpoint") yield break;
        foreach (var cue in scene.World?.Perceptions ?? [])
            if ((sense == null || sense.Equals(cue.Sense,StringComparison.OrdinalIgnoreCase)) && Perceivable(scene,state,cue))
                yield return cue.Text;
        if (state.ItemConditions == null || !CanSense(scene,scene.ViewpointId,"sight") ||
            sense != null && !sense.Equals("sight",StringComparison.OrdinalIgnoreCase)) yield break;
        foreach (var (id,name) in scene.InitialPlacements.Select(p=>(p.Id,p.Name))
            .Concat(scene.Possessions.Select(p=>(p.Id,p.Name))).DistinctBy(p=>p.Id))
        {
            if (ItemCondition(state,id) is not { } condition || !IncidentalActions.VisibleInScene(scene,state,id)) continue;
            var exposure=scene.World?.Exposures.FirstOrDefault(e=>e.ItemId==id && e.Condition==condition);
            yield return exposure != null && AtInitialSurface(scene,state,id) ? exposure.Observation : $"{name} — {condition}";
        }
    }
}
