namespace Numa.Core;

public enum ReaderPreference { Standard, Adaptive, Conversation, Investigation, Journey, Quiet }

// Preferences belong to one person's branch. They contain no names, spoken
// words or instructions. Enough observations are needed before they affect menus.
public sealed record ReaderPattern(int Decisions,int Exploration,int Dialogue,int Travel,int Typed)
{
    public const int MinimumDecisions=8;
    internal ReaderPreference Preference { get; init; }=ReaderPreference.Adaptive;
    public string Pace => Preference==ReaderPreference.Journey ? "brisk" :
        Preference is ReaderPreference.Investigation or ReaderPreference.Quiet ? "reflective" :
        Preference==ReaderPreference.Conversation ? "steady" :
        Decisions<MinimumDecisions ? "auto" : Travel*4>=Decisions*3 ? "brisk" :
        Exploration*3>=Decisions ? "reflective" : "steady";
    public string Guidance => Preference==ReaderPreference.Quiet ? "light" :
        Decisions<MinimumDecisions ? "standard" : Typed*3>=Decisions*2 ? "light" :
        Typed*5<=Decisions ? "guided" : "standard";

    public static ReaderPattern Learn(BookEdition book,Reading state)
    {
        var empty=new ReaderPattern(0,0,0,0,0) { Preference=state.Preference };
        if (state.Preference!=ReaderPreference.Adaptive || state.BookId!=book.Id || state.Edition!=book.Edition ||
            state.Branch!=null || book.FindScene(state.SceneId) is not {} here ||
            state.Turns.Count!=state.Revision || here.Interventions.Count>0) return empty;
        var identity=book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter);
        bool InRole(Scene scene)=>scene.ViewpointId==here.ViewpointId && scene.HistoryScope==here.HistoryScope &&
            scene.Interventions.Count==0 && !PovChoices.IsPicker(book,scene) &&
            book.ProfileIdentities.At(scene.ViewpointId,null,scene.Chapter)==identity;
        int decisions=0,exploration=0,dialogue=0,travel=0,typed=0;
        var destination=state.SceneId;
        for (int i=state.Revision-1;i>=Math.Max(0,state.Revision-64);i--)
        {
            var t=state.Turns[i];
            if (t.Revision!=i+1 || t.SceneId!=destination || book.FindScene(t.FromSceneId) is not {} origin ||
                book.FindScene(t.SceneId) is not {} target) break;
            destination=origin.Id;
            if (!InRole(origin) || !InRole(target) || ActionTiming.WasInterrupted(t) ||
                t.Offered is not {Count:>1} offered || t.Audit is {} audit && audit.Actor!=origin.ViewpointId) continue;
            var selected=ActionTiming.SelectedActionId(t);
            if (selected==null || !t.Typed && !offered.Contains(selected)) continue;
            var action=origin.Actions.Find(a=>a.Id==selected) ?? book.RulesByAction.GetValueOrDefault(selected)?.Action;
            if (action!=null && (ReadingControls.Utility(action) || ReadingControls.Navigation(action) || action.IsReaderControl))
                continue;
            if (action==null && !t.Typed) continue;
            decisions++;
            if (t.Typed) typed++;
            if (t.SceneId!=t.FromSceneId) travel++;
            if (t.ObservedExchange!=null || t.Speech?.Count>0 || action?.IsConversation==true) dialogue++;
            if (t.ObservedSurroundings || t.Attempt!=null || action is {Quiet:true} or { IsWorldRecall:true }) exploration++;
        }
        return new(decisions,exploration,dialogue,travel,typed);
    }

    public static ReaderPattern Learn(Reading state)
    {
        int count=0,exploration=0,dialogue=0,travel=0,typed=0;
        foreach (var t in state.Turns.TakeLast(64))
        {
            if (t.ActionId is "reader:instruction" or "correct-reading" or CharacterRecall.ActionId || t.Offered is not { Count:>1 }) continue;
            count++;
            if (t.ActionId is "observe-surroundings" or "survey-scene" or "wait-in-place" or "study-detail" ||
                t.ActionId.StartsWith("recall-addition-",StringComparison.Ordinal) || t.Attempt!=null) exploration++;
            if (t.ActionId=="speak-to-character" || t.Speech?.Count>0) dialogue++;
            if (t.FromSceneId!=t.SceneId) travel++;
            if (t.Typed) typed++;
        }
        return new(count,exploration,dialogue,travel,typed);
    }

    internal int Interest(StoryAction action)
    {
        if (Preference!=ReaderPreference.Adaptive) return Preference switch
        {
            ReaderPreference.Conversation when action.Speech.Count>0 || action.Account!=null ||
                action.IsConversation || action.IsEmotionalFollowup=>2,
            ReaderPreference.Investigation when action.Quiet || action.IsWorldRecall || action.Attempt!=null=>2,
            ReaderPreference.Journey when action.To!=null=>2,
            ReaderPreference.Quiet when action.Quiet=>2,
            _=>0
        };
        if (Decisions<MinimumDecisions) return 0;
        if (Dialogue*4>=Decisions && (action.Speech.Count>0 || action.Account!=null || action.IsEmotionalFollowup)) return 1;
        if (Exploration*3>=Decisions && (action.Quiet || action.IsWorldRecall || action.Attempt!=null)) return 1;
        return Pace=="brisk" && action.To!=null ? 1 : 0;
    }
}
