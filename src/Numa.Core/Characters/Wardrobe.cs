using System.Text.Json.Serialization;

namespace Numa.Core;

// One stable article, projected at one encounter. The descriptive traits are
// author vocabulary. Only the cited appearance and earned sensory details can
// leave the simulation. An association always belongs to the current observer.
public sealed record Wearable(string Key, string Name, string Evidence)
{
    public string? WearerId { get; init; }
    public string? Outfit { get; init; }
    public string? ItemId { get; init; }
    public string? Material { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Pictured { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PerceptionCue>? Sensations { get; init; }
    public IReadOnlyDictionary<string,string>? Traits { get; init; }
    public decimal? HeelMm { get; init; }
    public decimal? PlatformMm { get; init; }
    [JsonIgnore] public decimal? EffectiveRiseMm => HeelMm - PlatformMm;
    public PerceptionCue? Sound { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public WearAcoustics? Acoustics { get; init; }
    public PerceptionCue? Association { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WearReminder>? Reminders { get; init; }

    public bool SameArticle(Wearable other) =>
        (Pictured || other.Pictured || ItemId == other.ItemId) && Category==other.Category &&
        Material == other.Material && HeelMm == other.HeelMm &&
        PlatformMm == other.PlatformMm && (Traits?.Count ?? 0) == (other.Traits?.Count ?? 0) &&
        (Traits == null || Traits.All(t => other.Traits?.GetValueOrDefault(t.Key) == t.Value));
}

public sealed record WearRequirement(string Key)
{
    public IReadOnlyList<string>? Alternatives { get; init; }
    public decimal? MinimumRiseMm { get; init; }
    public decimal? MaximumRiseMm { get; init; }
    public string? BlockedCondition { get; init; }
    public bool NeedsAssociation { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public WearEncounter? Encounter { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Recall { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AttentionDecision? Attention { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? AssociationKey { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unresolved { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Senses { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public WearMovement? Movement { get; init; }

    public bool Accepts(string key) => key == Key || Alternatives?.Contains(key) == true;
    internal bool Fits(Wearable item) =>
        !(item.EffectiveRiseMm < MinimumRiseMm || item.EffectiveRiseMm > MaximumRiseMm);
}

public sealed partial class Scene
{
    // Both sides of a viewpoint switch consult the same saved clothing change.
    internal IReadOnlyDictionary<(string Actor,string Article),(string Profile,string Outfit,string Initial)>? WornOutfits { get; set; }
}

public static partial class Wardrobe
{
    private static bool Short(string? text, int limit = 100) => !string.IsNullOrWhiteSpace(text) &&
        text.Length <= limit && text.Trim() == text && !text.Any(char.IsControl);

    private static bool Cue(PerceptionCue? cue) => cue == null ||
        Short(cue.Sense,40) && Short(cue.Text,240) &&
        (cue.Evidence == null || Short(cue.Evidence,240)) &&
        (cue.When == null || Short(cue.When.Key,80) && Short(cue.When.State,80)) &&
        cue.BlockedBy is { Count: <= 8 } && cue.BlockedBy.All(c => c != null && EnvironmentCondition.KnownKind(c));

    public static bool Valid(Wearable w) =>
        Short(w.Key) && Short(w.Name) && Short(w.Evidence,240) && w.Evidence.Length >= 3 &&
        (w.WearerId == null || Short(w.WearerId,200)) && (w.Outfit == null || Short(w.Outfit)) &&
        (w.ItemId == null || Short(w.ItemId,200)) && (w.Material == null || Short(w.Material)) &&
        (w.Traits == null || w.Traits is { Count: > 0 and <= 24 } &&
            w.Traits.All(t => Short(t.Key,48) && Short(t.Value,160))) &&
        (w.HeelMm == null || w.HeelMm is >= 0 and <= 10000) &&
        (w.PlatformMm == null || w.HeelMm != null && w.PlatformMm >= 0 && w.PlatformMm <= w.HeelMm) &&
        w.Sound is null or { Sense: "hearing" } && Cue(w.Sound) && Cue(w.Association) &&
        (w.Association?.Sense.Equals("hearing",StringComparison.OrdinalIgnoreCase) != true || w.Sound != null) &&
        ValidSensations(w) && ValidReminders(w) && ValidAcoustics(w);

    internal static bool Valid(PhysicalProfile profile)
    {
        if (profile.Wardrobe is not { } rows) return profile.Demands.All(d => d.Wear == null);
        if (rows.Count is < 1 or > 16 || rows.Any(w => w == null || !Valid(w)) ||
            rows.DistinctBy(w => w.Key).Count() != rows.Count ||
            rows.Sum(w=>w.Reminders?.Count(r=>r.Attention!=null) ?? 0)>12 ||
            rows.Where(w => w.ItemId != null).GroupBy(w => w.ItemId).Any(g => g.Skip(1).Any())) return false;
        foreach (var demand in profile.Demands)
        {
            if (demand.Wear is not { } rule) continue;
            if (rule.Alternatives is { Count: 0 or > 15 } ||
                rule.BlockedCondition != null && !Short(rule.BlockedCondition,60) ||
                rule.MinimumRiseMm is < 0 or > 10000 || rule.MaximumRiseMm is < 0 or > 10000 ||
                rule.MinimumRiseMm > rule.MaximumRiseMm)
                return false;
            var matches = rows.Where(w => rule.Accepts(w.Key)).ToArray();
            if (matches.Length != 1 + (rule.Alternatives?.Count ?? 0) || !matches.Any(rule.Fits) ||
                !ValidEncounter(profile,rule,matches) || !ValidObservation(rule,matches) || !ValidAttention(rule,matches) ||
                matches.Any(item => rule.NeedsAssociation && item.Association == null && item.Reminders == null ||
                    rule.BlockedCondition != null && item.ItemId == null ||
                    (rule.MinimumRiseMm != null || rule.MaximumRiseMm != null) && item.EffectiveRiseMm == null))
                return false;
        }
        return true;
    }

    // Validate after shape validation, both before and after draft ID binding.
    public static string? Problem(PhysicalProfile profile, string viewpoint, string passage,
        Func<string,bool> present, Func<string,bool> localItem, Func<string,string?>? outcome = null,
        Func<string,bool>? ability = null)
    {
        foreach (var w in profile.Wardrobe ?? [])
        {
            if (w.WearerId is { } actor && actor != viewpoint && !present(actor))
                return "A wearer must be present in this encounter.";
            if (w.Outfit != null && (w.WearerId != null && w.WearerId != viewpoint || profile.Clothing == null))
                return "An outfit belongs to this viewpoint's physical profile and needs an initial clothing state.";
            if (w.ItemId != null && !localItem(w.ItemId)) return "A wearable must reference a local object.";
            if (!passage.Contains(w.Evidence,StringComparison.Ordinal) ||
                !w.Evidence.Contains(w.Name,StringComparison.OrdinalIgnoreCase))
                return "Cite the visible article by name in the current passage.";
            if (w.Sensations!=null && w.WearerId!=null && w.WearerId!=viewpoint)
                return "Place sensations felt by the wearer in their own viewpoint.";
            foreach (var cue in new[] {w.Sound,w.Association}.OfType<PerceptionCue>().Concat(w.Sensations ?? []))
                if (!passage.Contains(cue.Evidence ?? cue.Text,StringComparison.Ordinal) ||
                    (cue.When != null || cue.BlockedBy.Count > 0) && passage.Contains(cue.Text,StringComparison.Ordinal))
                    return "An association or sound needs local evidence. Keep conditional wording out of the opening.";
        }
        return EncounterProblem(profile,viewpoint,passage,present,outcome,ability);
    }

    internal static void BindOutfits(IReadOnlyList<Scene> scenes)
    {
        var outfits = new Dictionary<(string,string),(string,string,string)>();
        foreach (var scene in scenes)
        {
            if (scene.World?.Body?.Wardrobe is not { } rows) continue;
            scene.WornOutfits = outfits;
            foreach (var w in rows)
            {
                if (w.Outfit == null) continue;
                var key = (scene.ViewpointId,w.Key);
                var outfit = (scene.World.Body.Key,w.Outfit,scene.World.Body.Clothing!);
                if (!outfits.TryAdd(key,outfit) && outfits[key] != outfit)
                    throw new BookValidationException($"'{scene.Id}' changes the outfit binding of '{w.Key}'.");
            }
        }
    }

    private static bool InOutfit(Wearable w, Scene scene, Reading state)
    {
        var actor = w.WearerId ?? scene.ViewpointId;
        if (w.Outfit != null)
            return Embodiment.Current(scene.World!.Body!,scene,state).Clothing == w.Outfit;
        if (scene.WornOutfits?.TryGetValue((actor,w.Key),out var outfit) != true) return true;
        var latest = state.BodyHistory.FindLast(s => s.ActorId == actor && s.Key == outfit.Profile);
        return (latest?.Clothing ?? outfit.Initial) == outfit.Outfit;
    }

    internal static bool Visible(Scene scene, Reading state, string key) =>
        scene.World?.Body?.Wardrobe?.FirstOrDefault(w => w.Key == key) is { } w &&
        !w.Pictured && Detect(w,scene.At(state),state,"sight");

    internal static bool WornInPlace(Scene scene, Reading state, string? id, string? afterClothing) =>
        id != null && scene.World?.Body?.Wardrobe?.Any(w => w.ItemId == id &&
            (w.WearerId ?? scene.ViewpointId) == scene.ViewpointId &&
            (afterClothing != null && w.Outfit != null ? afterClothing == w.Outfit : InOutfit(w,scene,state))) == true;

    private static bool Available(Wearable w, Scene scene, Reading state)
    {
        var actor = w.WearerId ?? scene.ViewpointId;
        return !w.Pictured && InOutfit(w,scene,state) && CharacterReality.ActorPresent(scene,state,actor) &&
            (w.ItemId == null || state.PersonalItems.Any(i => i.SourceId == w.ItemId && i.HolderId == actor &&
                !i.Consumed && i.Container == null && i.Placement == null));
    }

    private static bool Detect(Wearable w, Scene scene, Reading state, string sense)
    {
        if (!WorldRules.CanSense(scene,scene.ViewpointId,sense)) return false;
        if (w.Pictured) return sense.Equals("sight",StringComparison.OrdinalIgnoreCase);
        if (!Available(w,scene,state)) return false;
        if (Sensation(w,sense) is {} detail && !WorldRules.Perceivable(scene,state,detail)) return false;
        if (w.WearerId == null || w.WearerId == scene.ViewpointId) return true;
        return sense.ToLowerInvariant() switch
        {
            "sight" => Attention.Sees(scene,w.WearerId,scene.ViewpointId),
            "hearing" => Attention.ContactReaches(scene,state,w.WearerId,scene.ViewpointId,w.Acoustics?.ThroughDoor==true),
            _ => false
        };
    }

    private static bool Detect(Wearable w, Scene scene, Reading state, PerceptionCue cue) =>
        WorldRules.Perceivable(scene,state,cue) && Detect(w,scene,state,cue.Sense) &&
        (cue == w.Sound || !cue.Sense.Equals("hearing",StringComparison.OrdinalIgnoreCase) ||
            w.Sound is { } sound && WorldRules.Perceivable(scene,state,sound));

    internal static bool Permits(Scene scene, Reading state, PhysicalDemand demand)
    {
        if (scene.World?.Body?.Wardrobe is not { } rows) return true;
        if (demand.EndClothing is { } next && rows.Any(w => w.Outfit == next && w.ItemId != null &&
            !state.PersonalItems.Any(i => i.SourceId == w.ItemId && i.HolderId == scene.ViewpointId &&
                !i.Consumed && i.Container == null && i.Placement == null))) return false;
        if (demand.Wear is not { } rule) return true;
        if (rule.Movement != null && !MovementAllowed(scene,state,rule)) return false;
        foreach (var w in rows)
        {
            if (!rule.Accepts(w.Key) || !rule.Fits(w) || !FootingAllows(scene,state,rule,w) ||
                rule.BlockedCondition != null && string.Equals(WorldRules.ItemCondition(state,w.ItemId!),
                    rule.BlockedCondition,StringComparison.OrdinalIgnoreCase)) continue;
            if (!Corroborated(w,scene,state,rule.Senses) ||
                rule.Encounter is { } contact && !Witnessed(w,scene,state,contact)) continue;
            if (rule.Attention is {} choice) return AttentionAllows(w,scene,state,rule,choice);
            if (rule.NeedsAssociation || rule.Recall != null)
            {
                if ((rule.AssociationKey!=null || w.Pictured || Available(w,scene,state)) &&
                    Meanings(w,scene,state,rule.Recall,rule.AssociationKey,rule.Unresolved).Any()) return true;
                continue;
            }
            // A cited sound can support a listening decision through a door.
            // A physical prerequisite still requires the article itself.
            if (rule.Senses!=null && ObservationOnly(rule)) return true;
            var own = w.WearerId == null || w.WearerId == scene.ViewpointId;
            if (own && !w.Pictured ? Available(w,scene,state) : Detect(w,scene,state,"sight")) return true;
        }
        return false;
    }

    internal static bool RevealsHidden(Scene scene, Reading state, Func<string,bool> mentions)
    {
        foreach (var w in scene.World?.Body?.Wardrobe ?? [])
        {
            if (mentions(w.Evidence) && !Detect(w,scene,state,"sight") ||
                w.Sensations?.Any(c=>mentions(c.Text) && !Detect(w,scene,state,c))==true ||
                w.Association is { } meaning && mentions(meaning.Text) && !Meanings(w,scene,state).Contains(meaning) ||
                w.Reminders?.Any(r => mentions(r.Cue.Text) && !Meanings(w,scene,state,r.Encounter).Contains(r.Cue) ||
                    r.Associations?.Any(a=>mentions(a.Cue.Text) && !Meanings(w,scene,state,r.Encounter).Contains(a.Cue))==true) == true ||
                w.Sound is { } sound && mentions(sound.Text) && !Detect(w,scene,state,sound)) return true;
        }
        return false;
    }

    internal static IEnumerable<string> Observations(BookEdition book, Scene scene, Reading state,
        string? sense = null, string? target = null)
    {
        if (scene.World?.Body?.Wardrobe is not { } rows || scene.Id != state.SceneId ||
            state.Branch != null || ReadingWorld.Position(state) >= 0) yield break;
        scene = scene.At(state);
        bool Requested(string channel) => sense == null || channel.Equals(sense,StringComparison.OrdinalIgnoreCase);
        // A short survey should include what held this character's attention
        // even when unrelated clothing appears earlier in the scene register.
        HashSet<string>? leading=null;
        if (scene.WearDirections!=null && target==null)
        {
            leading=new(StringComparer.Ordinal);
            foreach (var article in rows)
            foreach (var reminder in article.Reminders ?? [])
                if (reminder.Attention!=null &&
                    Meaning(article,scene,state,reminder.Scope,reminder.Encounter,null,false) is {} selected &&
                    Requested(selected.Sense) && PassageSafety.Allows(book,scene,state,selected.Text) &&
                    leading.Add(selected.Text)) yield return selected.Text;
        }
        foreach (var w in rows)
        {
            if (target != null && (!w.Name.Equals(target,StringComparison.OrdinalIgnoreCase) ||
                !w.Pictured && !Available(w,scene,state))) continue;
            if (Requested("sight") && Detect(w,scene,state,"sight") && PassageSafety.Allows(book,scene,state,w.Evidence))
                yield return w.Evidence;
            if (w.Sound is { } sound && Requested(sound.Sense) && Detect(w,scene,state,sound) &&
                PassageSafety.Allows(book,scene,state,sound.Text)) yield return sound.Text;
            foreach (var cue in w.Sensations ?? [])
                if (Requested(cue.Sense) && Detect(w,scene,state,cue) &&
                    PassageSafety.Allows(book,scene,state,cue.Text)) yield return cue.Text;
            foreach (var meaning in Meanings(w,scene,state))
                if (leading?.Contains(meaning.Text)!=true && Requested(meaning.Sense) &&
                    PassageSafety.Allows(book,scene,state,meaning.Text)) yield return meaning.Text;
        }
    }
}
