using System.Text.Json.Serialization;

namespace Numa.Core;

// Public replies are bound to an exact local cue and one addressee. The
// private editorial appraisal is deliberately absent from the package.
public sealed record ExchangeRule(string TargetId,string Cue,string Act,string Topic,string Reply,string Second,
    string? Gesture,string Insist,string Apology,string Withdraw,string Explain,string PublicReply)
{
    public string? Expression { get; init; }
    public string Decision { get; init; }="decline";
    public bool AllowWording { get; init; }
    public int TrustCost { get; init; }=1;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ConfrontationPlan? FollowThrough { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SpeechJudgment? Appraisal { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DiscreetAddress? Address { get; init; }
    [JsonIgnore] internal string? TrialMood { get; init; }
    [JsonIgnore] internal bool TrialCompany { get; init; }

    // A cited, unpublished proposal can be tried on an immutable visit.
    // The test uses the same delivery, response and recall paths as a reader.
    public Reading? Rehearse(BookEdition book,Reading state,string request,bool reported,string? mood=null,bool company=false)
    {
        if (state.BookId!=book.Id || state.Edition!=book.Edition || state.Turns.Count!=state.Revision ||
            state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            book.FindScene(state.SceneId) is not {} scene || !Valid(scene) ||
            !SceneContinuity.Passage(scene,state).Contains(Cue,StringComparison.Ordinal) ||
            mood is not (null or "angry" or "amused") || Appraisal?.ValidLines()==false ||
            Appraisal?.Capability?.Valid(book,scene)==false ||
            Address?.Valid(book,scene,this)==false) return null;
        try
        {
            var spoken=CharacterDialogue.SpeakCore(book,state,TargetId,request,null,null,false,reported,
                this with {TrialMood=mood,TrialCompany=company});
            return spoken.State.SceneId==state.SceneId && SocialDynamics.Transcript(spoken.State) is
                {Exchange.Rule:1} reply && reply.ActorId==TargetId ? spoken.State : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    public static bool KnownAct(string? act)=>act is "demand" or "request" or "proposition" or "threat" or
        "insult" or "confession" or "bargain" or "provocation";

    public bool Valid(Scene scene)
    {
        static bool Line(string? line)=>line is {Length:>=3 and <=180} && line.Trim()==line &&
            !line.Any(char.IsControl) && CommunicationProfile.ValidSignal(line) &&
            !SpeechAttribution.QuotationRanges(line).Any();
        return scene is {Ending:false,ReplyReturn:null,Interventions.Count:0} && scene.ViewpointId!="source-narrator" &&
            scene.People.Any(p=>p.Id==TargetId && p.Id!=scene.ViewpointId && p.CanConverse) &&
            KnownAct(Act) && Topic is "general" or "intimacy" or "expression" &&
            (Topic=="expression" ? Line(Expression) && StoryEngine.NormalizeWords(Expression).Length>=2 : Expression==null) &&
            Decision is "decline" or "challenge" or "defer" or "clarify" or "acknowledge" &&
            (Topic!="intimacy" || Decision=="decline") && TrustCost is >=0 and <=2 &&
            PrivatePurpose.Line(Cue,240) && scene.Passage.Contains(Cue,StringComparison.Ordinal) &&
            new[]{Reply,Second,Insist,Apology,Withdraw,Explain,PublicReply}.All(Line) &&
            (Gesture==null || Line(Gesture)) && Reply!=Second && Insist!=Apology && Insist!=Withdraw;
    }

    internal static void Validate(BookEdition book)
    {
        foreach (var scene in book.Scenes)
        {
            if (scene.Exchanges is {} rules && (book.FormatVersion<BookEdition.ExchangeFormat ||
                rules.Count is <1 or >16 || rules.Any(r=>r==null || !r.Valid(scene) ||
                    r.Appraisal?.Valid(book,scene,r)==false || r.Address?.Valid(book,scene,r)==false ||
                    rules.Any(other=>other?.TargetId==r.TargetId && other.Address!=null &&
                        !other.Address.Protects(r))) ||
                rules.DistinctBy(r=>(r.TargetId,r.Act,r.Topic,StoryEngine.NormalizeWords(r.Expression))).Count()!=rules.Count ||
                rules.Where(r=>r.Expression!=null).GroupBy(r=>(r.TargetId,Text:StoryEngine.NormalizeWords(r.Expression)))
                    .Any(g=>g.Count()>1)))
                throw new BookValidationException($"'{scene.Id}' needs distinct, cited exchanges for actual conversation partners.");
            if (scene.Exchanges!=null)
                foreach (var (i,rule) in scene.Exchanges.Index())
                    if (rule.FollowThrough is {} plan && !plan.Valid(book,scene,rule,i+1))
                        throw new BookValidationException($"'{scene.Id}' needs a cited destination, reachable choices and an actual later contact.");
            foreach (var action in scene.Actions)
            {
                if (action.CapabilityRule is int position && (position<1 || scene.Exchanges==null ||
                    position>scene.Exchanges.Count || scene.Exchanges[position-1].Appraisal?.Capability==null ||
                    action.Participation!=null || action.ParticipationRequires!=null || action.Expansion!=null ||
                    action.Speech.Count>0 || action.Hearing!=null || ReadingControls.Utility(action)))
                    throw new BookValidationException($"'{action.Id}' needs a specific physical requirement separate from speech or agreement.");
                if (action.ExchangeRequires is not {} required) continue;
                if (book.FormatVersion<BookEdition.ExchangeFormat || string.IsNullOrEmpty(required.SceneId) ||
                    !book.ScenesById.TryGetValue(required.SceneId,out var prior) ||
                    prior.ViewpointId!=scene.ViewpointId || prior.HistoryScope!=scene.HistoryScope ||
                    (required.Stage is "go" or "resist" ? prior.Chapter>scene.Chapter : prior.Chapter>=scene.Chapter) ||
                    prior.Exchanges==null ||
                    required.Rule<1 || required.Rule>prior.Exchanges.Count ||
                    required.Stage is not ("unresolved" or "insist" or "apology" or "withdraw" or "explain" or "heard" or "go" or "resist" or "summoned") ||
                    required.Stage is "go" or "resist" or "summoned" &&
                        !required.MatchesPlan(prior.Exchanges[required.Rule-1].FollowThrough,scene,action) ||
                    action.Participation!=null || action.ParticipationRequires!=null || action.Expansion!=null ||
                    ReadingControls.Utility(action) || scene.Interventions.Count!=0 || action.IsIncidental)
                    throw new BookValidationException($"'{action.Id}' needs an earlier exchange and a separate ordinary decision.");
            }
        }
        if (book.Rules.Any(r=>r.Action.ExchangeRequires!=null || r.Action.CapabilityRule!=null))
            throw new BookValidationException("Only local decisions may require an earlier exchange.");
    }

    internal static bool CapabilityAllows(BookEdition book,Scene scene,Reading state,StoryAction action)
    {
        if (action.CapabilityRule is not int position) return true;
        var rule=scene.Exchanges![position-1];
        return rule.Appraisal!.Capability!.Evaluate(book,scene,state,rule.TargetId) is {Assessed:true,Blocked:false};
    }

    internal static bool Eligible(BookEdition book,Scene scene,Reading state,StoryAction action)
    {
        if (!CapabilityAllows(book,scene,state,action)) return false;
        if (action.ExchangeRequires is not {} condition) return true;
        if (condition.Cause(book,scene,state,state.Revision) is not int cause) return false;
        if (condition.Stage is not ("go" or "summoned")) return true;
        var source=book.ScenesById[condition.SceneId].Exchanges![condition.Rule-1];
        var plan=source.FollowThrough!;
        if (plan.Steps!=null)
            return plan.RouteEligible(book,scene,state,source.TargetId,condition,action.Id,cause);
        return condition.Stage!="go" || plan.CanStart(book,scene,state,source.TargetId);
    }
}

public sealed record ExchangeCondition(string SceneId,int Rule,string Stage)
{
    internal bool MatchesPlan(ConfrontationPlan? plan,Scene scene,StoryAction action)=>plan!=null && Stage switch
    {
        "go"=>scene.Id==SceneId && action.Id==plan.RouteActionId ||
            plan.Steps?.Any(s=>s?.SceneId==scene.Id && s.RouteActionId==action.Id)==true,
        "resist"=>scene.Id==SceneId && action.Id==plan.ResistActionId ||
            plan.Steps?.Any(s=>s?.SceneId==scene.Id && s.ResistActionId==action.Id)==true,
        "summoned"=>action.Id==plan.AnswerActionId && scene.Id==plan.SummonSceneId,
        _=>false
    };

    internal int? Cause(BookEdition book,Scene scene,Reading state,int through)
    {
        if (state.Branch!=null || ReadingWorld.Position(state)>=0 || state.Turns.Count!=state.Revision ||
            book.FindScene(SceneId) is not {Exchanges:{} rules} origin || Rule<1 || Rule>rules.Count ||
            scene.ViewpointId!=origin.ViewpointId || scene.HistoryScope!=origin.HistoryScope) return null;
        var actor=rules[Rule-1].TargetId;
        if (Stage is "go" or "resist" or "summoned") return ConfrontationPlan.Cause(book,scene,state,this,through);
        foreach (var change in state.SocialHistory.TakeLast(4096).Reverse())
        {
            if (change.Revision>through || change.SceneId!=SceneId || change.ActorId!=actor ||
                change.SubjectId!=scene.ViewpointId || change.Exchange is not { } episode || episode.Rule!=Rule ||
                !episode.Verified(book,state,change)) continue;
            return Stage=="heard" || Stage==episode.Stage || Stage=="unresolved" &&
                episode.Stage is "opening" or "insist" or "explain" ? change.Revision : null;
        }
        return null;
    }
}

public sealed record ExchangeReceipt(string Act,string Topic,string Decision,string Stage,int Rule,int Opening,int? Previous)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Pursuit { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Intention { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Tactic { get; init; }

    internal static bool Received(Reading state,SocialChange change)
    {
        if (change.Revision<1 || change.Revision>state.Revision || change.Revision>state.Turns.Count ||
            change.Detail is not {} text || change.Speech is not [var span] || span.CharacterId!=change.ActorId ||
            span.Start<0 || span.Length<3 || span.Start>text.Length-span.Length ||
            text[span.Start]!='“' || text[span.Start+span.Length-1]!='”') return false;
        var turn=state.Turns[change.Revision-1];
        if (turn.Revision!=change.Revision || turn.SceneId!=change.SceneId || turn.Minute!=change.Minute ||
            change.Minute>state.Minute || turn.Participation!=null) return false;
        var words=text.Substring(span.Start+1,span.Length-2);
        return Delivered(state,change,change.ActorId,change.SubjectId,words,false);
    }

    internal static bool DirectDelivery(IReadOnlyList<CharacterMemory> memories, int revision, string scene,
        int minute, string from, string to, string words)
    {
        // Unlike a quoted or reported account, an initiative needs the
        // complete direct line in both memories, in the same language.
        var sent = new HashSet<string?>(StringComparer.Ordinal);
        var heard = new HashSet<string?>(StringComparer.Ordinal);
        foreach (var m in memories.TakeLast(4096))
        {
            if (m.Revision != revision || m.SceneId != scene || m.Item != words || m.Confidential ||
                m.ReportedSpeech || m.ReportedBy != null || m.ReceivedAt > minute || m.ObservedAt > minute ||
                Attention.Partial(m)) continue;
            if (m.Kind == "said-to" && m.CharacterId == from && m.SubjectId == to) sent.Add(m.Language);
            if (m.Kind == "heard-from" && m.CharacterId == to && m.SubjectId == from) heard.Add(m.Language);
        }
        return sent.Overlaps(heard);
    }

    private static bool Delivered(Reading state,SocialChange change,string from,string to,string words,bool reported)
    {
        bool said=false,heard=false;
        foreach (var m in state.CharacterMemories.TakeLast(4096).Reverse())
        {
            if (m.Revision!=change.Revision || m.SceneId!=change.SceneId || m.Item!=words ||
                m.ReportedSpeech!=reported || m.ReportedBy!=null || m.ObservedAt>change.Minute) continue;
            if (m.Kind=="said-to" && m.CharacterId==from && m.SubjectId==to) said=true;
            if (m.Kind=="heard-from" && m.CharacterId==to && m.SubjectId==from) heard=true;
            if (said && heard) return true;
        }
        return false;
    }

    internal bool Verified(BookEdition book,Reading state,SocialChange change)
    {
        if (change.Revision<1 || change.Revision>state.Revision || change.Revision>state.Turns.Count ||
            Opening<1 || Opening>change.Revision || change.Minute>state.Minute || change.Kind!="exchange" ||
            change.Exchange!=this || !change.DeliberateReply || change.Response!=Decision ||
            book.FindScene(change.SceneId) is not {} scene || scene.ViewpointId!=change.SubjectId ||
            !scene.People.Any(p=>p.Id==change.ActorId && p.CanConverse) || !Received(state,change)) return false;
        var turn=state.Turns[change.Revision-1];
        if (turn.FromSceneId!=change.SceneId || change.Key!="interaction/"+turn.ActionId) return false;
        var words=turn.Passage;
        if (!turn.ReportedSpeech)
        {
            if (turn.Speech is not [var line] || line.CharacterId!=scene.ViewpointId ||
                line.Start!=0 || line.Length!=words.Length || words.Length<3) return false;
            words=words[1..^1];
        }
        if (!Delivered(state,change,scene.ViewpointId,change.ActorId,words,turn.ReportedSpeech)) return false;
        if (Previous is not int earlier) return Opening==change.Revision;
        return Stage!="opening" && earlier>=Opening && earlier<change.Revision && change.Revision-earlier<=16 &&
            state.SocialHistory.TakeLast(4096).Any(p=>p.Revision==earlier && p.ActorId==change.ActorId &&
                p.SubjectId==change.SubjectId && p.SceneId==change.SceneId && p.Exchange is {} receipt &&
                receipt.Rule==Rule && receipt.Opening==Opening && receipt.Topic==Topic && Received(state,p));
    }
}

public sealed partial class Scene
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExchangeRule>? Exchanges { get; init; }
}

public sealed partial class StoryAction
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ExchangeCondition? ExchangeRequires { get; init; }
}
