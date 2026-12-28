using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed record PersonalSignal(string SceneId,string ActionId,string Cue,string Effect,string Meaning)
{
    internal static bool Performed(Scene origin,StoryAction action,Turn turn) =>
        turn.FromSceneId==origin.Id && turn.ActionId==action.Id && turn.SceneId==(action.To ?? origin.Id) &&
        turn.Label==action.Label && turn.Participation==null && !ActionTiming.WasInterrupted(turn) &&
        (turn.Passage==action.Passage || turn.Passage.StartsWith(action.Passage+"\n\n",StringComparison.Ordinal));

    internal static bool ValidSequence(BookEdition book,Scene viewer,IReadOnlyList<PersonalSignal> signals,
        Func<string,bool> validEffect,int maximumMeaning)
    {
        int previous=0;
        foreach (var signal in signals)
        {
            if (signal==null || !PrivatePurpose.Line(signal.Cue,220) ||
                !PrivatePurpose.Line(signal.Meaning,maximumMeaning) || !validEffect(signal.Effect) ||
                string.IsNullOrEmpty(signal.SceneId) || !book.ScenesById.TryGetValue(signal.SceneId,out var origin) ||
                origin.ViewpointId!=viewer.ViewpointId || origin.HistoryScope!=viewer.HistoryScope ||
                origin.Chapter<=previous || origin.Chapter>=viewer.Chapter || origin.Interventions.Count!=0 ||
                origin.ReplyReturn!=null || origin.Actions.FirstOrDefault(a=>a.Id==signal.ActionId) is not
                    {Participation:null,ParticipationRequires:null,Inspection:null,Discretion:null,Timing:null} action ||
                action.IsIncidental || ReadingControls.Utility(action) || !action.Passage.Contains(signal.Cue,StringComparison.Ordinal))
                return false;
            previous=origin.Chapter;
        }
        return true;
    }

    // Both kinds of reflection need the exact same test of what happened.
    // Each cited chapter contributes at most once, on this recorded path.
    internal static bool Replay(BookEdition book,Reading state,int through,int minute,IReadOnlyList<PersonalSignal> signals,
        Func<PersonalSignal,Turn,int,bool> apply)
    {
        if (through<1 || through>state.Turns.Count) return false;
        int start=Math.Max(0,through-4096), previous=0;
        for (int i=start;i<through;i++)
        {
            var turn=state.Turns[i];
            if (turn.Revision!=i+1 || turn.Minute>minute || i>start && turn.Minute<state.Turns[i-1].Minute)
                return false;
            for (int j=0;j<signals.Count;j++)
            {
                var signal=signals[j];
                if (signal.SceneId!=turn.FromSceneId || signal.ActionId!=turn.ActionId) continue;
                var origin=book.ScenesById[signal.SceneId];
                if (origin.Chapter>previous && Performed(origin,origin.Actions.First(a=>a.Id==signal.ActionId),turn) &&
                    apply(signal,turn,origin.Chapter)) previous=origin.Chapter;
                break;
            }
        }
        return true;
    }
}
public sealed record RecalledExperience(int Revision,int Chapter,string Cue,string Meaning,string Phase,string Status);
public sealed record ExpectationReview(string Phase,IReadOnlyList<RecalledExperience> Experiences)
{
    public string? Reflection { get; init; }
    internal string Evidence => string.Join(",",Experiences.Select(e=>e.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture)));
}

// A private interpretation is always relative to this question, this viewpoint
// and this saved path. A later question can give an old decision a new meaning.
public sealed record PersonalExpectation(IReadOnlyList<PersonalSignal> Signals)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string,string>? Reflections { get; init; }

    public static bool KnownPhase(string? phase) =>
        phase is "hopeful" or "wary" or "conflicted" or "reconsidered" or "resolved";

    public bool Valid(BookEdition book,Scene viewer)
    {
        if (Reflections is {Count:>5} || Reflections?.Any(p=>!KnownPhase(p.Key) ||
            p.Value is not {Length:>=6 and <=480} || p.Value.Trim()!=p.Value || p.Value.Any(char.IsControl))==true ||
            Signals is not {Count:>=2 and <=ExpectationHistory.Limit} ||
            Signals[0]?.Effect is not ("supports" or "challenges")) return false;
        return PersonalSignal.ValidSequence(book,viewer,Signals,
            effect=>effect is "supports" or "challenges" or "reconsiders" or "resolves",220);
    }

    // At validation only, reject impossible gates even when all cited choices
    // are individually legal. At most 255 subsets. Reachability still needs play.
    internal IReadOnlyDictionary<string,int> Possible()
    {
        var result=new Dictionary<string,int>(StringComparer.Ordinal);
        for (int mask=1;mask<(1<<Signals.Count);mask++)
        {
            var history=new ExpectationHistory();
            int count=0;
            for (int i=0;i<Signals.Count;i++)
            {
                if ((mask & (1<<i))==0) continue;
                history.Apply(i+1,Signals[i].Effect);
                if (history.Applied(i+1)) count++;
            }
            if (count>0)
            {
                var phase=history.Phase;
                result[phase]=Math.Max(count,result.GetValueOrDefault(phase));
            }
        }
        return result;
    }

    // Studio can run the exact same projection on a private proposal without
    // changing the loaded edition, granting a choice or saving a reading.
    public ExpectationReview? Evaluate(BookEdition book,Scene scene,Reading state) =>
        book.FindScene(scene.Id)==scene && state.BookId==book.Id && state.Edition==book.Edition &&
        state.SceneId==scene.Id && state.Branch==null && ReadingWorld.Position(state)<0 &&
        state.Turns.Count==state.Revision && Valid(book,scene)
            ? Review(book,state,state.Revision,state.Minute) : null;

    internal ExpectationReview? Review(BookEdition book,Reading state,int through,int minute)
    {
        if (through<1 || through>state.Turns.Count) return null;
        var history=new ExpectationHistory();
        var seen=new List<RecalledExperience>(Signals.Count);
        bool Add(PersonalSignal signal,Turn turn,int chapter)
        {
            history.Apply(turn.Revision,signal.Effect);
            if (!history.Applied(turn.Revision)) return false;
            seen.Add(new(turn.Revision,chapter,signal.Cue,signal.Meaning,history.Phase,signal.Effect));
            return true;
        }
        if (!PersonalSignal.Replay(book,state,through,minute,Signals,Add) || seen.Count==0) return null;
        return new(history.Phase,seen.Select(e=>e with
        {
            Status=history.Settled(e.Revision) ? "resolved" : history.Revised(e.Revision) ? "reconsidered" : e.Status
        }).ToArray()) { Reflection=Reflections?.GetValueOrDefault(history.Phase) };
    }
}

public sealed record ExpectationCondition(string Phase,int Minimum=1)
{
    internal bool Matches(InteriorReceipt receipt) => receipt.Phase==Phase &&
        receipt.Experiences is {} refs && refs.Count(c=>c==',')+1>=Minimum;
}

public sealed partial class StoryAction
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ExpectationCondition? AfterExpectation { get; init; }
}
