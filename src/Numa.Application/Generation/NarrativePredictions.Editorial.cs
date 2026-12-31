using Numa.Core;

namespace Numa.Web.Services;

internal static partial class NarrativePredictions
{
    // Language-independent measurements of the candidate and a bounded
    // projection of the same visible history the literary checker receives.
    internal static Forecast? Repetition(string candidate,IEnumerable<string> history,bool dialogue)
    {
        var task=dialogue ? PredictionTask.DialogueRepetition : PredictionTask.ProseRepetition;
        if (Active(task) is not {} engine) return null;
        var prior=history.TakeLast(6).Select(s=>s[..Math.Min(1200,s.Length)]).ToArray();
        if (prior.Length==0) return null;
        var words=ContinuityHistory.Words(candidate).ToHashSet(StringComparer.Ordinal);
        var overlap=prior.Select(s=>Coverage(words,s)).ToArray();
        return new(engine,task,[
            Scale(candidate.Length,WritingContract.MaximumCharacters),Scale(prior.Length,6),
            Scale(words.Count,128),overlap[^1],overlap.Max(),overlap.Average()
        ],overlap.Max()>.8 ? 1 : 0);
    }

    internal static Forecast? Voice(PassageStyle profile,LiteraryReport assessment)
    {
        const PredictionTask task=PredictionTask.VoiceConsistency;
        if (Active(task) is not {} engine) return null;
        var draft=assessment.Candidate;
        return new(engine,task,[
            Scale(Math.Abs(draft.TypicalSentence-profile.TypicalSentence),40),
            Scale(Math.Abs(draft.LongerSentence-profile.LongerSentence),80),
            Scale(Math.Abs(draft.ClauseBreaksPerHundred-profile.ClauseBreaksPerHundred),50),
            Scale(Math.Abs(draft.SpeechPercent-profile.SpeechPercent),100),
            Scale(Math.Abs(draft.VocabularyPercent-profile.VocabularyPercent),100),
            Scale(assessment.SharedPhrases,12)
        ],assessment.RegisterShift ? 0 : 1);
    }

    internal static Forecast? Pace(NarrativeSignals signals)
    {
        const PredictionTask task=PredictionTask.Pacing;
        if (signals.Pace=="urgent" || Active(task) is not {} engine) return null;
        return new(engine,task,[
            Scale(signals.RecentTurns,12),Scale(signals.Exchanges,12),Scale(signals.QuietBeats,12),
            Scale(signals.Transitions,12),Scale(signals.Interruptions,12),signals.AfterPressure ? 1 : 0
        ],signals.Pace is "linger" or "aftermath" ? 1 : 0);
    }

    internal static Forecast? Callback(NarrativeSignals signals,int age,int support,DirectorOpportunity cue)
    {
        const PredictionTask task=PredictionTask.CallbackTiming;
        if (age<6 || Active(task) is not {} engine) return null;
        var words=ContinuityHistory.Words(cue.Anchor).ToHashSet(StringComparer.Ordinal);
        return new(engine,task,[
            Scale(age,64),Scale(support,8),Scale(signals.OpenThreads,16),
            Scale(signals.RepeatedChoices,12),signals.AfterPressure ? 1 : 0,Coverage(words,cue.Evidence)
        ],0);
    }

    // Rank only already eligible callbacks in the slots the director reserved
    // for them. A non-callback or an abstention retains its original position.
    internal static int[] CallbackOrder(Forecast?[] forecasts)
    {
        var order=Enumerable.Range(0,forecasts.Length).ToArray();
        var slots=order.Where(i=>forecasts[i]?.Answer.Learned==true).ToArray();
        var ranked=slots.OrderByDescending(i=>forecasts[i]!.Answer.Score).ToArray();
        for (int i=0;i<slots.Length;i++) order[slots[i]]=ranked[i];
        return order;
    }
}
