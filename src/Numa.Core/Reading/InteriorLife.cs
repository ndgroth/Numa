using System.Text.Json.Serialization;

namespace Numa.Core;

// A viewpoint can dwell on a visible detail, imagine a possibility or
// rehearse a response. The private paragraph stays out of story history,
// public observations, the actor knowledge system and model context.
public sealed record InteriorMoment(string Kind, string Cue, string Thought, string Hope, string Fear,
    string? EarlierSceneId = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Desire { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PersonalExpectation? Expectation { get; init; }

    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PrivatePurpose? Purpose { get; init; }

    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SuspectedDiscovery? Suspicion { get; init; }

    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SocialPerception? Perception { get; init; }

    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public SelectiveAttention? Attention { get; init; }

    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PersonalAdaptation? Adaptation { get; init; }

    internal bool Grounded(Scene scene)
    {
        static bool Line(string? line, int max) => line is { Length: >= 3 } && line.Length <= max &&
            line.Trim() == line && !line.Any(char.IsControl);
        return !scene.Ending && scene.Interventions.Count==0 && scene.ReplyReturn==null &&
            scene.ViewpointId!="source-narrator" &&
            Kind is "imagined" or "rehearsed" or "witnessed" or "remembered" or "weighed" or "intended" or "guarded" or "watched" or "study" or "attention" or "adaptation" &&
            (Kind=="adaptation")==(Adaptation!=null) && (Adaptation==null || EarlierSceneId==null) &&
            (Kind=="attention")==(Attention!=null) &&
            (Kind is "watched" or "study")==(Perception!=null) && Perception?.Valid(scene,this)!=false &&
            (Kind=="intended")==(Purpose!=null) && (Kind=="guarded")==(Suspicion!=null) &&
            (Suspicion==null || EarlierSceneId!=null) && Purpose?.Valid(scene,this)!=false &&
            (Kind=="weighed")==(Expectation!=null) && (Expectation==null || EarlierSceneId==null) &&
            Line(Cue,200) && scene.Passage.Contains(Cue,StringComparison.Ordinal) &&
            Line(Thought,900) && Line(Hope,240) && Line(Fear,240) && (Desire==null || Line(Desire,240)) &&
            !Hope.Equals(Fear,StringComparison.OrdinalIgnoreCase) &&
            !InteriorLife.Choices(this).Any(choice=>scene.Actions.Any(a=>a.Id==choice.Id || a.Label==choice.Label)) &&
            (Kind!="remembered" || EarlierSceneId!=null);
    }

    // Editorial preview of a standalone possibility. A recollection still
    // needs a compiled, witnessed earlier moment in this particular history.
    public bool CanConsider(BookEdition book,Scene scene,Reading state) =>
        EarlierSceneId==null && book.FindScene(scene.Id)==scene && state.BookId==book.Id &&
        state.Edition==book.Edition && state.SceneId==scene.Id && state.Turns.Count==state.Revision &&
        Adaptation?.Valid(book,scene)!=false && Grounded(scene) && Expectation?.Valid(book,scene)!=false && Attention?.Valid(book,scene,this)!=false &&
        InteriorLife.Open(book,scene,state,this);

    public AttentionImpression? PreviewAttention(BookEdition book,Scene scene,Reading state) =>
        Attention!=null && CanConsider(book,scene,state) ? Attention.Current(book,scene,state,this) : null;
}

public sealed record InteriorReceipt(string Kind, string Owner, int? EarlierRevision)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Phase { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Experiences { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int? PublicRevision { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? AttentionPath { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Stance { get; init; }
}

public sealed partial class Scene
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InteriorMoment? Interior { get; init; }
}

public sealed partial class StoryAction
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AfterInterior { get; init; }
    [JsonIgnore] public bool IsInterior { get; internal init; }
}

internal static class InteriorLife
{
    internal static IEnumerable<StoryAction> Choices(InteriorMoment moment) =>
        moment.Adaptation is {} arc ? arc.Positions.Select(p=>Choice(moment,null,p.Stance)) :
        moment.Attention is {} focus ? focus.Paths.Select(path=>Choice(moment,path)) : [Choice(moment,null)];

    private static StoryAction Choice(InteriorMoment moment,string? path,string? stance=null) => new()
    {
        Id = stance!=null ? "self-assessment."+stance : path==null ? "private-reflection" : "private-reflection."+path,
        IsInterior=true, Quiet=true, AttentionPath=path, Stance=stance,
        Label = SelfAssessment.Label(stance) ?? (path switch
        {
            "linger" => "Stay with the detail",
            "redirect" => "Turn my attention elsewhere",
            "conceal" => "Keep my interest to myself",
            _ => moment.Kind switch
            {
                "witnessed" => "Take in the detail",
                "remembered" => "Recall the earlier moment",
                "rehearsed" => "Rehearse in silence",
                "weighed" => "Weigh the earlier encounters",
                "intended" => "Set a private aim",
                "guarded" => "Consider what they noticed",
                "watched" => "Notice where they are looking",
                "study" => "Study the gesture quietly",
                _ => "Imagine what might happen"
            }
        }),
        Passage = "A moment passes in silence."
    };

    internal static void Validate(BookEdition book)
    {
        var anchors=new HashSet<(string,string)>();
        var conditions=new List<(PersonalExpectation Question,ExpectationCondition Condition,string Action)>();
        foreach (var scene in book.Scenes)
        {
            bool Local(Scene origin) => origin.ViewpointId == scene.ViewpointId &&
                origin.HistoryScope == scene.HistoryScope && origin.Chapter <= scene.Chapter;
            if (scene.Interior is { } moment)
            {
                if (book.FormatVersion < BookEdition.TreatmentFormat ||
                    moment.Adaptation is {} arc && (book.FormatVersion<BookEdition.AdaptationFormat || !arc.Valid(book,scene)) ||
                    !moment.Grounded(scene) ||
                    moment.Perception!=null && book.FormatVersion<BookEdition.PerceptionFormat ||
                    moment.Attention is {} focus && (book.FormatVersion<BookEdition.AttentionFormat ||
                        !focus.Valid(book,scene,moment)) ||
                    (moment.Purpose!=null || moment.Suspicion!=null) && book.FormatVersion<BookEdition.SubtextFormat ||
                    moment.Expectation is {} question && (book.FormatVersion<BookEdition.ExpectationFormat ||
                        !question.Valid(book,scene)) ||
                    moment.EarlierSceneId is { } key && (!book.ScenesById.TryGetValue(key,out var prior) ||
                        !Local(prior) || prior == scene || prior.Interior is not { EarlierSceneId:null } previous ||
                        !(moment.Suspicion?.Valid(scene,prior,moment)==true ||
                          moment.Kind == "remembered" && previous.Kind == "witnessed" ||
                          moment.Kind == "rehearsed" && previous.Kind == "imagined")))
                    throw new BookValidationException($"'{scene.Id}' needs a cited private moment, distinct motives and a compatible earlier experience.");
                if (moment.Expectation is {} personal)
                    foreach (var signal in personal.Signals) anchors.Add((signal.SceneId,signal.ActionId));
                if (moment.Purpose is {} purpose) anchors.Add((scene.Id,purpose.ActionId));
                if (moment.Attention?.Memory?.Earlier is {} memory) anchors.Add((memory.SceneId,memory.ActionId));
                if (moment.Adaptation is {} development)
                    foreach (var experience in development.History.Experiences)
                        anchors.Add((experience.SceneId,experience.ActionId));
            }
            foreach (var action in scene.Actions)
            {
                if (action.AfterAdaptation is {} required && (action.AfterInterior==null ||
                    !book.ScenesById.TryGetValue(action.AfterInterior,out var earlierScene) ||
                    earlierScene.Interior?.Adaptation is not {} personalArc ||
                    required.Stance==null && required.Phase==null ||
                    required.Stance!=null && personalArc.Position(required.Stance)==null ||
                    !personalArc.History.Possible(required.Phase) || action.AfterAttention!=null || action.AfterExpectation!=null))
                    throw new BookValidationException($"'{action.Id}' needs a possible experience and an offered self-assessment.");
                if (action.AfterAttention is {} selected && (action.AfterInterior==null ||
                    !book.ScenesById.TryGetValue(action.AfterInterior,out var at) ||
                    at.Interior?.Attention is not {} attention || attention.Response(selected.Path)==null ||
                    selected.Recalled!=null && attention.Memory==null || action.AfterExpectation!=null))
                    throw new BookValidationException($"'{action.Id}' needs an available response to this sensory detail.");
                if (action.AfterExpectation is {} condition)
                {
                    if (action.AfterInterior==null || !book.ScenesById.TryGetValue(action.AfterInterior,out var source) ||
                        source.Interior?.Expectation is not {} expectation || action.ParticipationRequires!=null)
                        throw new BookValidationException($"'{action.Id}' needs its own earlier expectation and an independent action.");
                    conditions.Add((expectation,condition,action.Id));
                }
                if (action.AfterInterior is {} key && (book.FormatVersion < BookEdition.TreatmentFormat ||
                    !book.ScenesById.TryGetValue(key,out var earlier) || !Local(earlier) || earlier.Interior == null ||
                    scene.Interventions.Count != 0 || ReadingControls.Utility(action) || action.Participation != null ||
                    (earlier.Interior.Purpose!=null || earlier.Interior.Suspicion!=null || earlier.Interior.Perception!=null ||
                        earlier.Interior.Attention!=null || earlier.Interior.Adaptation!=null) &&
                        (action.ParticipationRequires!=null || action.Expansion!=null)))
                    throw new BookValidationException($"'{action.Id}' needs this viewpoint's own earlier moment and a separate real choice.");
            }
        }
        if (book.Rules.Any(r=>r.Action.AfterInterior!=null || r.Action.AfterExpectation!=null ||
            r.Action.AfterAttention!=null || r.Action.AfterAdaptation!=null))
            throw new BookValidationException("A private moment can only lead to a local choice.");
        foreach (var group in conditions.GroupBy(c=>c.Question))
        {
            var possible=group.Key.Possible();
            foreach (var (_,condition,action) in group)
                if (condition.Minimum<1 || !PersonalExpectation.KnownPhase(condition.Phase) ||
                    possible.GetValueOrDefault(condition.Phase)<condition.Minimum)
                    throw new BookValidationException($"'{action}' needs a possible expectation and enough earlier encounters.");
        }
        book.PersonalSignals=anchors;
    }

    // Reconstruct the evidence at the time of this choice. Later signals
    // and interpretations cannot supply a missing earlier experience.
    internal static bool Verified(BookEdition book, Reading state, Scene viewer, Turn turn)
    {
        if (turn.Interior is not {} receipt || receipt.Owner != viewer.ViewpointId ||
            turn.Revision < 1 || turn.Revision > state.Revision || turn.Revision > state.Turns.Count ||
            turn.Minute > state.Minute || turn.SceneId != turn.FromSceneId ||
            !book.ScenesById.TryGetValue(turn.FromSceneId,out var scene) ||
            scene.HistoryScope != viewer.HistoryScope || scene.ViewpointId != viewer.ViewpointId ||
            scene.Chapter > viewer.Chapter ||
            scene.Interior is not {} moment || moment.Kind != receipt.Kind) return false;
        if ((moment.Attention!=null)!=(receipt.AttentionPath!=null) ||
            (moment.Adaptation!=null)!=(receipt.Stance!=null)) return false;
        var choice = Choice(moment,receipt.AttentionPath,receipt.Stance);
        if (turn.ActionId != choice.Id || turn.Label != choice.Label || turn.Passage != choice.Passage ||
            turn.Participation != null || turn.Speech != null ||
            (moment.Suspicion!=null)!=(receipt.PublicRevision!=null)) return false;
        if (moment.Adaptation is {} arc)
            return receipt.EarlierRevision==null && arc.Position(receipt.Stance)!=null &&
                arc.Review(book,state,turn.Revision-1,turn.Minute) is {} assessment &&
                receipt.Phase==assessment.Phase && receipt.Experiences==assessment.Evidence;
        if (moment.Expectation is {} question)
            return receipt.EarlierRevision==null && question.Review(book,state,turn.Revision-1,turn.Minute) is {} review &&
                receipt.Phase==review.Phase && receipt.Experiences==review.Evidence;
        if (receipt.Phase!=null || receipt.Experiences!=null) return false;
        if (moment.Attention is {} detail)
            return detail.Response(receipt.AttentionPath)!=null &&
                receipt.EarlierRevision==detail.Memory?.Revision(book,state,turn.Revision-1,turn.Minute);
        if (moment.EarlierSceneId == null) return receipt.EarlierRevision == null;
        return receipt.EarlierRevision is int revision && revision >= 1 && revision < turn.Revision &&
            state.Turns[revision-1] is {} earlier && earlier.Revision == revision && earlier.Minute <= turn.Minute &&
            earlier.FromSceneId == moment.EarlierSceneId && Verified(book,state,viewer,earlier) &&
            (moment.Suspicion==null || book.ScenesById[earlier.FromSceneId].Interior?.Purpose is {} aim &&
                aim.Execution(book,state,earlier,turn.Revision-1,turn.Minute)==receipt.PublicRevision);
    }

    private static int? Earlier(BookEdition book, Scene scene, Reading state, string? id)
    {
        if (id == null) return null;
        for (int i = state.Turns.Count-1; i >= Math.Max(0,state.Turns.Count-4096); i--)
        {
            var turn=state.Turns[i];
            if (turn.FromSceneId==id && turn.Revision==i+1 && Verified(book,state,scene,turn)) return i+1;
        }
        return null;
    }

    private static int? Earned(BookEdition book,Scene scene,Reading state,StoryAction action)
    {
        if (action.AfterInterior is not {} id || Earlier(book,scene,state,id) is not int revision) return null;
        var earlier=state.Turns[revision-1];
        if (book.ScenesById[id].Interior?.Purpose is {} purpose &&
            purpose.Execution(book,state,earlier,state.Revision,state.Minute)==null) return null;
        if (book.ScenesById[id].Interior?.Adaptation is {} arc &&
            (arc.Latest(book,scene,state,state.Revision)?.Revision!=revision ||
             action.AfterAdaptation?.Matches(earlier.Interior!)==false)) return null;
        return action.AfterExpectation?.Matches(earlier.Interior!)==false ||
            action.AfterAttention?.Matches(earlier.Interior!)==false ? null : revision;
    }

    internal static bool Eligible(BookEdition book, Scene scene, Reading state, StoryAction action) =>
        action.AfterInterior == null ? action.AfterExpectation==null && action.AfterAttention==null && action.AfterAdaptation==null :
            Earned(book,scene,state,action)!=null;

    internal static bool Open(BookEdition book, Scene scene, Reading state, InteriorMoment moment) =>
        state.Branch == null && ReadingWorld.Position(state) < 0 &&
        state.Turns.LastOrDefault()?.Participation is not { Kind:"agreed" or "suspended" or "resumed" or "checked-in" } &&
        state.Turns.LastOrDefault()?.Participation?.Progress == null &&
        Earlier(book,scene,state,scene.Id) == null &&
        (moment.EarlierSceneId == null || Earlier(book,scene,state,moment.EarlierSceneId) != null) &&
        (moment.Purpose==null || !state.Turns.TakeLast(4096).Any(t=>t.FromSceneId==scene.Id &&
            t.ActionId==moment.Purpose.ActionId) &&
            PassageSafety.AllowsSupplement(book,scene,state,moment.Purpose.Impression)) &&
        (moment.Suspicion==null || moment.Suspicion.Perceived(book,scene,state) &&
            PublicAction(book,scene,state,moment)!=null) &&
        SceneContinuity.Passage(scene,state).Contains(moment.Cue,StringComparison.Ordinal) &&
        (moment.Attention==null || moment.Attention.Current(book,scene,state,moment)!=null) &&
        (moment.Adaptation==null || moment.Adaptation.Available(book,scene,state)!=null) &&
        moment.Perception?.Available(book,scene,state,moment)!=false &&
        (moment.Expectation==null || moment.Expectation.Review(book,state,state.Revision,state.Minute) is {} review &&
            (review.Reflection==null || PassageSafety.AllowsSupplement(book,scene,state,review.Reflection)) &&
            review.Experiences.All(e=>PassageSafety.AllowsSupplement(book,scene,state,e.Cue+" "+e.Meaning))) &&
        PassageSafety.AllowsSupplement(book,scene,state,string.Join(" ",moment.Thought,moment.Hope,moment.Fear,moment.Desire));

    private static int? PublicAction(BookEdition book,Scene scene,Reading state,InteriorMoment moment)
    {
        if (moment.Suspicion==null || moment.EarlierSceneId is not {} id ||
            Earlier(book,scene,state,id) is not int n) return null;
        return book.ScenesById[id].Interior?.Purpose?.Execution(book,state,state.Turns[n-1],state.Revision,state.Minute);
    }

    internal static void Offer(BookEdition book, Scene scene, Reading state, List<StoryAction> choices)
    {
        if (scene.Interior is not {} moment || moment.Purpose is {} plan && !choices.Any(a=>a.Id==plan.ActionId) ||
            !Open(book,scene,state,moment)) return;
        foreach (var action in Choices(moment))
            if (!choices.Any(a=>a.Id==action.Id || a.Label==action.Label) &&
                SafeResponse(book,scene,state,moment,action)) choices.Add(action);
    }

    private static bool SafeResponse(BookEdition book,Scene scene,Reading state,InteriorMoment moment,StoryAction action)
    {
        if (moment.Attention==null && moment.Adaptation==null) return true;
        var text=moment.Attention?.Response(action.AttentionPath) ?? moment.Adaptation?.Position(action.Stance)?.Meaning;
        return text!=null && PassageSafety.AllowsSupplement(book,scene,state,text);
    }

    internal static InteriorReceipt? Receipt(BookEdition book, Scene scene, Reading state, StoryAction action)
    {
        if (!action.IsInterior && action.AfterInterior == null) return null;
        if (action.IsInterior && scene.Interior is {} moment && Open(book,scene,state,moment) &&
            Choices(moment).Any(choice=>choice.Id==action.Id && choice.Label==action.Label &&
                choice.AttentionPath==action.AttentionPath && choice.Stance==action.Stance && choice.Passage==action.Passage) &&
            SafeResponse(book,scene,state,moment,action))
        {
            if (moment.Attention is {} detail)
                return new(moment.Kind,scene.ViewpointId,detail.Memory?.Revision(book,state,state.Revision,state.Minute))
                    {AttentionPath=action.AttentionPath};
            if (moment.Adaptation?.Review(book,state,state.Revision,state.Minute) is {} assessment)
                return new(moment.Kind,scene.ViewpointId,null)
                    {Stance=action.Stance,Phase=assessment.Phase,Experiences=assessment.Evidence};
            var review=moment.Expectation?.Review(book,state,state.Revision,state.Minute);
            return new(moment.Kind,scene.ViewpointId,Earlier(book,scene,state,moment.EarlierSceneId))
                {Phase=review?.Phase,Experiences=review?.Evidence,PublicRevision=PublicAction(book,scene,state,moment)};
        }
        if (!action.IsInterior && Earned(book,scene,state,action) is int revision)
            return new("acted",scene.ViewpointId,revision);
        throw new InvalidOperationException("This private choice is unavailable in the current reading.");
    }
}
