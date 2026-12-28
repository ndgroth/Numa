namespace Numa.Core;

// The units, posture, garments and movement limits are supplied by the
// manuscript. No default anatomy, number of limbs or clothing is assumed.
public sealed record PhysicalProfile(string Key,string Posture,int Grips,int Endurance,IReadOnlyList<PhysicalDemand> Demands)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Wearable>? Wardrobe { get; init; }
    public int InitialFatigue { get; init; }
    public string? Clothing { get; init; }
    public decimal? Width { get; init; }
    public string? Unit { get; init; }
    public int RestMinutes { get; init; }
}
public sealed record PractisedEffort(string Track,int Effort,string Evidence);
public sealed record PhysicalDemand(string ActionId)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WearRequirement? Wear { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PractisedEffort? Practice { get; init; }
    public string? Posture { get; init; }
    public string? Clothing { get; init; }
    public int FreeGrips { get; init; }
    public int Effort { get; init; }
    public decimal? Clearance { get; init; }
    public string? EndPosture { get; init; }
    public string? EndClothing { get; init; }
    public int? EndOccupancy { get; init; }
}
public sealed record BodyState(int Revision,string ActorId,string Key,string Posture,string? Clothing,int Fatigue,int Occupied)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GaitState? Gait { get; init; }
}

public static class Embodiment
{
    public static bool Valid(PhysicalProfile p)
    {
        static bool Text(string? s)=>s is { Length:>0 and <=100 } && !s.Any(char.IsControl) && !string.IsNullOrWhiteSpace(s);
        return Text(p.Key) && Text(p.Posture) && (p.Clothing==null || Text(p.Clothing)) &&
            p.Grips is >=0 and <=32 && p.Endurance is >=1 and <=10000 &&
            p.InitialFatigue>=0 && p.InitialFatigue<=p.Endurance && p.RestMinutes is >=0 and <=1440 &&
            (p.Width==null ? p.Unit==null : p.Width>0 && Text(p.Unit)) &&
            p.Demands is { Count:<=32 } && p.Demands.All(d=>d!=null && Text(d.ActionId) &&
                d.FreeGrips>=0 && d.FreeGrips<=p.Grips && d.EndOccupancy is not <0 && !(d.EndOccupancy>p.Grips)) && ValidDemands(p);
    }

    private static bool ValidDemands(PhysicalProfile p) =>
        p.Demands.DistinctBy(d=>d.ActionId).Count()==p.Demands.Count &&
        p.Demands.All(d=>d.Effort>=-p.Endurance && d.Effort<=p.Endurance &&
            (d.Practice is not { } learned || learned.Effort>=0 && learned.Effort<d.Effort &&
                !string.IsNullOrWhiteSpace(learned.Track) && learned.Track.Length<=80 &&
                learned.Evidence is {Length:>=3 and <=240} && !string.IsNullOrWhiteSpace(learned.Evidence)) &&
            (d.Clearance==null || d.Clearance>0 && p.Width!=null) &&
            new[]{d.Posture,d.EndPosture,d.Clothing,d.EndClothing}.All(v=>v==null ||
                !string.IsNullOrWhiteSpace(v) && v.Length<=100 && !v.Any(char.IsControl))) && Wardrobe.Valid(p);

    internal static BodyState Current(PhysicalProfile p,Scene scene,Reading state) =>
        state.BodyHistory.FindLast(s=>s.ActorId==scene.ViewpointId && s.Key==p.Key) ??
            new(0,scene.ViewpointId,p.Key,p.Posture,p.Clothing,p.InitialFatigue,0);

    private static int Held(Scene scene,Reading state,string? afterClothing = null) => state.PersonalItems.Count(i=>
        i.HolderId==scene.ViewpointId && !i.Consumed && i.Container==null && i.Placement==null &&
        !Wardrobe.WornInPlace(scene,state,i.SourceId,afterClothing));

    internal static bool CanHold(Scene scene,Reading state) => HasFreeGrips(scene, state, 1);

