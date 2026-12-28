namespace Numa.Core;

internal static partial class SocialInteractions
{
    internal static bool Resolved(Reading state,string speaker) =>
        SocialDynamics.Transcript(state) is { DeliberateReply:true } transcript && transcript.ActorId == speaker;

    // A reviewed local name permits a conversation about the immediate
    // words, never recognition, private recall or an agreement.
    internal static Reading LocalReply(BookEdition book, Scene scene, Reading state, ScenePerson partner, string words)
    {
        if (!partner.LocalAddress || !ReaderIntentions.Available(scene, state) ||
            ReaderIntentions.Freedom(state) != NarrativeFreedom.Free || !CharacterDialogue.CanReply(scene, state, partner.Id, out _) ||
            !state.CharacterMemories.TakeLast(64).Any(m => m.Revision == state.Revision && m.Kind == "heard-from" &&
                m.SubjectId == scene.ViewpointId && m.CharacterId == partner.Id && m.Item == words &&
                KnowledgeHistory.Current(state, m))) return state;
        bool fr = StoryEnvironment.French(book);
        var heard = SpeechAppraisal.Interpret(words);
        var manner = ProfileTimeline.Active(book, state, partner.Id);
        bool brisk = manner.Personal("patience") <= 25 || manner.Personal("anger") >= 75;
        bool precise = manner.Personal("attention") >= 75 || manner.Personal("skepticism") >= 75;
        var (line, result) = heard?.Act switch
        {
            "threat" or "pressure" or "insult" or "demand" =>
                (fr ? "Non. Ça suffit." : "No. That's enough.", "refused"),
            "apology" or "withdrawal" => (fr ? "Je vous ai entendu." : "I heard you.", "acknowledged"),
            _ when heard?.Framing == "leverage" || heard?.Topic == "intimacy" =>
                (fr ? "Non." : "No.", "refused"),
            _ when StoryEngine.NormalizeWords(words) is "thanks" or "thank you" or "merci" =>
                (fr ? "De rien." : "You're welcome.", "acknowledged"),
            _ when brisk => (fr ? "Pourquoi ?" : "Why?", "clarifying"),
            _ when precise => (fr ? "Sur quoi vous fondez-vous ?" : "What are you basing that on?", "clarifying"),
            _ when !words.EndsWith('?') => (fr ? "Je vous écoute." : "I'm listening.", "inviting"),
            _ => (fr ? "Que voulez-vous dire ?" : "What do you mean?", "clarifying")
        };
        if (result == "clarifying")
            line = RespondToQuestion(book, scene, state, partner, words, false, line);
        // Avoid repeating a stock line to the same reader. Earlier words
        // supply a wording exclusion only, never facts about a masked person.
        var previous = state.SocialHistory.TakeLast(128)
            .Where(s => s.Revision < state.Revision && s.Kind == "exchange" && s.SubjectId == scene.ViewpointId &&
                s.ActorId == partner.Id && s.Response == result &&
                book.FindScene(s.SceneId) is { } past && past.HistoryScope == scene.HistoryScope &&
                book.ProfileIdentities.At(partner.Id, scene.ViewpointId, past.Chapter) ==
                    book.ProfileIdentities.At(partner.Id, scene.ViewpointId, scene.Chapter))
            .TakeLast(2).Select(s => s.Detail).ToHashSet(StringComparer.Ordinal);
        if (previous.Contains($"“{line}”"))
        {
            string[] alternatives = result switch
            {
                "refused" => fr ? ["Non. Laissez-moi tranquille.", "Non. Arrêtez."] :
                    ["No. Leave me alone.", "No. Stop."],
                "clarifying" => fr ? ["Pouvez-vous préciser ?", "Que me demandez-vous au juste ?"] :
                    ["Can you be more specific?", "What exactly are you asking me?"],
                "inviting" => fr ? ["Allez-y.", "Dites-m’en plus."] : ["Go on.", "Tell me more."],
                "acknowledged" when heard == null => fr ? ["Je vous en prie.", "Il n’y a pas de quoi."] :
                    ["You're very welcome.", "Not at all."],
                _ => []
            };
            line = alternatives.FirstOrDefault(s => !previous.Contains($"“{s}”") &&
                PassageSafety.AllowsSupplement(book, scene, state, s)) ?? line;
        }
        return Record(book, scene, state, partner, line, result, deliberate: true);
    }

    internal static Reading? DecideSpeech(BookEdition book, Scene scene, Reading before, Reading next,
        ScenePerson partner, string words)
    {
        scene = scene.At(next);
        return CanRespond(scene,before,next,partner) ? Deliberate(book,scene,next,partner,words) : null;
    }

