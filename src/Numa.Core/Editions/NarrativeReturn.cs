namespace Numa.Core;

// The same local choice can read differently after an earlier decision.
// This carries no new permissions, thoughts about anyone else or state grants.
public sealed record NarrativeReturn(StoryTrigger Earlier,string ActionId,string Reflection,
    IReadOnlyDictionary<string,string> Techniques)
{
    public static bool ValidReflection(string? text,IReadOnlyDictionary<string,string> techniques) =>
        text is {Length:>=6 and <=600} && text==text.Trim() &&
        text.Any(char.IsLetter) && !text.Any(char.IsControl) && !SpeechAttribution.QuotationRanges(text).Any() &&
        SceneDirection.Recognised(techniques) && !techniques.ContainsKey("detail");

    internal bool Valid(IReadOnlyDictionary<string,Scene> scenes,Scene current) =>
        Earlier is {SceneId.Length:>0,ActionId.Length:>0} && ValidReflection(Reflection,Techniques) &&
        Precedes(scenes,current,Earlier) &&
        current.Actions.Any(a=>a.Id==ActionId && Suitable(a) && a.Inspection==null &&
            a.Discretion==null && a.Timing==null && a.Participation==null && a.ParticipationRequires==null &&
            a.Speech.Count==0 && !a.Passage.Contains(Reflection,StringComparison.Ordinal));

    // SourceEntryOffset is a position in the complete chapter. The cue
    // must still occur in the local role passage that this choice follows.
    private static bool Ordinary(Scene s)=>!s.Ending && s.ReplyReturn==null && s.Interventions.Count==0;
    private static bool Suitable(StoryAction a)=>!ReadingControls.Utility(a) && !a.IsIncidental && !string.IsNullOrWhiteSpace(a.Passage);
    internal static bool Precedes(IReadOnlyDictionary<string,Scene> scenes,Scene current,StoryTrigger trigger) =>
        trigger is {SceneId.Length:>0,ActionId.Length:>0} && scenes.TryGetValue(trigger.SceneId,out var previous) &&
        previous.Chapter<current.Chapter && previous.ViewpointId==current.ViewpointId &&
        previous.HistoryScope==current.HistoryScope && Ordinary(previous) && Ordinary(current) &&
        PreviousChoice(previous,trigger)!=null;

    private static StoryAction? PreviousChoice(Scene scene,StoryTrigger trigger) =>
        scene.Actions.FirstOrDefault(a=>a.Id==trigger.ActionId && Suitable(a));

    internal bool Applies(BookEdition book,Scene scene,Reading state,string cue,string actionId) =>
        actionId==ActionId && Experienced(book,scene,state) &&
        SceneContinuity.Passage(scene,state).Contains(cue,StringComparison.Ordinal) &&
        PassageSafety.AllowsSupplement(book,scene,state,Reflection);

    // Authoring can compare a proposed paragraph on existing, independently
    // played visits. Never change the book, the actual outcome or its receipt.
    public bool CanRehearse(BookEdition book,Scene scene,string cue,Reading before) =>
        cue is {Length:>=6 and <=240} && book.FindScene(scene.Id)==scene && Valid(book.ScenesById,scene) &&
        Applies(book,scene,before,cue,ActionId) && StoryEngine.Available(book,before).Any(a=>a.Id==ActionId);

    internal bool Experienced(BookEdition book,Scene scene,Reading state) => Witnessed(book,scene,state,Earlier,ActionId);

    internal static bool Witnessed(BookEdition book,Scene scene,Reading state,StoryTrigger trigger,string? used)
    {
        if (state.SceneId!=scene.Id || state.Branch!=null || ReadingWorld.Position(state)>=0 ||
            state.Turns.Count!=state.Revision || book.FindScene(trigger.SceneId) is not {} previous ||
            PreviousChoice(previous,trigger) is not {} source) return false;
        for (int i=state.Turns.Count-1;i>=Math.Max(0,state.Revision-4096);i--)
        {
            var turn=state.Turns[i];
            if (turn.Revision!=i+1 || turn.Minute>state.Minute) return false;
            if (turn.FromSceneId==scene.Id && turn.ActionId==used) return false;
            if (trigger.Matches(turn))
                return turn.Label==source.Label && turn.Passage.Length>0 && !ActionTiming.WasInterrupted(turn);
        }
        return false;
    }
}
