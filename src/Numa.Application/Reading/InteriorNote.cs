using Numa.Core;

namespace Numa.Web.Services;

public sealed record PrivateAimPreview(string DecisionId,string Gesture,string Aim,string Impression)
{
    internal static PrivateAimPreview? For(Scene scene,IReadOnlyList<StoryAction> available) =>
        scene.Interior is {Purpose:{} purpose,Desire:{} aim} &&
        available.FirstOrDefault(a=>a.IsInterior) is {} choice &&
        available.FirstOrDefault(a=>a.Id==purpose.ActionId) is {} outward
            ? new(choice.Id,outward.Label,aim,purpose.Impression) : null;
}

public sealed record AdaptationNote(AdaptationReview Review,string Question,string? Position,int? PreviousTurn,string? PreviousPosition)
{
    internal static AdaptationNote? Before(PublishedBook published,Scene scene,Reading state,IReadOnlyList<StoryAction> choices,
        string passage)
    {
        if (scene.Interior is not {Adaptation:{} arc} moment || !choices.Any(a=>a.Stance!=null) ||
            !passage.Contains(moment.Cue,StringComparison.Ordinal)) return null;
        return Project(published.Book,scene,state,arc,moment.Thought,state.Revision,state.Minute,null);
    }

    internal static AdaptationNote? Project(BookEdition book,Scene scene,Reading state,PersonalAdaptation arc,
        string question,int through,int minute,string? stance)
    {
        if (arc.Review(book,state,through,minute) is not {} review) return null;
        var earlier=arc.Latest(book,scene,state,through);
        return new(review,question,arc.Position(stance)?.Meaning,earlier?.Revision,earlier?.Label);
    }
}

public sealed record InteriorNote(string Heading,string Cue,string Thought,string Hope,string Fear,
    string? Desire,int? EarlierTurn,string? WitnessedDetail)
{
    public ExpectationReview? Expectation { get; init; }
    public AdaptationNote? Adaptation { get; init; }
    public string? Impression { get; init; }
    public string? ResponseToDetail { get; init; }
    public string? Reaction { get; init; }
    public string? Alternative { get; init; }
    public int? PublicTurn { get; init; }
    public string? PublicCue { get; init; }

    internal static InteriorNote? For(PublishedBook published,SavedRun save,int revision)
    {
        var state=save.State;
        if (revision<1 || revision>state.Turns.Count || revision>=save.Moments.Count ||
            state.Turns[revision-1] is not {Interior:{Kind:not "acted"} receipt} turn ||
            turn.Revision!=revision || save.EditionDigest!=published.Digest ||
            save.Moments[revision] is not {Source:"authored",Detour:null} displayed ||
            displayed.ViewpointId!=receipt.Owner || displayed.SceneId!=turn.SceneId ||
            displayed.Title!=turn.Label || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            published.Book.FindScene(state.SceneId) is not {} viewer ||
            !InteriorLife.Verified(published.Book,state,viewer,turn) ||
            published.Book.FindScene(turn.FromSceneId)?.Interior is not {} note) return null;
        var heading=note.Kind switch
        {
            "imagined" => "Imagined possibility",
            "rehearsed" => "Silent rehearsal",
            "remembered" => "Remembering a witnessed detail",
            "weighed" => "Weighing earlier encounters",
            "intended" => "A private aim",
            "guarded" => "What might they have noticed?",
            "watched" => "Aware of their attention",
            "study" => "Reading a gesture",
            "adaptation" => "How I see myself",
            "attention" => receipt.AttentionPath switch
            {
                "linger"=>"Staying with the detail",
                "redirect"=>"Turning away",
                _=>"Keeping the interest private"
            },
            _ => "Witnessed detail"
        };
        var detail=note.Kind=="remembered" && note.EarlierSceneId!=null ?
            published.Book.FindScene(note.EarlierSceneId)?.Interior?.Cue : null;
        var recall=receipt.EarlierRevision==null ? null : note.Attention?.Memory;
        return new(heading,note.Cue,recall?.Changed ?? note.Thought,note.Hope,note.Fear,note.Desire,
            receipt.EarlierRevision,recall?.Cue ?? detail)
        {
            ResponseToDetail=note.Attention?.Response(receipt.AttentionPath),
            Adaptation=note.Adaptation is {} arc ? AdaptationNote.Project(published.Book,
                published.Book.FindScene(turn.FromSceneId)!,state,arc,note.Thought,revision-1,turn.Minute,receipt.Stance) : null,
            Expectation=note.Expectation?.Review(published.Book,state,revision-1,turn.Minute),
            Impression=note.Purpose?.Impression,Alternative=note.Suspicion?.Alternative ?? note.Perception?.Alternative,
            Reaction=note.Perception?.Reaction,
            PublicTurn=receipt.PublicRevision,
            PublicCue=receipt.PublicRevision is int n ?
                published.Book.FindScene(state.Turns[n-1].FromSceneId)?.Interior?.Purpose?.Cue : null
        };
    }
}