    // Decide after the words have actually been delivered. Only the resulting
    // line, silence or visible signal is shown. Any profile factors stay
    // in the private exchange record, outside the writing request.
    internal static Reading? Deliberate(BookEdition book, Scene scene, Reading next, ScenePerson partner,
        string opening, string? topic = null)
    {
        if (book.FormatVersion < BookEdition.SimulationFormat && !ProfileTimeline.Enabled(book, next) ||
            !ReaderIntentions.Available(scene,next) ||
            scene.ReplyReturn != null || CharacterReality.Interrupted(next) || SocialDynamics.Transcript(next) != null)
            return null;
        var decision = CharacterDeliberation.Decide(book,scene,next,partner,opening,topic,out var reaction);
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
            reaction = null;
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
            SocialDecision.CheckAwareness => (fr ? "Qu’avez-vous appris jusqu’ici ?"
                : "What have you found out so far?", "clarifying"),
            SocialDecision.Invite => (fr ? "Dites-moi par quoi vous voulez commencer."
                : "Tell me where you'd like to start.", "inviting"),
            SocialDecision.AskForEvidence => (fr ? "Sur quoi vous fondez-vous ?" : "What are you basing that on?", "clarifying"),
            SocialDecision.WeighRisk => (fr ? "Qu’est-ce qui pourrait mal tourner ?" : "What could go wrong?", "clarifying"),
            SocialDecision.Explore => (fr ? "Quelles possibilités avons-nous ?" : "What options do we have?", "clarifying"),
            SocialDecision.Reconsider => (fr ? "Qu’est-ce qui a changé depuis la dernière fois ?"
                : "What's changed since you last asked?", "clarifying"),
            _ => (fr ? "Pourquoi me le demander à moi ?" : "Why ask me in particular?", "clarifying")
        };
        if (stance != Response.Guarded)
            words = Phrase(book, scene, next, partner, decision, words);
        if (decision == SocialDecision.Decline && reaction != null && !reaction.Pressure)
            words = RespondToQuestion(book, scene, next, partner, opening, true, words);
        if (decision == SocialDecision.Decline && reaction is { Pressure: false, Rule: "presentation" or "modulate" or "misunderstanding" } or
            { Pressure: false, Conflict: "reliance" })
            words = fr ? "Non, merci. Je préfère en rester là." : "No, thank you. I'd like to leave it there.";
        if (decision == SocialDecision.Decline && reaction?.Strategy is { } strategy)
        {
            var line = strategy.Immediate switch
            {
                "Acknowledge" => fr ? "J’ai entendu vos excuses. Je préfère en rester là." :
                    "I heard your apology. I'd rather leave it there.",
                "EndExchange" => fr ? "Non. J’ai besoin qu’on en reste là." : "No. I need this conversation to end.",
                "Reaffirm" => fr ? "Je vous ai déjà dit non." : "I've already said no.",
                _ => null
            };
            if (line != null)
            {
                if (ProfileTimeline.PublishedStyle(book, scene, next, partner.Id) is { } register &&
                    RefusalInRegister(strategy.Immediate, register, fr) is { } variant &&
                    PassageSafety.AllowsSupplement(book, scene, next, variant)) words = variant;
                else if (PassageSafety.AllowsSupplement(book, scene, next, line)) words = line;
                else reaction = reaction with { Strategy = null };
            }
        }
        if (reaction is { Rule: "evidence" or "precaution" })
            words = RespondToQuestion(book, scene, next, partner, opening, false, words);
        // These are voluntary counterquestions. The character makes
        // no factual claim, concession or promise in asking them.
        if (reaction is { Rule: "assert" or "redirect" })
        {
            var counter = reaction.Rule == "assert"
                ? (fr ? "Quelle consigne contestez-vous ?" : "Which instruction are you questioning?")
                : (fr ? "Qu’est-ce qui vous convaincrait ?" : "What would convince you?");
            if (PassageSafety.AllowsSupplement(book, scene, next, counter)) words = counter;
        }
        if (reaction is { Rule: "reopened" })
        {
            var reconsidered = decision == SocialDecision.Decline
                ? (fr ? "Non. Je préfère en rester à notre échange précédent." : "No. I'd like to leave it where we left it.")
                : (fr ? "Vous m’avez déjà posé cette question. Qu’est-ce qui a changé ?" :
                    "You asked me that before. What's changed?");
            if (PassageSafety.AllowsSupplement(book, scene, next, reconsidered)) words = reconsidered;
            else reaction = null;
        }
        var reply = Record(book,scene,next,partner,words,response,deliberate:true, reaction:reaction);
        return ReferenceEquals(reply,next) ? Silence(book,scene,next,partner,deliberate:true) : reply;
    }
}
