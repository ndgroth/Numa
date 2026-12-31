using Numa.Core;

namespace Numa.Web.Services;

internal static partial class CharacterConsistency
{
    // Only an assertion about the speaker's own habitual conduct can
    // contradict that habit. A single departure from a style is allowed.
    private static string? Contradiction(BookEdition book,Scene scene,Reading state,string speaker,
        string heard,string line,string normalized,ProfileWritingView view)
    {
        if (line.IndexOfAny(['?','？','؟'])>=0 || LiteraryReview.RequestsRepetition(heard)) return null;
        bool denial=view.Speech.Samples>=3 && (view.Speech.Habit switch
        {
            SpokenHabit.Asks or SpokenHabit.Delays=>normalized is "i never ask questions" or
                "i have never asked a question" or "je ne pose jamais de questions",
            SpokenHabit.Explains=>normalized is "i never explain myself" or "je ne donne jamais d explications",
            SpokenHabit.Instructs=>normalized is "i never give orders" or "je ne donne jamais d ordres",
            SpokenHabit.Qualifies=>normalized is "i never express doubt" or "je n exprime jamais de doute",
            _=>false
        });
        bool fearless=normalized is "i have always felt safe with you" or "i ve always felt safe with you" or
            "i have never been afraid of you" or "i ve never been afraid of you" or
            "je n ai jamais eu peur de toi" or "je n ai jamais eu peur de vous";
        bool hostile=view.Receptive && !view.Distant && SpeechAppraisal.Interpret(line)?.Act is "threat" or "insult";
        if (!denial && !fearless && !hostile || !CanCompare(book,scene,state,speaker,view) ||
            !ExchangeReceipt.DirectDelivery(state.CharacterMemories,state.Revision,scene.Id,state.Minute,
                scene.ViewpointId,speaker,heard)) return null;
        if (denial)
        {
            // The audible style can include older published examples. A
            // protected source must never disqualify an otherwise valid line.
            var history=ProfileTimeline.BehaviorBaseline(book,state,speaker,scene.ViewpointId,state.Revision);
            return history.Evidence.Any(e=>e.Public && e.Kind is "speech" or "question" or "reply" &&
                (book.FindScene(e.SceneId) is not {} origin || AuthorialIntegrity.Protected(book,origin)))
                ? null : "personality-conflict";
        }

        var journey=ProfileTimeline.Journey(book,state,speaker,scene.ViewpointId);
        if (hostile && journey is {Course:"sustained support",OpenIncidents:0,ActsOfSupport:>=2} &&
            state.Revision-journey.LatestTurn is >=1 and <=12) return "relationship-reversal";
        if (!fearless || journey?.Course is "pressure withdrawn" or "repaired") return null;
        // Check a live feeling and an unsettled interpretation of the same
        // encounter. A recalled threat alone cannot establish fear.
        var tension=ProfileTimeline.Emotions(book,state,speaker,scene.ViewpointId)
            .Where(e=>!e.Suppressed && e.Kind is "fear" or "apprehension" && e.Intensity>=55 &&
                state.Minute-e.Minute is >=0 and <=60 && state.Revision-e.Revision is >=1 and <=3)
            .MaxBy(e=>e.Revision);
        if (tension==null) return null;
        var witnessed=ProfileTimeline.Interpretations(book,state,speaker,scene.ViewpointId)
            .Any(i=>i.Revision==tension.Revision && i.Status is "tentative" or "reinforced" &&
                i.RevisitedAt==null && i.Impulse is "verify" or "distance" or "pause");
        return witnessed ? "emotional-reversal" : null;
    }

    private static bool CanCompare(BookEdition book,Scene scene,Reading state,string speaker,ProfileWritingView view)=>
        !view.ChangedSituation && !view.RestrainedDisplay && !view.Speech.Company &&
        scene.Id==state.SceneId && state.Revision>0 && state.Turns.Count==state.Revision &&
        AuthorialIntegrity.CanRewrite(book,scene) && CreativePermission.Profiles(book,scene) &&
        NarrativePredictions.SameHistory(book,scene,state,speaker) &&
        state.Turns.TakeLast(12).All(t=>book.FindScene(t.FromSceneId) is {} source &&
            !AuthorialIntegrity.Protected(book,source)) &&
        ProfileTimeline.PrivateDelivery(book,state,speaker,scene.ViewpointId);

    // Score only a large, measurable change against the same voice, listener
    // and audience. The prose classifier has no dialogue-specific ground truth.
    // It may raise a local warning, never veto a reply or train on its own vote.
    internal static bool VoiceRisk(BookEdition book,Scene scene,Reading state,string speaker,ProfileWritingView view,
        string line)
    {
        if (view.Speech is not { Samples:>=3,Words:>0 } || line.Length<=180 ||
            ReadingWork.Current is not {} work || work.Identity.ReadingId!=state.Id ||
            !work.Predictions.Qualified(PredictionTask.VoiceConsistency) ||
            !CanCompare(book,scene,state,speaker,view)) return false;
        var deliveries=ProfileTimeline.BehaviorBaseline(book,state,speaker,scene.ViewpointId,state.Revision)
            .Evidence.Where(e=>e is {Public:true,InCompany:false,Kind:"reply",Evidence.Length:>0 and <=600} &&
                e.SceneId==scene.Id && e.TargetId==scene.ViewpointId && e.Revision is int turn &&
                state.Revision-turn is >=1 and <=12)
            .Select(e=>e.Evidence).Distinct(StringComparer.Ordinal).Take(6).ToArray();
        if (deliveries.Length<3) return false;
        var profile=LiteraryReview.Measure(string.Join("\n",deliveries));
        var review=LiteraryReview.Evaluate(profile,line,deliveries);
        return review.RegisterShift && NarrativePredictions.Voice(profile,review)?.Answer is
            { Learned:true,Score:<.25,Confidence:>=.6 };
    }
}
