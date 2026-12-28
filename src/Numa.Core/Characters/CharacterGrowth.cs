using System.Text.Json.Serialization;

namespace Numa.Core;

// The book names each skill or disposition. The same key follows one actor between scenes.
// Ratings are internal. Only the current response belongs in the reader or model context.
public sealed record Experience(string ActionId, int Delta);
// Amount retained is the number of earned steps that survive inactivity.
public sealed record Adaptation(int MinimumSpacing,int RelaxEvery,int Retained,string Evidence)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Encounter { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Sense { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Cue { get; init; }
}

public sealed record DevelopmentTrack(string Key, string Kind, string Below, string AtOrAbove)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Adaptation? Adaptation { get; init; }
    public string? ActorId { get; init; }
    public int Initial { get; init; }
    public int Threshold { get; init; } = 1;
    public IReadOnlyList<Experience> Experiences { get; init; } = [];
    public IReadOnlyList<string> Before { get; init; } = [];
    public IReadOnlyList<string> After { get; init; } = [];
    public string? EquipmentId { get; init; }
    public string? BlockedCondition { get; init; }
    public SituationRequirement? Condition { get; init; }

    internal bool Gates(string action) => Before.Contains(action) || After.Contains(action);
    internal string Actor(Scene scene) => ActorId ?? scene.ViewpointId;
    internal bool Dependent => EquipmentId != null || Condition != null;

    public bool SameScale(DevelopmentTrack prior) =>
        Kind == prior.Kind && Initial == prior.Initial && Threshold == prior.Threshold &&
        EquipmentId == prior.EquipmentId && BlockedCondition == prior.BlockedCondition && Condition == prior.Condition &&
        Adaptation?.MinimumSpacing==prior.Adaptation?.MinimumSpacing && Adaptation?.RelaxEvery==prior.Adaptation?.RelaxEvery &&
        Adaptation?.Retained==prior.Adaptation?.Retained &&
        (Adaptation?.Encounter!=null)==(prior.Adaptation?.Encounter!=null);

    [JsonIgnore]
    public bool IsValid =>
        Text(Key,80) && Text(Below,300) && Text(AtOrAbove,300) && Below != AtOrAbove &&
        (ActorId == null || Text(ActorId,200)) &&
        Kind is "ability" or "confidence" or "expectation" or "habit" &&
        (Adaptation==null || !Dependent && Adaptation.MinimumSpacing is >=0 and <=525600 &&
            Adaptation.RelaxEvery is >=1 and <=525600 && Adaptation.Retained is >=0 and <=10 &&
            Text(Adaptation.Evidence,500) && Adaptation.Evidence.Length>=3 &&
            (Adaptation.Encounter==null ? Adaptation.Sense==null && Adaptation.Cue==null :
                Text(Adaptation.Encounter,100) && Adaptation.Sense is null or "sight" or "hearing" &&
                (Adaptation.Cue==null ? Adaptation.Sense==null && Experiences is { Count:0 } :
                    Text(Adaptation.Cue,240) && Adaptation.Cue.Length>=3))) &&
        Initial is >= 0 and <= 10 && Threshold is > 0 and <= 10 &&
        (Kind == "ability" || Initial < Threshold-1 || Initial > Threshold) &&
        Experiences is { Count: <= 16 } && Experiences.All(e => e != null && Text(e.ActionId,200) &&
            e.Delta is >= -10 and <= 10 and not 0 && (Kind == "ability" || Math.Abs(e.Delta) == 1)) &&
        Experiences.DistinctBy(e => e.ActionId).Count() == Experiences.Count &&
        Actions(Before) && Actions(After) && !Before.Intersect(After).Any() &&
        (EquipmentId == null || Text(EquipmentId,200)) &&
        (BlockedCondition == null || EquipmentId != null && Text(BlockedCondition,60)) &&
        (!Dependent || Kind == "ability" && Initial == 0 && Experiences.Count == 0 &&
            (Condition == null || EquipmentId == null)) &&
        (Dependent || Experiences.Count + Before.Count + After.Count > 0 || ActorId != null);

    private static bool Text(string? s, int max) => !string.IsNullOrWhiteSpace(s) && s.Length <= max &&
        s.Trim() == s && !s.Any(char.IsControl);
    private static bool Actions(IReadOnlyList<string>? ids) => ids is { Count: <= 16 } &&
        ids.All(id => Text(id,200)) && ids.Distinct().Count() == ids.Count;
}

public sealed record CharacterDevelopment(string ActorId, string Key, int Previous, int Level,
    string SceneId, string ActionId, int Revision)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? PractisedAt { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Encounter { get; init; }
    // Previous preserves the append-only chain. Inactivity may have already
    // changed the level by the time the new experience actually occurs.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? AfterInactivity { get; init; }
}

