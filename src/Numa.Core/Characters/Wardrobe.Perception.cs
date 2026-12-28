namespace Numa.Core;

public static partial class Wardrobe
{
    public static bool RequiresTreatmentFormat(PhysicalProfile? body) =>
        body?.Wardrobe?.Any(w=>w is { Pictured:true } or { Category:not null } or { Sensations:not null } ||
            w?.Reminders?.Any(r=>r?.Scope!=null || r?.Associations?.Any(a=>a?.Senses!=null)==true)==true)==true ||
        body?.Demands?.Any(d=>d?.Wear is { Unresolved:true } or { Senses:not null })==true;

    private static PerceptionCue? Sensation(Wearable item,string sense) =>
        item.Sensations?.FirstOrDefault(c=>c.Sense.Equals(sense,StringComparison.OrdinalIgnoreCase));

    private static bool ValidSensations(Wearable item)
    {
        if (item.Category!=null && !Short(item.Category)) return false;
        if (item.Pictured && (item.ItemId!=null || item.WearerId!=null || item.Outfit!=null ||
            item.Sound!=null || item.Sensations!=null || item.Association is { Sense:not "sight" })) return false;
        return item.Sensations is not {} cues || cues.Count is >0 and <=8 &&
            cues.All(c=>c is { Evidence.Length:>=3 } && Cue(c) && c.Sense.ToLowerInvariant() is not ("sight" or "hearing")) &&
            cues.DistinctBy(c=>c.Sense,StringComparer.OrdinalIgnoreCase).Count()==cues.Count &&
            cues.DistinctBy(c=>c.Text).Count()==cues.Count;
    }

    // Sight and sound already have dedicated evidence. Additional channels
    // require a separate local cue for this wearer, even in an invented world.
    private static bool Supports(Wearable item,IReadOnlyList<string>? senses) =>
        senses==null || senses.Count is >0 and <=8 &&
            senses.All(s=>Short(s,40) && (s=="sight" || s=="hearing" && item.Sound!=null || Sensation(item,s)!=null)) &&
            senses.Distinct(StringComparer.OrdinalIgnoreCase).Count()==senses.Count;

    private static bool Corroborated(Wearable item,Scene scene,Reading state,IReadOnlyList<string>? senses) =>
        senses==null || senses.All(s=>s=="hearing" ? Detect(item,scene,state,item.Sound!) : Detect(item,scene,state,s));

    private static bool ObservationOnly(WearRequirement rule) =>
        rule.Movement==null && rule.MinimumRiseMm==null && rule.MaximumRiseMm==null && rule.BlockedCondition==null;

    private static bool ValidObservation(WearRequirement rule,Wearable[] matches)
    {
        if (rule.Unresolved && (rule.AssociationKey!=null || rule.Recall==null ||
            matches[0].Reminders?.Any(r=>r.Encounter==rule.Recall && r.Associations!=null)!=true)) return false;
        if (matches.Any(w=>!Supports(w,rule.Senses))) return false;
        if (!matches.Any(w=>w.Pictured)) return true;
        // A picture can be inspected and remembered but can never count as a
        // physical alternative, affect gait, identify a bystander or make sound.
        return matches.Length==1 && ObservationOnly(rule) &&
            (rule.Recall!=null || rule.Encounter!=null || rule.NeedsAssociation || rule.Senses!=null) &&
            rule.Encounter is null or { Sense:"sight",PartnerId:null };
    }

    // Follow history continuity. A named place takes priority. When neither
    // scene has a place ID the editor can link two identical location labels.
    private static string? Setting(Scene scene) => scene.PlaceId is {} id ? "id:"+id :
        string.IsNullOrWhiteSpace(scene.Location) ? null : "label:"+scene.Location;

    internal static bool Related(Scene scene,Wearable item,WearSource source,string? scope) => scope switch
    {
        null => item.Key==source.Article,
        "material" => item.Material!=null && item.Material==source.Material,
        "class" => item.Category!=null && item.Category==source.Category,
        "setting" => source.Place!=null && Setting(scene)==source.Place,
        "wearer" => !item.Pictured && source.Wearer!=null && source.Wearer==(item.WearerId ?? scene.ViewpointId) &&
            (source.Wearer==scene.ViewpointId || source.Wearer==source.Encounter.PartnerId),
        _ => false
    };

    // A material, class, identified wearer or place may have a separate
    // history. Only deliberately linked decisions participate in those
    // histories. An incidental match on another article proves nothing.
    private static bool InScope(Scene scene,Wearable item,WearSource source,string? scope) =>
        Related(scene,item,source,scope) &&
            (item.Reminders!.FirstOrDefault(r=>r.Encounter==source.Encounter.Key)?.Scope==scope);
}
