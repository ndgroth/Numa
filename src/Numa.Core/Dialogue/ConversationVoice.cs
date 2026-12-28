namespace Numa.Core;

// A vocabulary for one character speaking to one other character over a
// cited period. It says nothing about either person's willingness or ability.
public sealed record ConversationVoice(string ActorId,string ViewpointId,int FirstChapter,int LastChapter,
    string SourceScene,string Cue,string Aim,string Rebuke,string Deflect,string Warning,string Gesture,
    string Recall,string Repair,string PublicName,IReadOnlyList<string> Withheld)
{
    public string? ListenerName { get; init; }
    public IReadOnlyList<string> ListenerWithheld { get; init; }=[];
    public bool PrivateReminder { get; init; }
    public int? RetentionMinutes { get; init; }

    internal bool Permits(string line)=>Withheld.Concat(ListenerWithheld).All(p=>!DiscreetAddress.Includes(line,p));

    private bool Covers(Scene scene,Scene origin)=>scene.ViewpointId==ViewpointId &&
        scene.HistoryScope==origin.HistoryScope && scene.Chapter>=FirstChapter && scene.Chapter<=LastChapter &&
        scene is {Ending:false,ReplyReturn:null} &&
        scene.People.Any(p=>p.Id==ActorId && p.CanConverse);

    public bool Valid(BookEdition book)
    {
        static bool Text(string? line)=>line is {Length:>=1 and <=180} && line.Trim()==line &&
            !line.Any(char.IsControl) && line.Any(char.IsLetterOrDigit) &&
            !SpeechAttribution.QuotationRanges(line).Any() && CommunicationProfile.ValidSignal(line);
        static bool Exclusions(IReadOnlyList<string>? terms)=>terms is {Count:<=12} &&
            terms.All(t=>Text(t) && t.Length<=120) &&
            terms.DistinctBy(StoryEngine.NormalizeWords).Count()==terms.Count;
        if (string.IsNullOrWhiteSpace(SourceScene) || book.FindScene(SourceScene) is not {} origin ||
            FirstChapter!=origin.Chapter || LastChapter<FirstChapter || LastChapter>100000 ||
            ActorId==ViewpointId || ViewpointId=="source-narrator" || !Covers(origin,origin) ||
            !ResponsePolicy.ValidAim(Aim) || RetentionMinutes is <=0 or >5256000 ||
            Cue is not {Length:>=6 and <=240} || Cue.Any(char.IsControl) || !origin.Passage.Contains(Cue,StringComparison.Ordinal) ||
            !Exclusions(Withheld) || !Exclusions(ListenerWithheld) || !Text(PublicName) || PublicName.Length>100 ||
            !Permits(PublicName) || (ListenerName==null ? ListenerWithheld.Count!=0 :
                !Text(ListenerName) || ListenerName.Length>100 || !Permits(ListenerName))) return false;
        string[] lines=[Rebuke,Deflect,Warning,Gesture,Recall,Repair];
        return lines.All(s=>Text(s) && s.Length>=3 && Permits(s)) &&
            lines.DistinctBy(StoryEngine.NormalizeWords).Count()==lines.Length &&
            (DiscreetAddress.Includes(Rebuke,PublicName) || DiscreetAddress.Includes(Deflect,PublicName));
    }

    internal static void Index(BookEdition book)
    {
        if (book.ConversationVoices is not {} voices) return;
        if (book.FormatVersion<BookEdition.DeliberationFormat || voices.Count is <1 or >2048 ||
            voices.Any(v=>v==null || !v.Valid(book)))
            throw new BookValidationException("A conversation style needs a cited listener, period and safe, distinct lines.");
        var pairs=voices.ToLookup(v=>(v.ViewpointId,v.ActorId));
        foreach (var scene in book.Scenes)
        {
            var local=new List<ConversationVoice>();
            foreach (var actor in scene.People.Where(p=>p.CanConverse))
            {
                var applicable=pairs[(scene.ViewpointId,actor.Id)].Where(v=>v.Covers(scene,book.ScenesById[v.SourceScene])).Take(2).ToArray();
                if (applicable.Length==0) continue;
                if (applicable is not [var voice] || !voice.Compatible(scene))
                    throw new BookValidationException($"'{scene.Id}' has overlapping or inconsistent forms of address.");
                local.Add(voice);
            }
            if (local.Count>16) throw new BookValidationException("A scene supports up to 16 local conversation styles.");
            scene.Voices=local.Count==0 ? null : local;
        }
    }

    private bool Compatible(Scene scene)
    {
        if (ListenerName!=null && scene.People.Any(p=>p.Id!=ActorId &&
            p.Aliases.Append(p.Name).Any(n=>StoryEngine.NormalizeWords(n)==StoryEngine.NormalizeWords(ListenerName)))) return false;
        var guard=new DiscreetAddress(PublicName,[..Withheld,..ListenerWithheld]);
        return !(scene.Exchanges ?? []).Any(r=>r.TargetId==ActorId &&
            (!guard.Protects(r) || r.Address is {} identity &&
                new[]{Rebuke,Deflect,Warning,Gesture,Recall,Repair,PublicName}.Any(s=>!identity.Permits(s))));
    }

    public Reading? Rehearse(BookEdition book,Reading state,string words,bool reported)
    {
        if (!Applicable(book,state) || string.IsNullOrWhiteSpace(words) || words.Length>600) return null;
        try
        {
            var trial=CharacterDialogue.SpeakCore(book,state,ActorId,words,null,null,false,reported,null,this).State;
            return SocialDynamics.Transcript(trial) is {Exchange:not null} reply && reply.ActorId==ActorId &&
                trial.Turns[^1].Participation==null ? trial : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    public Reading? RehearseArrival(BookEdition book,Reading state)=>
        Applicable(book,state) && state.Turns.LastOrDefault() is {} last && last.FromSceneId!=state.SceneId &&
        last.SceneId==state.SceneId
            ? SocialInteractions.RecallWhenPossible(book,book.ScenesById[state.SceneId].At(state).WithVoice(this),state)
            : null;

    private bool Applicable(BookEdition book,Reading state)=>state.BookId==book.Id && state.Edition==book.Edition &&
        state.Revision==state.Turns.Count && state.Branch==null && ReadingWorld.Position(state)<0 &&
        Valid(book) && book.FindScene(state.SceneId) is {} scene && Covers(scene,book.ScenesById[SourceScene]) &&
        Compatible(scene) && (scene.Id!=SourceScene || SceneContinuity.Passage(scene,state).Contains(Cue,StringComparison.Ordinal));
}

public sealed partial class Scene
{
    internal IReadOnlyList<ConversationVoice>? Voices { get; set; }
    internal ConversationVoice? VoiceFor(string actor)=>Voices?.FirstOrDefault(v=>v.ActorId==actor);

    internal Scene WithVoice(ConversationVoice voice)
    {
        var copy=(Scene)MemberwiseClone();
        copy.basis=Canonical;
        copy.Voices=[voice];
        return copy.ProjectNames();
    }

    private Scene ProjectNames()
    {
        if (Voices?.Any(v=>v.ListenerName!=null)!=true) return this;
        var result=(Scene)MemberwiseClone();
        result.basis=Canonical;
        result.currentPeople=People.Select(p=>!p.Masked && VoiceFor(p.Id)?.ListenerName is {} name ?
            p.UnderName(name) : p).ToList();
        return result;
    }
}

public sealed partial class ScenePerson
{
    internal ScenePerson UnderName(string name)
    {
        var result=(ScenePerson)MemberwiseClone();
        result.displayName=name;
        result.displayAliases=[];
        return result;
    }
}
