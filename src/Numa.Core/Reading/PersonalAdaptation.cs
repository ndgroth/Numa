using System.Text.Json.Serialization;

namespace Numa.Core;

// Familiarity and sensitivity describe what has been practised and what
// still costs effort. A character's self-assessment requires a separate turn.
public sealed record AdaptationReview(string Routine,string Phase,bool Familiar,bool Sensitive,
    IReadOnlyList<RecalledExperience> Experiences,string? Reflection)
{
    internal string Evidence=>string.Join(",",Experiences.Select(e=>e.Revision.ToString(
        System.Globalization.CultureInfo.InvariantCulture)));
}

public sealed record RoutineHistory(string Routine,int FamiliarAfter,int SensitiveAfter,
    IReadOnlyList<PersonalSignal> Experiences,int? RecoveryMinutes=null)
{
    public bool Valid(BookEdition book,Scene viewer) =>
        Routine is {Length:>=3 and <=100} && Routine.Trim()==Routine && !Routine.Any(char.IsControl) &&
        FamiliarAfter is >=2 and <=AdaptationHistory.Limit && SensitiveAfter is >=1 and <=AdaptationHistory.Limit &&
        RecoveryMinutes is not (<1 or >525600) && Experiences is {Count:>=2 and <=AdaptationHistory.Limit} &&
        Experiences[0]?.Effect is "routine" or "strain" &&
        PersonalSignal.ValidSequence(book,viewer,Experiences,AdaptationHistory.ValidEffect,360) &&
        Experiences.Count(e=>e.Effect is "routine" or "strain")>=FamiliarAfter;

    internal static bool KnownPhase(string? phase) =>
        phase is "starting" or "practised" or "guarded" or "mixed" or "interrupted";

    public AdaptationReview? Evaluate(BookEdition book,Scene scene,Reading state) =>
        book.FindScene(scene.Id)==scene && state.BookId==book.Id && state.Edition==book.Edition &&
        state.SceneId==scene.Id && state.Branch==null && ReadingWorld.Position(state)<0 &&
        state.Turns.Count==state.Revision && Valid(book,scene)
            ? Review(book,state,state.Revision,state.Minute) : null;

    internal AdaptationReview? Review(BookEdition book,Reading state,int through,int minute)
    {
        var history=new AdaptationHistory(FamiliarAfter,SensitiveAfter,RecoveryMinutes);
        var seen=new List<RecalledExperience>(Experiences.Count);
        bool Add(PersonalSignal signal,Turn turn,int chapter)
        {
            if (!history.Apply(turn.Revision,turn.Minute,signal.Effect)) return false;
            seen.Add(new(turn.Revision,chapter,signal.Cue,signal.Meaning,history.Read(turn.Minute).Phase,signal.Effect));
            return true;
        }
        if (!PersonalSignal.Replay(book,state,through,minute,Experiences,Add) || seen.Count==0) return null;
        var current=history.Read(minute);
        return new(Routine,current.Phase,current.Familiar,current.Sensitive,seen,null);
    }

    // At most 255 subsets. Check both immediate and recovered states.
    // Access to the choices and the actual timing still need playtesting.
    internal bool Possible(string? phase)
    {
        if (phase==null) return true;
        if (!KnownPhase(phase) || Experiences is not {Count:>=2 and <=AdaptationHistory.Limit}) return false;
        for (int mask=1;mask<(1<<Experiences.Count);mask++)
        {
            var history=new AdaptationHistory(FamiliarAfter,SensitiveAfter,RecoveryMinutes);
            for(int i=0;i<Experiences.Count;i++)
                if ((mask & (1<<i))!=0) history.Apply(i+1,0,Experiences[i].Effect);
            if (history.Read(0).Phase==phase ||
                RecoveryMinutes is int interval && history.Read(Experiences.Count*interval).Phase==phase)
                return true;
        }
        return false;
    }
}

public sealed record SelfAssessment(string Stance,string Meaning)
{
    public static string? Label(string? stance)=>stance switch
    {
        "adapt"=>"Rely on what I have learnt",
        "resist"=>"Hold on to my objection",
        "strategic"=>"Choose what gets me through",
        "resigned"=>"Acknowledge my resignation",
        "prefer"=>"Recognise my own preference",
        "uncertain"=>"Leave my feelings unsettled",
        _=>null
    };
}

public sealed record PersonalAdaptation(RoutineHistory History,IReadOnlyList<SelfAssessment> Positions)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string,string>? Reflections { get; init; }
    internal SelfAssessment? Position(string? key)=>Positions.FirstOrDefault(p=>p.Stance==key);

    internal bool Valid(BookEdition book,Scene scene) =>
        History!=null && History.Valid(book,scene) &&
        Positions is {Count:>=2 and <=3} &&
        Positions.All(p=>p!=null && SelfAssessment.Label(p.Stance)!=null && PrivatePurpose.Line(p.Meaning,480)) &&
        Positions.DistinctBy(p=>p.Stance).Count()==Positions.Count &&
        Positions.DistinctBy(p=>p.Meaning,StringComparer.OrdinalIgnoreCase).Count()==Positions.Count &&
        (Reflections==null || Reflections.Count<=5 && Reflections.All(r=>RoutineHistory.KnownPhase(r.Key) &&
            PrivatePurpose.Line(r.Value,480)));

    internal AdaptationReview? Review(BookEdition book,Reading state,int through,int minute) =>
        History.Review(book,state,through,minute) is {} view
            ? view with {Reflection=Reflections?.GetValueOrDefault(view.Phase)} : null;

    internal AdaptationReview? Available(BookEdition book,Scene scene,Reading state)
    {
        if (Review(book,state,state.Revision,state.Minute) is not {} review ||
            review.Reflection!=null && !PassageSafety.AllowsSupplement(book,scene,state,review.Reflection) ||
            !PassageSafety.AllowsSupplement(book,scene,state,review.Routine) ||
            review.Experiences.Any(e=>!PassageSafety.AllowsSupplement(book,scene,state,e.Cue+" "+e.Meaning))) return null;
        return review;
    }

    // Each named routine is scoped to one viewpoint and one history.
    // Reassessment supersedes a prior position without rewriting its record.
    internal Turn? Latest(BookEdition book,Scene viewer,Reading state,int through)
    {
        for (int i=through-1;i>=Math.Max(0,through-4096);i--)
        {
            var turn=state.Turns[i];
            if (turn.Interior?.Stance!=null && turn.Revision==i+1 &&
                book.FindScene(turn.FromSceneId)?.Interior?.Adaptation?.History.Routine==History.Routine &&
                InteriorLife.Verified(book,state,viewer,turn)) return turn;
        }
        return null;
    }
}

public sealed record AdaptationCondition(string? Stance,string? Phase)
{
    internal bool Matches(InteriorReceipt receipt) => receipt.Stance!=null &&
        (Stance==null || Stance==receipt.Stance) && (Phase==null || Phase==receipt.Phase);
}

public sealed partial class StoryAction
{
    [JsonIgnore] internal string? Stance { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public AdaptationCondition? AfterAdaptation { get; init; }
}
