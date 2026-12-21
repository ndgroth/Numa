namespace Numa.Core;

// Preferences belong to one person's branch. They contain no names, spoken
// words or instructions. Enough observations are needed before they affect menus.
public sealed record ReaderPattern(int Decisions,int Exploration,int Dialogue,int Travel,int Typed)
{
    public string Pace => Decisions<8 ? "auto" : Travel*4>=Decisions*3 ? "brisk" :
        Exploration*3>=Decisions ? "reflective" : "steady";
    public string Guidance => Decisions<8 ? "standard" : Typed*3>=Decisions*2 ? "light" :
        Typed*5<=Decisions ? "guided" : "standard";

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
        if (Decisions<8) return 0;
        if (Dialogue*4>=Decisions && (action.Speech.Count>0 || action.Account!=null || action.IsEmotionalFollowup)) return 1;
        if (Exploration*3>=Decisions && (action.Quiet || action.IsWorldRecall || action.Attempt!=null)) return 1;
        return Pace=="brisk" && action.To!=null ? 1 : 0;
    }
}