public sealed partial class Scene
{
    // Reuse the validated edition index. Older receipts already identify their
    // scene, so reads do not need a migration to recover the correct history.
    internal IReadOnlyDictionary<string,Scene>? DevelopmentSites { get; set; }
}

public static partial class CharacterGrowth
{
    internal static bool Known(Scene scene, Reading state, DevelopmentTrack track) =>
        track.Condition == null || Situations.HasCurrentKnowledge(state,Situations.Last(state,track.Condition.SituationId),track.Actor(scene));

    internal static bool Meets(Scene scene, Reading state, DevelopmentTrack track) =>
        Level(scene,state,track) >= track.Threshold;

    internal static int Level(Scene scene, Reading state, DevelopmentTrack track)
    {
        var actor = track.Actor(scene);
        if (track.EquipmentId is { } id)
            return state.PersonalItems.Any(i => i.SourceId == id && i.HolderId == actor &&
                !i.Consumed && i.Container == null && i.Placement == null) &&
                (track.BlockedCondition == null || WorldRules.ItemCondition(state,id) != track.BlockedCondition)
                ? track.Threshold : 0;
        if (track.Condition != null)
            return Situations.Meets(state,track.Condition,actor) ? track.Threshold : 0;
        return LevelAt(Last(scene,state,actor,track.Key,state.Minute),state.Minute,track);
    }

    internal static int LevelAt(CharacterDevelopment? prior,int minute,DevelopmentTrack track)
    {
        if(prior?.PractisedAt is not int at || track.Adaptation is not { } schedule)return prior?.Level ?? track.Initial;
        return track.Initial + Remaining(prior.Level-track.Initial,minute,at,schedule.RelaxEvery,schedule.Retained);
    }

    internal static int Remaining(int distance,int now,int at,int every,int retained)
    {
        var lapses=Math.Max(0L,(long)now-at)/every;
        var loss=(int)Math.Min(lapses,Math.Max(0,Math.Abs(distance)-retained));
        return distance-Math.Sign(distance)*loss;
    }

    private static CharacterDevelopment? Last(Scene scene,Reading state,string actor,string key,int minute)
    {
        var records=state.DevelopmentHistory;
        int index=records.FindLastIndex(change=>change.ActorId==actor && change.Key==key &&
            Current(scene,state,change,minute));
        if (index<0 || records[index].Encounter==null) return index<0 ? null : records[index];
        return VerifiedPractice(scene,state,records,index);
    }

    private static bool Current(Scene scene,Reading state,CharacterDevelopment entry,int minute)
    {
        if (entry.Revision<0 || entry.Revision>state.Revision || entry.PractisedAt>minute) return false;
        if (scene.DevelopmentSites?.GetValueOrDefault(entry.SceneId) is not {} origin) return false;
        if (origin.HistoryScope!=scene.HistoryScope) return false;
        if (entry.Revision==0) return entry.Encounter==null;
        int index=entry.Revision-1-Math.Max(0,state.Revision-state.Turns.Count);
        if (index<0) return entry.Encounter==null;
        if (index>=state.Turns.Count || state.Turns[index] is not {} turn ||
            turn.Revision!=entry.Revision || entry.PractisedAt==null && turn.Minute>minute) return false;
        var track=origin.World?.Development?.FirstOrDefault(t=>t.Actor(origin)==entry.ActorId && t.Key==entry.Key);
        if (track?.Adaptation?.Encounter==null) return entry.Encounter==null;
        return entry.PractisedAt==turn.Minute && track.Adaptation.Encounter==entry.Encounter &&
            origin.Actions.FirstOrDefault(a=>a.Id==entry.ActionId) is {} action &&
            PersonalSignal.Performed(origin,action,turn) &&
            (entry.ActorId==origin.ViewpointId || Received(origin,state,entry.ActorId,action,turn,track.Adaptation)) &&
            track.Experiences.FirstOrDefault(e=>e.ActionId==entry.ActionId) is {} step &&
            Math.Clamp((entry.AfterInactivity ?? entry.Previous)+step.Delta,0,10)==entry.Level;
    }

    internal static bool Eligible(Scene scene, Reading state, string action) =>
        scene.World?.Development?.All(track => !track.Gates(action) ||
            Known(scene,state,track) && track.After.Contains(action) == Meets(scene,state,track)) != false;

