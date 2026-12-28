namespace Numa.Core;

// A construction is a way to frame a voluntary reply, never a new intent.
// Recognise prominent, repeated constructions before broader tendencies.
internal enum Construction
{
    Plain, Courteous, Qualified, Explanatory, Imperative, Clipped,
    Conditional, Personal, Address, Inclusive, Conversational, Sequence,
    Extended, Question, Paused, Deliberate
}

internal sealed partial class SpeechStyle
{
    internal Construction Construction
    {
        get
        {
            bool Habit(SpeechHabit habit, int percent) => Repeated(habit) && Rate(habit) >= percent;
            if (Habit(SpeechHabit.Courteous, 20)) return Construction.Courteous;
            if (Habit(SpeechHabit.Qualified, 20)) return Construction.Qualified;
            if (Habit(SpeechHabit.Reason, 20)) return Construction.Explanatory;
            if (Habit(SpeechHabit.Pause, 20)) return Construction.Paused;
            if (Habit(SpeechHabit.Direct, 25)) return Construction.Imperative;
            if (Habit(SpeechHabit.Inclusive, 12)) return Construction.Inclusive;
            if (Habit(SpeechHabit.Temporal, 20) && Beats) return Construction.Sequence;
            if (Habit(SpeechHabit.Extended, 35) || Length >= 11) return Construction.Extended;
            if (Habit(SpeechHabit.Conditional, 15)) return Construction.Conditional;
            if (Habit(SpeechHabit.Question, 35) && !Habit(SpeechHabit.FirstOpening, 20))
                return Construction.Question;
            if (Habit(SpeechHabit.FirstOpening, 20) && Rate(SpeechHabit.First) > Rate(SpeechHabit.Second))
                return Construction.Personal;
            if (Habit(SpeechHabit.Second, 50) || Habit(SpeechHabit.SecondOpening, 25))
                return Construction.Address;
            if (Habit(SpeechHabit.Connective, 12)) return Construction.Conversational;
            if (Length <= 6 || Habit(SpeechHabit.Short, 45)) return Construction.Clipped;
            if (Habit(SpeechHabit.Linked, 20) || Beats) return Construction.Deliberate;
            return Construction.Plain;
        }
    }

    internal bool Beats => Rate(SpeechHabit.Beats) >= 30 && Repeated(SpeechHabit.Beats);
    internal bool Contractions => Rate(SpeechHabit.Contracted) >= 25 && Repeated(SpeechHabit.Contracted);
    internal bool OftenAsks => Rate(SpeechHabit.Question) >= 30 && Repeated(SpeechHabit.Question);
    internal bool LeadsWithMe => Rate(SpeechHabit.FirstOpening) >= 20 && Repeated(SpeechHabit.FirstOpening);
    internal string Description => Construction switch
    {
        Construction.Courteous => "Often frames a request in courteous terms.",
        Construction.Qualified => "Often leaves room for uncertainty.",
        Construction.Explanatory => "Often gives a reason for speaking.",
        Construction.Paused => "Often breaks off or pauses within a line.",
        Construction.Imperative => "Favours direct instructions.",
        Construction.Inclusive => "Often speaks in the first person plural.",
        Construction.Sequence => "Often orders a thought into successive steps.",
        Construction.Extended => "Frequently develops a point over a longer line.",
        Construction.Conditional => "Often sets out conditions before a point.",
        Construction.Question => "Frequently asks questions.",
        Construction.Personal => "Often opens from a personal point of view.",
        Construction.Address => "Often speaks directly to the other person.",
        Construction.Conversational => "Often links the opening to the previous remark.",
        Construction.Clipped => "Favours short turns.",
        Construction.Deliberate => "Often breaks a thought into clauses.",
        _ => "No single construction dominates."
    };
}