    internal static bool HasFreeGrips(Scene scene, Reading state, int required) =>
        scene.World?.Body is not { } profile ||
        profile.Grips - Current(profile, scene, state).Occupied - Held(scene, state) >= required;

    internal static int Effort(Scene scene,Reading state,PhysicalDemand demand)
    {
        int extra = Wardrobe.MovementCost(scene,state,demand.Wear);
        if(demand.Practice is { } learned && scene.World?.Development?.FirstOrDefault(t=>
            t.Actor(scene)==scene.ViewpointId && t.Key==learned.Track) is { } track && CharacterGrowth.Meets(scene,state,track))
            return learned.Effort+extra;
        return demand.Effort+extra;
    }

    internal static bool Eligible(Scene scene,Reading state,StoryAction action)
    {
        if (scene.World?.Body is not { } p) return true;
        var body=Current(p,scene,state);
        var demand=p.Demands.FirstOrDefault(d=>d.ActionId==action.Id);
        var held=Held(scene,state);
        if (action.ItemUpdate is { HolderId: { } actor,Container:null,Placement:null,Consumed:false } update &&
            actor==scene.ViewpointId && !state.PersonalItems.Any(i=>i.Id==update.Id && i.HolderId==actor && i.Container==null) &&
            held+body.Occupied>=p.Grips) return false;
        if (action.Handoff?.ToId==scene.ViewpointId && held+body.Occupied>=p.Grips) return false;
        if (p.Wardrobe != null && demand?.EndClothing is { } clothing)
        {
            if (Held(scene,state,clothing)+(demand.EndOccupancy ?? body.Occupied)>p.Grips) return false;
        }
        else if (demand?.EndOccupancy+held>p.Grips) return false;
        return demand==null || (demand.Posture==null || demand.Posture==body.Posture) &&
            Wardrobe.Permits(scene,state,demand) &&
            (demand.Clothing==null || demand.Clothing==body.Clothing) && !(p.Width>demand.Clearance) &&
            body.Fatigue+Effort(scene,state,demand)<=p.Endurance &&
            (demand.FreeGrips==0 || p.Grips-body.Occupied-held>=demand.FreeGrips);
    }

    internal static Reading Record(Scene scene,Reading before,Reading next,StoryAction action)
    {
        if (scene.World?.Body is not { } p) return next;
        var body=Current(p,scene,before);
        var demand=p.Demands.FirstOrDefault(d=>d.ActionId==action.Id);
        var rest=action.Id=="wait-in-place" && p.RestMinutes>0 ? (next.Minute-before.Minute)/p.RestMinutes : 0;
        var after=body with { Fatigue=Math.Clamp(body.Fatigue+(demand==null ? 0 : Effort(scene,before,demand))-rest,0,p.Endurance),
            Posture=demand?.EndPosture??body.Posture,Clothing=demand?.EndClothing??body.Clothing,
            Occupied=demand?.EndOccupancy??body.Occupied,Gait=Wardrobe.NextGait(scene,before,next,body,demand) };
        return after==body ? next : next with { BodyHistory=[..next.BodyHistory,after with { Revision=next.Revision }] };
    }

    public static IEnumerable<string> Visible(BookEdition book,Scene scene,Reading state)
    {
        if (scene.World?.Body is not { } p) yield break;
        var body=Current(p,scene,state);
        foreach (var text in new[]{body.Posture,body.Clothing})
            if (text!=null && PassageSafety.Allows(book,scene,state,text)) yield return text;
        yield return $"Free grips {Math.Max(0,p.Grips-Held(scene,state)-body.Occupied)} of {p.Grips} · Fatigue {body.Fatigue} of {p.Endurance}";
        if (p.Width!=null) yield return $"Width {p.Width} {p.Unit}";
        if (body.Gait is { } gait && Wardrobe.CurrentGait(scene,state,gait) &&
            PassageSafety.Allows(book,scene,state,gait.Description)) yield return gait.Description;
        foreach (var detail in Wardrobe.Observations(book,scene,state)) yield return detail;
    }
}
