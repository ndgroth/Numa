namespace Numa.Core;

// A floor, gait and sound signature are edition terms. Neither elevation
// nor a particular finish implies discomfort, interest or a sound.
public sealed record WearFooting(string Surface,string Gait)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GaitPractice? Practice { get; init; }
    public string? RequiresGait { get; init; }
    public int? MaximumFatigue { get; init; }
    public decimal? MaximumHeelMm { get; init; }
    public decimal? MaximumPlatformMm { get; init; }
}

public sealed record GaitState(string Article,string Surface,string Description)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Repetitions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Minute { get; init; }
}

public sealed record WearAcoustics(string Surface,string Signature,string Effect)
{
    public bool ThroughDoor { get; init; }
    public int FamiliarAfter { get; init; }
}

public static partial class Wardrobe
{
    public static bool RequiresMaterialFormat(PhysicalProfile? body) =>
        body?.Wardrobe?.Any(w=>w?.Acoustics!=null)==true ||
        body?.Demands?.Any(d=>d?.Wear?.Movement?.Footing!=null)==true;

    private static bool ValidAcoustics(Wearable item) =>
        item.Acoustics is not { } sound ||
        item.Sound is { Text.Length: >=3 and <= StorySound.MaximumSoundEvidenceLength } cue &&
        Short(sound.Surface,80) && Short(sound.Signature,80) && Short(sound.Effect,80) && StorySound.Effects.Contains(sound.Effect) &&
        sound.Effect!=StorySound.Silence && sound.FamiliarAfter is >=0 and <=8 &&
        (cue.Evidence ?? cue.Text).Contains(sound.Surface,StringComparison.OrdinalIgnoreCase) &&
        (!sound.ThroughDoor || item.WearerId!=null) &&
        (sound.FamiliarAfter==0 || item.Reminders?.Any(r=>r.Cue.Sense=="hearing")==true);

    private static bool ValidFooting(PhysicalProfile profile,WearRequirement rule,WearMovement movement,Wearable[] matches)
    {
        if (movement.Footing is not { } footing) return true;
        if (!Short(footing.Surface,80) || !Short(footing.Gait,120) || !ValidPractice(movement,footing) ||
            !movement.Evidence.Contains(footing.Surface,StringComparison.OrdinalIgnoreCase) ||
            footing.RequiresGait!=null && !Short(footing.RequiresGait,120) ||
            footing.MaximumFatigue < 0 || footing.MaximumFatigue > profile.Endurance ||
            footing.MaximumHeelMm is <0 or >10000 || footing.MaximumPlatformMm is <0 or >10000) return false;
        return matches.All(w=>(footing.MaximumHeelMm==null || w.HeelMm!=null) &&
            (footing.MaximumPlatformMm==null || w.PlatformMm!=null)) && matches.Any(w=>rule.Fits(w) && Clears(footing,w));
    }

    private static bool Clears(WearFooting footing,Wearable item) =>
        !(item.HeelMm>footing.MaximumHeelMm || item.PlatformMm>footing.MaximumPlatformMm);

    private static bool FootingAllows(Scene scene,Reading state,WearRequirement rule,Wearable item)
    {
        if (rule.Movement?.Footing is not { } footing) return true;
        var body=Embodiment.Current(scene.World!.Body!,scene,state);
        return Clears(footing,item) && !(body.Fatigue>footing.MaximumFatigue) &&
            (footing.RequiresGait==null || body.Gait is { } gait && gait.Article==item.Key &&
                gait.Description==footing.RequiresGait && CurrentGait(scene,state,gait));
    }

    internal static bool CurrentGait(Scene scene,Reading state,GaitState gait) =>
        scene.World?.Body?.Wardrobe?.Any(w=>w.Key==gait.Article && Available(w,scene,state) &&
            (w.WearerId ?? scene.ViewpointId)==scene.ViewpointId)==true;

    internal static GaitState? NextGait(Scene scene,Reading before,Reading next,BodyState body,PhysicalDemand? demand)
    {
        if (demand?.EndClothing!=null && body.Clothing!=demand.EndClothing) return null;
        if (demand?.Wear is { Movement.Footing:{} surface } wear)
        {
            var matches=scene.World!.Body!.Wardrobe!.Where(w=>wear.Accepts(w.Key) && wear.Fits(w) &&
                FootingAllows(scene,before,wear,w) && Available(w,scene,before)).Take(2).ToArray();
            if (matches is not [var article]) return null;
            var gait=new GaitState(article.Key,surface.Surface,surface.Gait);
            return surface.Practice==null ? gait : gait with
                { Repetitions=Math.Min(64,Repetitions(scene,before,article,surface)+1), Minute=next.Minute };
        }
        return body.Gait is { } prior && (demand?.EndPosture==null || demand.EndPosture==body.Posture) &&
            CurrentGait(scene,next,prior) ? prior : null;
    }

    private static bool MatchesContact(Scene scene,Wearable item,WearSource source) =>
        source.Article==item.Key && source.Chapter<=scene.Chapter &&
        source.Encounter.Sense=="hearing" && source.Signature==item.Acoustics?.Signature &&
        source.Wearer==(item.WearerId ?? scene.ViewpointId) &&
        (source.Wearer==scene.ViewpointId || source.Encounter.PartnerId==source.Wearer);

    private static bool FamiliarSound(Wearable w,Scene scene,Reading state)
    {
        if (w.Acoustics is not { FamiliarAfter:>0 } sound) return true;
        if (scene.WearSources is not {} sources ||
            w.WearerId is {} other && CharacterReality.Masked(scene,state,other)) return false;
        var heard=new HashSet<string>(StringComparer.Ordinal);
        for (int i=state.Turns.Count-1;i>=Math.Max(0,state.Turns.Count-4096);i--)
        {
            var turn=state.Turns[i];
            if (turn.Wear?.Encounter is {} key && sources.TryGetValue(key,out var source) &&
                MatchesContact(scene,w,source) && WitnessReceipt(source,state,turn,i) &&
                heard.Add(key) && heard.Count>=sound.FamiliarAfter) return true;
        }
        return false;
    }

    private static bool WitnessReceipt(WearSource source,Reading state,Turn turn,int index) =>
        turn.Minute<=state.Minute && turn.Revision==index+1 && turn.Revision<=state.Revision &&
        source.Trigger.Matches(turn) && turn.Passage.Contains(source.Encounter.Evidence,StringComparison.Ordinal);

    // Audio design receives only the audible wording and the selected local
    // effect. Hidden wearer identities and private interpretations stay here.
    internal static IEnumerable<(string Text,string? Effect)> Contacts(BookEdition book,Scene scene,Reading state)
    {
        if (state.SceneId!=scene.Id || state.Branch!=null || ReadingWorld.Position(state)>=0) yield break;
        scene=scene.At(state);
        foreach (var article in scene.World?.Body?.Wardrobe ?? [])
            if (article is { Acoustics:{} audio,Sound:{} sound })
                yield return (sound.Text, Detect(article,scene,state,sound) &&
                    PassageSafety.Allows(book,scene,state,sound.Text) ? audio.Effect : null);
    }
}
