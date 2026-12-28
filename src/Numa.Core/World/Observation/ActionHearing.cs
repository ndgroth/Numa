using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial class StoryAction
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ActionHearing? Hearing { get; init; }
}

public sealed record ActionListener(string PersonId,string Evidence)
{
    public string? Fragment { get; init; }
    public string? ListenAfter { get; init; }
}

public sealed record ActionLine(string SpeakerId,string Quote,ActionListener Listener)
{
    public string? Delivery { get; init; }
    public string? Language { get; init; }
    public string? Topic { get; init; }
    public IReadOnlyList<ActionListener> Overhearers { get; init; }=[];

    [JsonIgnore] public string Words => Quote[1..^1].Trim();
    internal IEnumerable<ActionListener> Audience => Overhearers.Prepend(Listener);
}

// Each utterance has its own audience. The independent physical observation
// is never inferred from the label, the speaker, or the words in quotation marks.
public sealed record ActionHearing(IReadOnlyList<ActionLine> Lines)
{
    public string? Sight { get; init; }

    public List<SpokenSpan> Bind(string outcome) => Lines.Select(line=>
        new SpokenSpan(outcome.IndexOf(line.Quote,StringComparison.Ordinal),line.Quote.Length,line.SpeakerId)
            { Delivery=line.Delivery }).OrderBy(s=>s.Start).ToList();

