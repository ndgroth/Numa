namespace Numa.Core;

internal static partial class SocialInteractions
{
    internal static bool Resolved(Reading state,string speaker) =>
        SocialDynamics.Transcript(state) is { DeliberateReply:true } transcript && transcript.ActorId == speaker;

    internal static Reading? DecideSpeech(BookEdition book, Scene scene, Reading before, Reading next,
        ScenePerson partner, string words)
    {
        scene = scene.At(next);
        return CanRespond(scene,before,next,partner) ? Deliberate(book,scene,next,partner,words) : null;
    }

    // Decide after the words have actually been delivered. Only the resulting
    // line, silence or visible signal is recorded. No private cause is sent to
    // the reader or given to a provider for rewording.
    internal static Reading? Deliberate(BookEdition book, Scene scene, Reading next, ScenePerson partner,
        string opening, string? topic = null)
    {
        if (book.FormatVersion < BookEdition.SimulationFormat || !ReaderIntentions.Available(scene,next) ||
            scene.ReplyReturn != null || CharacterReality.Interrupted(next) || SocialDynamics.Transcript(next) != null)
            return null;
        var decision = CharacterDeliberation.Decide(book,scene,next,partner,opening,topic);
        if (decision == SocialDecision.None) return null;
        var stance = Stance(scene,next,partner.Id,scene.ViewpointId);
        if (stance == Response.Withdraw || decision == SocialDecision.Withdraw)
            return Silence(book,scene,next,partner,deliberate:true);
        if (!CharacterDialogue.CanReply(scene,next,partner.Id,out _) || stance == Response.Guarded)
        {
            if (PossibleSignal(book,scene,next,partner) is { } signal)
                return Record(book,scene,next,partner,signal,"signal",deliberate:true);
            if (!CharacterDialogue.CanReply(scene,next,partner.Id,out _))
                return Silence(book,scene,next,partner,deliberate:true);
            decision = SocialDecision.Decline;
        }
        bool fr = StoryEnvironment.French(book);
        var (words, response) = decision switch
        {
            SocialDecision.Defer => (fr ? "Je préfère garder ça pour moi." : "I'd rather keep that to myself.", "deferred"),
            SocialDecision.Decline => (fr ? "Restons-en là." : "Let's leave it there.", "refused"),
            SocialDecision.Remind => (fr ? "Ça me rappelle quelque chose. Vous pouvez me rafraîchir la mémoire ?"
                : "That rings a bell. Can you jog my memory?", "clarifying"),
            SocialDecision.Probe => (fr ? "D’après vous, qu’est-ce que je sais déjà ?"
                : "What do you think I already know?", "clarifying"),
            SocialDecision.CheckUnderstanding => (fr ? "Qu’est-ce que vous avez retenu de notre conversation ?"
                : "What do you remember from our conversation?", "clarifying"),
            SocialDecision.Invite => (fr ? "Dites-moi par quoi vous voulez commencer."
                : "Tell me where you'd like to start.", "inviting"),
            SocialDecision.AskForEvidence => (fr ? "Sur quoi vous fondez-vous ?" : "What are you basing that on?", "clarifying"),
            SocialDecision.Reconsider => (fr ? "Qu’est-ce qui a changé depuis la dernière fois ?"
                : "What's changed since you last asked?", "clarifying"),
            _ => (fr ? "Pourquoi me le demander à moi ?" : "Why ask me in particular?", "clarifying")
        };
        var reply = Record(book,scene,next,partner,words,response,deliberate:true);
        return ReferenceEquals(reply,next) ? Silence(book,scene,next,partner,deliberate:true) : reply;
    }
}