    internal static CharacterDevelopment? Change(Scene scene,Reading state,DevelopmentTrack track,int delta,string actionId,
        int? practiceMinute=null)
    {
        var minute=practiceMinute ?? state.Minute;
        var actor=track.Actor(scene);
        var prior=Last(scene,state,actor,track.Key,minute);
        if (practiceMinute==null && prior?.Revision==state.Revision && prior.SceneId==scene.Id &&
            prior.ActionId==actionId) return null;
        if (track.Adaptation?.Encounter is {} occasion &&
            state.DevelopmentHistory.Exists(d=>d.ActorId==actor && d.Key==track.Key && d.Encounter==occasion &&
                Current(scene,state,d,minute))) return null;
        if(track.Adaptation is { } schedule && prior?.PractisedAt is int previousMinute &&
            (long)minute-previousMinute<schedule.MinimumSpacing)return null;
        var previous=LevelAt(prior,minute,track);
        var level=Math.Clamp(previous+delta,0,10);
        if(level==previous && (track.Adaptation==null || prior?.PractisedAt==minute || level==track.Initial))return null;
        return new(actor,track.Key,prior?.Level??previous,level,scene.Id,actionId,state.Revision)
        {
            PractisedAt=track.Adaptation==null ? null : minute,
            Encounter=track.Adaptation?.Encounter,
            AfterInactivity=prior!=null && prior.Level!=previous ? previous : null
        };
    }

    internal static Reading Experience(Scene scene, Reading state, StoryAction action)
    {
        if (scene.World?.Development is not { } tracks || state.Turns.LastOrDefault() is not {} turn ||
            turn.Revision!=state.Revision || turn.FromSceneId!=scene.Id || turn.ActionId!=action.Id ||
            ActionTiming.WasInterrupted(turn)) return state;
        var changes = new List<CharacterDevelopment>();
        foreach (var track in tracks)
        {
            if (track.Experiences.FirstOrDefault(e => e.ActionId == action.Id) is not { } experience) continue;
            var actor = track.Actor(scene);
            if (!Experienced(scene,state,track,actor,action,turn)) continue;
            if (Change(scene,state,track,experience.Delta,action.Id) is { } change) changes.Add(change);
        }
        return changes.Count == 0 ? state : state with { DevelopmentHistory = [..state.DevelopmentHistory,..changes] };
    }

    internal static Reading Observe(Scene origin, Scene destination, Reading state)
    {
        if (origin.World?.Development == null && destination.World?.Development == null ||
            state.Branch != null || ReadingWorld.Position(state)>=0) return state;
        var changes = new List<CharacterDevelopment>();
        foreach (var scene in origin == destination ? new[] { origin } : new[] { origin,destination })
        foreach (var track in scene.World?.Development ?? [])
        {
            if (!track.Dependent || !Known(scene,state,track)) continue;
            var actor = track.Actor(scene);
            if (changes.Any(c => c.ActorId == actor && c.Key == track.Key &&
                scene.DevelopmentSites?.GetValueOrDefault(c.SceneId)?.HistoryScope==scene.HistoryScope)) continue;
            var previous = Last(scene,state,actor,track.Key,state.Minute)?.Level ?? track.Initial;
            var level = Level(scene,state,track);
            if (level != previous)
                changes.Add(new(actor,track.Key,previous,level,scene.Id,state.Turns.LastOrDefault()?.ActionId ?? "",state.Revision));
        }
        return changes.Count == 0 ? state : state with { DevelopmentHistory = [..state.DevelopmentHistory,..changes] };
    }

    public static IReadOnlyList<string> Visible(BookEdition book, Scene scene, Reading state)
    {
        if (scene.ViewpointId == "source-narrator" || state.SceneId != scene.Id) return [];
        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Include(Scene at, DevelopmentTrack track)
        {
            if (track.Actor(at) != scene.ViewpointId || !seen.Add(track.Key) || !Known(at,state,track)) return;
            var text = Meets(at,state,track) ? track.AtOrAbove : track.Below;
            if (PassageSafety.Allows(book,scene,state,text)) lines.Add(text);
        }
        foreach (var track in scene.World?.Development ?? []) Include(scene,track);
        foreach (var entry in state.DevelopmentHistory.TakeLast(64).Reverse())
        {
            if (lines.Count >= 8) break;
            if (entry.ActorId == scene.ViewpointId && !seen.Contains(entry.Key) &&
                book.ScenesById.TryGetValue(entry.SceneId,out var at) &&
                at.HistoryScope==scene.HistoryScope && Current(at,state,entry,state.Minute) &&
                at.World?.Development?.FirstOrDefault(t => t.Actor(at) == entry.ActorId && t.Key == entry.Key) is { } track)
                Include(at,track);
        }
        return lines.Distinct(StringComparer.Ordinal).Take(8).ToArray();
    }
}
