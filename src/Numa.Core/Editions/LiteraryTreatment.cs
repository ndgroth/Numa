using System.Text.Json.Serialization;

namespace Numa.Core;

// This optional paragraph is a reading presentation. It never writes
// another character's knowledge or changes what happened.
public sealed record LiteraryTreatment(string Kind,int Level,string Cue,string Paragraph)
{
    public int MaximumWords { get; init; } = 90;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool AllowRephrasing { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Preserve { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public StoryTrigger? Earlier { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? AfterAction { get; init; }
    public static IReadOnlyDictionary<string,string> Kinds { get; }=new Dictionary<string,string>
    {
        ["psychology"]="Psychological depth",["emotion"]="Emotional intensity",["affection"]="Romantic attachment",
        ["intimacy"]="Adult intimacy",["physical"]="Physical description",["material"]="Clothing and materials",
        ["sensory"]="Sensory detail",["association"]="Personal associations",["reflection"]="Internal monologue",
        ["dialogue"]="Conversation",["pace"]="Anticipation",["aftermath"]="Aftermath",["memory"]="Memory",
        ["atmosphere"]="Atmosphere",["symbolism"]="Symbolism"
    }.AsReadOnly();

    public static int? Insertion(string text,string cue)
    {
        if (cue is not {Length:>=6 and <=240} || cue!=cue.Trim() || !cue.Any(char.IsLetter) ||
            cue.Any(c=>char.IsControl(c) || c is '\u2028' or '\u2029')) return null;
        int at=text.IndexOf(cue,StringComparison.Ordinal);
        if (at<0 || at!=text.LastIndexOf(cue,StringComparison.Ordinal)) return null;
        int end=text.IndexOf("\n\n",at+cue.Length,StringComparison.Ordinal);
        if (end<0) end=text.Length;
        return SpeechAttribution.QuotationRanges(text).Any(q=>q.Start.Value<end && end<q.End.Value) ? null : end;
    }

    public bool Fits(string? text) => text is {Length:>=12 and <=1200} && text==text.Trim() &&
        text.Count(char.IsLetter)>=6 && !text.Any(c=>char.IsControl(c) || c is '<' or '>' or '\u2028' or '\u2029') &&
        text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Length<=MaximumWords &&
        !text.Contains(Cue,StringComparison.Ordinal) &&
        (Preserve==null || Preserve is {Length:>=2 and <=120} && Preserve.Any(char.IsLetter) &&
            text.Contains(Preserve,StringComparison.Ordinal)) && !SpeechAttribution.QuotationRanges(text).Any();

    public bool Valid(string passage) => !string.IsNullOrWhiteSpace(Kind) && Kinds.ContainsKey(Kind) &&
        Level is >=1 and <=3 && MaximumWords is >=10 and <=180 && Insertion(passage,Cue)!=null &&
        Fits(Paragraph) && !passage.Contains(Paragraph,StringComparison.Ordinal) &&
        (!AllowRephrasing || Kind is not ("intimacy" or "association" or "dialogue"));

    internal static void Validate(BookEdition book)
    {
        book.HasTreatments=false;
        int count=0;
        foreach (var scene in book.Scenes)
        {
            if (scene.Treatments is not {} options) continue;
            count+=options.Count;
            if (book.FormatVersion<BookEdition.TreatmentFormat || count>4096 || options.Count is <1 or >12 ||
                scene.Interventions.Count!=0 || scene.ReplyReturn!=null || scene.Ending || scene.Arrivals.Count!=0 ||
                scene.HistoryScope!=null || scene.ViewpointId=="source-narrator" || PovChoices.IsPicker(book,scene) ||
                scene.Direction?.Techniques.GetValueOrDefault("detail")=="authored only" ||
                options.Any(t=>t==null || !(t.AfterAction!=null ? t.ValidOutcome(scene) : t.Valid(scene.Passage)) ||
                    t.Kind=="intimacy" && scene.Expansion==null ||
                    t.Earlier is {} trigger && !NarrativeReturn.Precedes(book.ScenesById,scene,trigger)) ||
                options.DistinctBy(t=>(t.Kind,t.Level)).Count()!=options.Count ||
                options.DistinctBy(t=>t.Paragraph).Count()!=options.Count)
                throw new BookValidationException($"Review the viewpoint, earlier choice, evidence and optional paragraphs for {scene.Id}.");
            book.HasTreatments=true;
        }
    }

    public bool Available(BookEdition book,Scene scene,Reading state)
    {
        if (AfterAction!=null || book.Id!=state.BookId || book.Edition!=state.Edition || state.SceneId!=scene.Id ||
            state.Branch!=null || ReadingWorld.Position(state)>=0 || state.Turns.Count!=state.Revision ||
            !ReferenceEquals(book.FindScene(scene.Id),scene.Canonical) || scene.Treatments?.Contains(this)!=true ||
            SceneContinuity.Passage(scene,state)!=scene.Passage || CharacterReality.Interrupted(state) ||
            state.Turns.LastOrDefault()?.FromSceneId==scene.Id) return false;
        return (Earlier==null || NarrativeReturn.Witnessed(book,scene,state,Earlier,null)) &&
            (Kind!="intimacy" || ExpansionRules.ForScene(book,scene,state)!=null) &&
            PassageSafety.AllowsSupplement(book,scene,state,Paragraph);
    }

    public bool ValidOutcome(Scene origin) =>
        !AllowRephrasing && Earlier==null && Kind!="intimacy" && AfterAction is {Length:>0} &&
        origin is {Ending:false,Interventions.Count:0,ReplyReturn:null,HistoryScope:null} &&
        origin.Direction?.Techniques.GetValueOrDefault("detail")!="authored only" &&
        origin.Actions.FirstOrDefault(a=>a.Id==AfterAction) is {Participation:null,ParticipationRequires:null,
            Discretion:null,Inspection:null,Timing:null} action && !action.IsIncidental &&
        !ReadingControls.Utility(action) && Valid(action.Passage);

    // Used by Studio on a real restored turn. The personal reader also
    // requires an edition-bound option and an intact saved presentation.
    public bool CanFollow(BookEdition book,Scene origin,Reading state) =>
        state.Id!=Guid.Empty && book.Id==state.BookId && book.Edition==state.Edition && state.Branch==null &&
        ReadingWorld.Position(state)<0 && state.Turns.Count==state.Revision &&
        state.Turns.LastOrDefault() is {} turn && turn.Revision==state.Revision && turn.Minute==state.Minute &&
        turn.ActionId==AfterAction && turn.FromSceneId==origin.Id && turn.SceneId==state.SceneId &&
        ReferenceEquals(book.FindScene(origin.Id),origin) && book.FindScene(state.SceneId) is {} next &&
        next.ViewpointId==origin.ViewpointId && next.HistoryScope==origin.HistoryScope && !ActionTiming.WasInterrupted(turn) &&
        ValidOutcome(origin) && origin.Actions.Any(a=>a.Id==AfterAction && a.Label==turn.Label && a.Passage==turn.Passage) &&
        PassageSafety.AllowsSupplement(book,origin,state,Paragraph);
}

public sealed partial class Scene
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<LiteraryTreatment>? Treatments { get; init; }
}
