namespace Numa.Core;

// Labels describe the editor's reading. Only the matching authored cue can be
// shown. Feelings never grant access, alter custody or express consent.
public sealed record ObjectAssociation(string Key,string State,IReadOnlyList<string> Feelings,PerceptionCue Cue)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Pull { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Senses { get; init; }
    public string? EarlierEncounter { get; init; }
    public int? WithinMinutes { get; init; }
}

public sealed record GaitPractice(int After,int WithinMinutes,int ExtraEffort,string Evidence);

public static partial class Wardrobe
{
    public static bool RequiresMotiveFormat(PhysicalProfile? body) =>
        body?.Wardrobe?.Any(w=>w?.Reminders?.Any(r=>r?.Associations!=null)==true)==true ||
        body?.Demands?.Any(d=>d?.Wear?.AssociationKey!=null || d?.Wear?.Movement?.Footing?.Practice!=null)==true;

    private static bool ValidAssociations(Wearable item,WearReminder reminder)
    {
        if (reminder.Associations is not {} rows) return true;
        return rows.Count is >0 and <=8 &&
            rows.All(row=>row!=null && Short(row.Key) && row.State is "present" or "missing" or "expected" or "returned" or "image" &&
                row.Feelings is { Count:>0 and <=4 } && row.Feelings.All(f=>Short(f,60)) &&
                row.Feelings.Distinct(StringComparer.OrdinalIgnoreCase).Count()==row.Feelings.Count &&
                row.Cue is { Evidence.Length:>=3 } && Cue(row.Cue) && row.Cue.Text!=reminder.Cue.Text &&
                (row.EarlierEncounter==null || Short(row.EarlierEncounter) && row.EarlierEncounter!=reminder.Encounter) &&
                row.WithinMinutes is not (<1 or >525600) &&
                (row.Pull==null || reminder.Attention!=null && ValidPull(row.Pull)) &&
                (row.State!="expected" || row.Cue.When!=null) &&
                (item.Pictured ? row.State=="image" && row.Cue.Sense=="sight" : row.State!="image") &&
                (row.State is "present" or "image" || item.Outfit!=null) &&
                Supports(item,row.Senses) && (row.State is not ("missing" or "expected") || row.Senses==null) &&
                (!row.Cue.Sense.Equals("hearing",StringComparison.OrdinalIgnoreCase) ||
                    item.Sound!=null && row.State is "present" or "returned")) &&
            rows.DistinctBy(r=>r.Key).Count()==rows.Count && rows.DistinctBy(r=>r.Cue.Text).Count()==rows.Count &&
            rows.DistinctBy(r=>(r.State,r.EarlierEncounter)).Count()==rows.Count;
    }

    private static int? Earlier(Wearable item,Scene scene,Reading state,string? scope,string key,int before)
    {
        if (scene.WearSources?.GetValueOrDefault(key) is not {} source || !Related(scene,item,source,scope) ||
            source.Encounter.PartnerId is {} partner && CharacterReality.Masked(scene,state,partner)) return null;
        for (int i=before-2;i>=Math.Max(0,state.Turns.Count-4096);i--)
            if (state.Turns[i].Wear?.Encounter==key && WitnessReceipt(source,state,state.Turns[i],i)) return i+1;
        return null;
    }

    // Lack of visibility, a masked person, a closed door or silence are not
    // proof that an article has gone. Require the wearer's own recorded change.
    private static bool RemovedSince(Wearable item,Scene scene,Reading state,int revision)
    {
        if (item.Outfit==null || (item.WearerId ?? scene.ViewpointId)!=scene.ViewpointId) return false;
        var profile=scene.World!.Body!;
        var limit=Math.Max(0,state.BodyHistory.Count-4096);
        bool changedAway=false;
        for (int i=state.BodyHistory.Count-1;i>=limit;i--)
        {
            var change=state.BodyHistory[i];
            if (change.Revision>state.Revision || change.ActorId!=scene.ViewpointId || change.Key!=profile.Key) continue;
            if (change.Clothing==item.Outfit && changedAway) return true;
            if (change.Revision<revision) return false;
            // An unrelated change of posture in another outfit is insufficient.
            if (change.Clothing!=item.Outfit) changedAway=true;
        }
        return limit==0 && changedAway && profile.Clothing==item.Outfit;
    }

    private static ObjectAssociation? ActiveAssociation(Wearable item,WearReminder reminder,Scene scene,Reading state,int revision)
    {
        if (reminder.Associations is not {} rows ||
            reminder.Cue.When is {} when && !CharacterReality.Meets(state,scene.ViewpointId,when) ||
            reminder.Cue.BlockedBy.Any(kind=>WorldRules.Active(state,kind))) return null;
        bool removed=RemovedSince(item,scene,state,revision);
        bool current=item.Pictured ? Detect(item,scene,state,"sight") : Available(item,scene,state);
        bool missing=removed && !InOutfit(item,scene,state);
        if (!missing && !current) return null;
        int elapsed=state.Minute-state.Turns[revision-1].Minute;
        ObjectAssociation? best=null;
        int rank=0;
        bool tied=false;
        foreach (var row in rows)
        {
            if (elapsed>row.WithinMinutes || !WorldRules.Perceivable(scene,state,row.Cue) ||
                !Corroborated(item,scene,state,row.Senses) ||
                row.Senses?.Contains("hearing")==true && !FamiliarSound(item,scene,state) ||
                row.EarlierEncounter is {} previous && Earlier(item,scene,state,reminder.Scope,previous,revision)==null) continue;
            if (row.State is "present" or "returned" or "image")
            {
                if (!current || row.State=="returned" && !removed || !Detect(item,scene,state,row.Cue) ||
                    row.Cue.Sense.Equals("hearing",StringComparison.OrdinalIgnoreCase) &&
                    (!WorldRules.Perceivable(scene,state,item.Sound!) || !FamiliarSound(item,scene,state))) continue;
            }
            else if (!missing) continue;
            // A witnessed return or a separately established expectation is
            // more specific than ordinary presence or a change of clothing.
            int specificity=(row.State is "expected" or "returned" ? 3 : 1)+(row.EarlierEncounter!=null ? 1 : 0);
            if (specificity==rank) tied=true;
            if (specificity<=rank) continue;
            best=row;
            rank=specificity;
            tied=false;
        }
        return tied ? null : best;
    }

    private static bool ValidPractice(WearMovement motion,WearFooting footing) =>
        footing.Practice is not {} practice ||
        practice.After is >=1 and <=64 && practice.WithinMinutes is >=1 and <=525600 &&
        practice.ExtraEffort>=0 && practice.ExtraEffort<motion.ExtraEffort &&
        Short(practice.Evidence,240) && practice.Evidence.Length>=3;

    private static int Repetitions(Scene scene,Reading state,Wearable item,WearFooting footing)
    {
        var gait=Embodiment.Current(scene.World!.Body!,scene,state).Gait;
        return gait is { Repetitions:>0 } && gait.Article==item.Key && gait.Surface==footing.Surface &&
            gait.Description==footing.Gait && footing.Practice is {} practice &&
            state.Minute>=gait.Minute && state.Minute-gait.Minute<=practice.WithinMinutes && CurrentGait(scene,state,gait)
            ? gait.Repetitions : 0;
    }
}
