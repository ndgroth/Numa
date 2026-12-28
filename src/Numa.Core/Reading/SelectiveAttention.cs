using System.Text.Json.Serialization;

namespace Numa.Core;

// The first impression is involuntary. Only a deliberate response can
// satisfy a later decision. Each interpretation belongs to one viewpoint.
public sealed record AttentionMemory(StoryTrigger Earlier,string Cue,string Changed,int? WithinMinutes=null)
{
    public bool Valid(BookEdition book,Scene viewer) =>
        Earlier!=null && !string.IsNullOrEmpty(Earlier.SceneId) &&
        book.FindScene(Earlier.SceneId) is {Ending:false,Interventions.Count:0,ReplyReturn:null} origin &&
        origin.ViewpointId==viewer.ViewpointId && origin.HistoryScope==viewer.HistoryScope &&
        origin.Chapter<viewer.Chapter && PrivatePurpose.Line(Cue,220) && PrivatePurpose.Line(Changed,600) &&
        WithinMinutes is not (<1 or >525600) &&
        origin.Actions.FirstOrDefault(a=>a.Id==Earlier.ActionId) is
            {Participation:null,ParticipationRequires:null,Inspection:null,Timing:null,Discretion:null} action &&
        !ReadingControls.Utility(action) && !action.IsIncidental && action.Passage.Contains(Cue,StringComparison.Ordinal);

    internal int? Revision(BookEdition book,Reading state,int through,int minute)
    {
        if (through>state.Turns.Count || through<1) return null;
        var scene=book.FindScene(Earlier.SceneId)!;
        var action=scene.Actions.Single(a=>a.Id==Earlier.ActionId);
        for (int i=through-1;i>=Math.Max(0,through-4096);i--)
        {
            var turn=state.Turns[i];
            if (turn.Revision!=i+1 || turn.Minute>minute || minute-turn.Minute>WithinMinutes) return null;
            if (PersonalSignal.Performed(scene,action,turn)) return turn.Revision;
        }
        return null;
    }
}

public sealed record AttentionImpression(string Cue,string Sense,string Meaning,int? EarlierTurn)
{
    // Private Studio trial on an existing passage. Nothing is awarded to
    // the reader and no extra action is added to the published scene.
    public static AttentionImpression? Rehearse(BookEdition book,Scene scene,Reading state,string sense,string cue,
        string first,AttentionMemory? memory=null) =>
        book.FindScene(scene.Id)==scene && state.BookId==book.Id && state.Edition==book.Edition &&
        state.SceneId==scene.Id && state.Branch==null && ReadingWorld.Position(state)<0 &&
        state.Turns.Count==state.Revision && !scene.Ending && scene.ViewpointId!="source-narrator" &&
        SelectiveAttention.Supported(scene,sense) && PrivatePurpose.Line(cue,200) && PrivatePurpose.Line(first,600) &&
        scene.Passage.Contains(cue,StringComparison.Ordinal) && memory?.Valid(book,scene)!=false
            ? Read(book,scene,state,sense,cue,first,memory) : null;

    internal static AttentionImpression? Read(BookEdition book,Scene scene,Reading state,string sense,string cue,
        string first,AttentionMemory? memory)
    {
        if (!WorldRules.CanSense(scene,scene.ViewpointId,sense) || CharacterReality.Interrupted(state) ||
            !SceneContinuity.Passage(scene,state).Contains(cue,StringComparison.Ordinal)) return null;
        var earlier=memory?.Revision(book,state,state.Revision,state.Minute);
        var meaning=earlier==null ? first : memory!.Changed;
        if (!PassageSafety.AllowsSupplement(book,scene,state,meaning) ||
            earlier!=null && !PassageSafety.AllowsSupplement(book,scene,state,memory!.Cue)) return null;
        return new(cue,sense,meaning,earlier);
    }
}

public sealed record SelectiveAttention(string Sense,string Linger,string Redirect)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Conceal { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? PersonId { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? BlockedBy { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AttentionMemory? Memory { get; init; }

    internal IEnumerable<string> Paths => Conceal==null ? ["linger","redirect"] : ["linger","redirect","conceal"];
    internal string? Response(string? path) => path switch
    {
        "linger"=>Linger,"redirect"=>Redirect,"conceal"=>Conceal,_=>null
    };

    internal static bool Supported(Scene scene,string sense) =>
        !string.IsNullOrWhiteSpace(sense) && sense.Length<=40 && !sense.Any(char.IsControl) &&
        (sense is "sight" or "hearing" or "touch" or "smell" or "taste" ||
            scene.World?.Senses?.Contains(sense,StringComparer.OrdinalIgnoreCase)==true);

    internal bool Valid(BookEdition book,Scene scene,InteriorMoment moment) =>
        Supported(scene,Sense) &&
        (PersonId==null || PersonId!=scene.ViewpointId && scene.People.Any(p=>p.Id==PersonId)) &&
        (BlockedBy==null || EnvironmentCondition.KnownKind(BlockedBy)) &&
        PrivatePurpose.Line(moment.Cue,200) && moment.EarlierSceneId==null &&
        Paths.All(path=>PrivatePurpose.Line(Response(path),600)) &&
        Paths.Select(Response).Distinct(StringComparer.OrdinalIgnoreCase).Count()==Paths.Count() &&
        (Memory==null || Memory.Valid(book,scene) && !Memory.Changed.Equals(moment.Thought,StringComparison.OrdinalIgnoreCase));

    internal AttentionImpression? Current(BookEdition book,Scene scene,Reading state,InteriorMoment moment)
    {
        if (BlockedBy!=null && WorldRules.Active(state,BlockedBy) ||
            PersonId!=null && (!CharacterReality.ActorPresent(scene,state,PersonId) ||
                CharacterReality.Masked(scene,state,PersonId) || !Attention.NoticesCue(scene.At(state),state,PersonId,Sense)))
            return null;
        return AttentionImpression.Read(book,scene,state,Sense,moment.Cue,moment.Thought,Memory);
    }
}

public sealed record AttentionCondition(string Path,bool? Recalled=null)
{
    internal bool Matches(InteriorReceipt receipt) => receipt.AttentionPath==Path &&
        (Recalled==null || Recalled==(receipt.EarlierRevision!=null));
}

public sealed partial class StoryAction
{
    [JsonIgnore] internal string? AttentionPath { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AttentionCondition? AfterAttention { get; init; }
}