    public string? Problem(string viewpoint,string action,string? passage,string outcome,
        IReadOnlyList<SpeakerCandidate> cast,CharacterRealityRules? reality)
    {
        static bool Text(string? text,int max=240) => !string.IsNullOrWhiteSpace(text) && text.Trim()==text &&
            text.Length<=max && !text.Any(char.IsControl) && text.Any(char.IsLetterOrDigit);
        bool Present(string? id) => id!=null && cast.Any(c=>c.Id==id);
        if (Lines is not { Count:<=8 } || viewpoint=="source-narrator" || !Present(viewpoint) ||
            string.IsNullOrEmpty(outcome) || string.IsNullOrEmpty(passage))
            return "Choose a visible action or up to eight spoken lines on an ordinary character decision.";
        var quotes=SpeechAttribution.QuotationRanges(outcome).ToArray();
        if (Lines.Count==0 && (Sight==null || quotes.Length>0))
            return "A silent action needs a visible gesture and an outcome without dialogue.";
        if (Sight is {} sight)
        {
            int position=outcome.IndexOf(sight,StringComparison.Ordinal);
            if (!Text(sight) || position<0 || position!=outcome.LastIndexOf(sight,StringComparison.Ordinal) ||
                quotes.Any(q=>q.Start.Value<position+sight.Length && q.End.Value>position))
                return "Quote one visible action from outside the spoken lines in this outcome.";
        }
        var attributed=SpeechAttribution.FindAttributed(outcome,cast);
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Lines)
        {
            if (line==null || !Present(line.SpeakerId) || !Text(line.Quote,602) ||
                !SpeechAttribution.IsQuotedLine(line.Quote) || !Text(line.Words,600) || !seen.Add(line.Words) ||
                line.Delivery is not (null or "whisper" or "shout") || line.Language!=null && !Text(line.Language,80) ||
                line.Topic!=null && !Text(line.Topic,80) || line.Overhearers is not { Count:<=8 })
                return "Supply distinct spoken lines, known speakers and supported deliveries.";
            int offset=outcome.IndexOf(line.Quote,StringComparison.Ordinal);
            if (offset<0 || offset!=outcome.LastIndexOf(line.Quote,StringComparison.Ordinal) ||
                !quotes.Any(q=>q.Start.Value==offset && q.End.Value==offset+line.Quote.Length) ||
                attributed.Any(s=>s.Start==offset && s.CharacterId!=line.SpeakerId))
                return "Match the complete quotation and its attributed speaker in this outcome.";
            var people=new HashSet<string>(StringComparer.Ordinal) { line.SpeakerId };
            foreach (var listener in line.Audience)
            {
                if (listener==null || !Present(listener.PersonId) || !people.Add(listener.PersonId) ||
                    !Text(listener.Evidence) || listener.Evidence.Length<3 ||
                    !passage.Contains(listener.Evidence,StringComparison.Ordinal) &&
                    !outcome.Contains(listener.Evidence,StringComparison.Ordinal) ||
                    listener.Fragment is {} excerpt && !Attention.ValidFragment(new(line.Words,excerpt)))
                    return "Cite a local reason for each distinct listener. Any fragment must be a shorter excerpt of the line.";
                if (listener.ListenAfter is {} key && (listener==line.Listener ||
                    reality?.Impressions.Any(i=>i.ObserverId==listener.PersonId && i.Key==key && i.Kind=="clue" &&
                        (i.CarryFrom!=null || i.ActionId!=null && i.ActionId!=action))!=true))
                    return "Deliberate listening needs an earlier clue belonging to this observer.";
            }
            if (!people.Contains(viewpoint))
                return "The current viewpoint must speak or receive every line printed in the outcome.";
        }
        return null;
    }

    internal static void Validate(BookEdition book,Scene scene,StoryAction action)
    {
        if (action.Hearing is not {} hearing) return;
        if (book.FormatVersion<BookEdition.PerceptionFormat || action.Audible!=(hearing.Lines is {Count:>0}) ||
            action.WitnessSummary!=hearing.Sight || action.Account!=null || action.Timing!=null ||
            action.Participation!=null || action.Inspection!=null || action.Discretion!=null || action.Message!=null ||
            action.Quiet || action.IsIncidental || ReadingControls.Utility(action) || scene.Interventions.Count!=0 ||
            action.To is {} to && book.FindScene(to)?.ViewpointId!=scene.ViewpointId)
            throw new BookValidationException($"'{action.Id}' requires a visible act or a spoken outcome in format {BookEdition.PerceptionFormat}.");
        var cast=DialogueCast.Candidates(book,scene,DialogueCast.For(book,scene));
        if (hearing.Problem(scene.ViewpointId,action.Id,scene.Passage,action.Passage,cast,scene.World?.Reality) is {} problem)
            throw new BookValidationException($"'{action.Id}' {problem}");
        if (!action.Speech.SequenceEqual(hearing.Bind(action.Passage)) ||
            hearing.Lines.Any(line=>line.Language!=null && !scene.CanEverSpeak(line.SpeakerId,line.Language)))
            throw new BookValidationException($"'{action.Id}' needs matching speakers, speech ranges, deliveries and languages.");
    }

    private static bool Listening(Reading state,ActionListener listener) =>
        listener.ListenAfter is not {} key || CharacterReality.Meets(state,listener.PersonId,new(key,"observed"));

    // Motives concern the acting viewpoint. A second speaker's words in
    // the same outcome do not reveal the viewpoint's purpose.
    public bool CanSupport(string viewpoint,MotiveCue cue) =>
        Sight?.Contains(cue.Evidence,StringComparison.Ordinal)==true ||
        Lines.Any(line=>line.SpeakerId==viewpoint && line.Words.Contains(cue.Evidence,StringComparison.Ordinal) &&
            line.Audience.Any(person=>person.PersonId==cue.ObserverId));

    internal static bool Received(Reading state,Scene scene,string action,string observer,string evidence,
        string? sense=null,string? speaker=null) =>
        state.CharacterMemories.AsEnumerable().Reverse().TakeWhile(m=>m.Revision==state.Revision)
            .Any(m=>m.SceneId==scene.Id && m.TriggerActionId==action && m.CharacterId==observer &&
                (speaker==null || m.SubjectId==speaker) && m.Item.Contains(evidence,StringComparison.Ordinal) &&
                (m.Kind=="witnessed-action" && sense is null or "sight" ||
                 m.Kind is "heard-from" or "overheard-speech" && sense is null or "hearing"));

    // The full outcome is printed. A line from someone else cannot be
    // offered if this viewpoint could receive only a fragment.
    internal bool Eligible(Scene scene,Reading state)
    {
        var viewer=scene.ViewpointId;
        foreach (var line in Lines)
        {
            string speaker=line.SpeakerId;
            string? language=line.Language ?? CharacterDialogue.DefaultLanguage(scene,speaker);
            if (!CharacterReality.ActorPresent(scene,state,speaker) ||
                !CharacterReality.ActorPresent(scene,state,line.Listener.PersonId) ||
                !CharacterDialogue.Speaks(scene,speaker,language)) return false;
            if (speaker==viewer) continue;
            var listener=line.Audience.First(l=>l.PersonId==viewer);
            if (!Listening(state,listener) || !CharacterDialogue.Understands(scene,viewer,language) ||
                !Attention.SoundReaches(scene,state,speaker,viewer,line.Delivery,listener.ListenAfter!=null,strict:true)) return false;
        }
        return true;
    }

    private IEnumerable<ActionLine> Ordered(StoryAction action) =>
        Lines.OrderBy(l=>action.Passage.IndexOf(l.Quote,StringComparison.Ordinal));

    // The attribution in a sentence of narration is not itself visible to
    // someone who knows the actor under another name. Never rewrite a quote.
    internal static bool SafeSight(Scene scene,Reading state,string observer,string text)
    {
        if (state.ExperienceHistory.Count==0) return true;
        string? normalized=null;
        foreach (var actor in scene.Canonical.People.Select(p=>p.Id).Append(scene.ViewpointId))
        {
            if (actor==observer || CharacterReality.Identity(state,observer,actor) is not { State:not "recognized" } mask)
                continue;
            var profile=scene.CastProfiles?.GetValueOrDefault(actor);
            var person=scene.Canonical.People.FirstOrDefault(p=>p.Id==actor);
            var local=actor==scene.ViewpointId ? scene.ViewpointName : person?.Name;
            foreach (var name in (profile?.Aliases ?? []).Concat(person?.Aliases ?? []).Append(profile?.Name).Append(local).OfType<string>())
                if (!string.IsNullOrWhiteSpace(name) && !name.Equals(mask.Detail,StringComparison.OrdinalIgnoreCase) &&
                    (normalized ??= " "+StoryEngine.MatchText(text)+" ").Contains(" "+StoryEngine.MatchText(name)+" ",StringComparison.Ordinal))
                    return false;
        }
        return true;
    }

    internal void Witness(Scene scene,Reading state,StoryAction action,int revision,List<CharacterMemory> memories)
    {
        string? KnownAs(string observer,string subject) => CharacterDialogue.MemoryName(scene,state,observer,subject,
            subject==scene.ViewpointId ? scene.People.Find(p=>p.Id==observer)?.SubjectName ?? scene.ViewpointName :
                scene.Canonical.People.Find(p=>p.Id==subject)?.Name);
        if (Sight is {} sight)
            foreach (var person in scene.People)
                if (person.Id!=scene.ViewpointId && CharacterReality.ActorPresent(scene,state,person.Id) &&
                    Attention.Sees(scene,scene.ViewpointId,person.Id) &&
                    SafeSight(scene,state,person.Id,sight))
                    memories.Add(new(person.Id,scene.ViewpointId,"witnessed-action",sight,scene.Id,revision,
                        KnownAs(person.Id,scene.ViewpointId)) { TriggerActionId=action.Id });
        foreach (var line in Ordered(action))
        {
            var speaker=line.SpeakerId;
            var to=line.Listener.PersonId;
            var language=line.Language ?? CharacterDialogue.DefaultLanguage(scene,speaker);
            var words=line.Words;
            memories.Add(new(speaker,to,"said-to",words,scene.Id,revision,KnownAs(speaker,to))
                { Language=language,TriggerActionId=action.Id });
            foreach (var listener in line.Audience)
            {
                var id=listener.PersonId;
                if (!CharacterReality.ActorPresent(scene,state,id) || !Listening(state,listener)) continue;
                var name=KnownAs(id,speaker);
                int start=memories.Count;
                bool directed=id==to;
                if (!Attention.Full(scene,state,speaker,id,language,words,line.Delivery,name,revision,memories,
                    namedListener:directed || listener.ListenAfter!=null,listener:listener))
                {
                    if (memories.Count>start) memories[^1]=memories[^1] with { TriggerActionId=action.Id };
                    continue;
                }
                bool understood=CharacterDialogue.Understands(scene,id,language);
                var kind=!understood ? "unfamiliar-speech" : directed ? "heard-from" : "overheard-speech";
                memories.Add(new(id,speaker,kind,understood ? words : "",scene.Id,revision,name)
                    { Language=language,TriggerActionId=action.Id });
            }
        }
    }

    internal Reading RecordReports(BookEdition book,Scene scene,Reading result,StoryAction action)
    {
        foreach (var line in Ordered(action))
        {
            if (line.Topic is not {} topic) continue;
            var heard=result.CharacterMemories.AsEnumerable().Reverse().TakeWhile(m=>m.Revision==result.Revision)
                .Where(m=>m.TriggerActionId==action.Id && m.SceneId==scene.Id && m.SubjectId==line.SpeakerId &&
                    m.Kind is "heard-from" or "overheard-speech" && m.Item==line.Words)
                .Select(m=>m.CharacterId).ToList();
            if (heard.Count==0) continue;
            result=CharacterAccounts.Record(result,scene,new(line.SpeakerId,topic,line.Words,"reported")
                { HeardBy=heard,Language=line.Language },book.FormatVersion,recipient:line.Listener.PersonId,
                receivedDelivery:line.Delivery);
            var claims=new List<SocialChange>();
            foreach (var actor in heard)
                EvidenceHistory.RecordClaim(scene,result,claims,line.SpeakerId,actor,topic,line.Words,
                    witness:actor!=line.Listener.PersonId,cover:false);
            if (claims.Count!=0) result=result with { SocialHistory=[..result.SocialHistory,..claims] };
        }
        return result;
    }
}
