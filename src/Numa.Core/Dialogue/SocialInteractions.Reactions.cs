namespace Numa.Core;

internal static partial class SocialInteractions
{
    private enum Response { Withdraw, Guarded, Ask, Open }

    internal sealed record Delivery(string Manner, IReadOnlyList<string> Observations);
    internal sealed record Reply(string? Words, bool Signal = false);

    internal static string? PossibleSignal(BookEdition book, Scene scene, Reading state, ScenePerson partner) =>
        CharacterDialogue.KnownSignal(scene,partner.Id) is { } signal &&
        CharacterDialogue.SignalReaches(scene,state,partner.Id,scene.ViewpointId,signal) &&
        PassageSafety.Allows(book,scene,state,signal) ? signal : null;

    internal static Delivery AudibleContext(BookEdition book, Scene scene, Reading state, ScenePerson partner)
    {
        var manner = Stance(scene,state,partner.Id,scene.ViewpointId) switch
        {
            Response.Open => "Receptive. Invite the speaker to elaborate.",
            Response.Ask => "Measured. Seek clarification where needed.",
            _ => "Keep the response brief and reserved."
        };
        return new(manner,SocialHabits.Observed(book,scene,state,partner.Id));
    }

    // A disposition is a tendency, never evidence of an agreement. A boundary
    // remains effective even for a close friend. Nothing here awards trust.
    private static Response Stance(Scene scene, Reading state, string actor, string other)
    {
        var mind = scene.World?.Reality;
        var caution = mind?.Reasoning.FirstOrDefault(r => r.ActorId == actor)?.Caution ?? 0;
        var relation = SocialDynamics.Attitude(state,actor,other);
        int willingness = relation.Willingness;
        if (mind != null)
            foreach (var rule in mind.Dispositions)
            {
                if (rule.ActorId != actor || !CharacterReality.Meets(state,actor,new(rule.Key,"strong"))) continue;
                switch (rule.Kind)
                {
                    case "boundary": return Response.Withdraw;
                    case "fear" or "aversion": caution++; break;
                    case "interest" or "attachment": willingness++; break;
                }
            }
        if (caution > 0 && KnowledgeHistory.InCompany(scene,state,actor,other)) caution++;
        if (willingness < 0 || willingness < caution) return Response.Guarded;
        return willingness > caution ? Response.Open : Response.Ask;
    }

    internal static Reading Resolve(BookEdition book, Scene scene, Reading before, Reading next, string id,
        SocialInteraction interaction)
    {
        var partner = CharacterDialogue.Addressee(scene,interaction.Target,interaction.Words,interaction.Mode.Id);
        CharacterDialogue.CheckDelivery(scene,before,partner.Id,interaction.Words,interaction.Mode);
        next = CharacterDialogue.Deliver(book,scene,before,next,id,partner,interaction.Words,interaction.Mode,
            followUp:interaction.ExchangeFollowUp);
        scene = scene.At(next);
        if (!CanRespond(scene,before,next,partner)) return next;
        return (!interaction.Mode.Signal ? Deliberate(book,scene,next,partner,interaction.Words) : null)
            ?? Respond(book,scene,next,partner,interaction.Words,interaction.Mode.Signal);
    }

    private static Reading Respond(BookEdition book, Scene scene, Reading next, ScenePerson partner,
        string opening, bool incomingSignal)
    {
        var stance = Stance(scene,next,partner.Id,scene.ViewpointId);
        bool fr = StoryEnvironment.French(book);
        var signal = PossibleSignal(book,scene,next,partner);
        if (stance == Response.Withdraw)
            return Silence(book,scene,next,partner);
        if (incomingSignal || !CharacterDialogue.CanReply(scene,next,partner.Id,out _) ||
            stance == Response.Guarded && signal != null)
        {
            if (signal == null) return next;
            return Record(book,scene,next,partner,signal,"signal");
        }
        var hesitant = SocialHabits.Hesitates(SocialHabits.Observed(book,scene,next,partner.Id));
        var prior = next.CharacterMemories.TakeLast(128).LastOrDefault(m =>
            m.Revision < next.Revision && m.CharacterId == partner.Id && m.SubjectId == scene.ViewpointId &&
            m.Kind == "heard-from" && KnowledgeHistory.Current(next,m));
        var words = stance switch
        {
            Response.Guarded when KnowledgeHistory.InCompany(scene,next,partner.Id,scene.ViewpointId) =>
                fr ? "Pas devant tout le monde." : "Not in front of everyone.",
            Response.Guarded => fr ? "Pas maintenant." : "Not now.",
            _ when hesitant => fr ? "Laissez-moi réfléchir un instant." : "Give me a moment to think.",
            _ when book.FormatVersion < BookEdition.SimulationFormat && prior != null &&
                StoryEngine.MatchText(prior.Item) == StoryEngine.MatchText(opening) =>
                fr ? "Qu’est-ce qui a changé depuis la dernière fois ?" : "What’s changed since you last asked?",
            Response.Open => Phrase(book, scene, next, partner, SocialDecision.Invite,
                fr ? "Je vous écoute. Qu’est-ce qui vous préoccupe ?" : "I’m listening. What’s on your mind?"),
            _ when KnowledgeHistory.InCompany(scene,next,partner.Id,scene.ViewpointId) =>
                fr ? "Vous voulez en parler ici ?" : "Do you want to get into it here?",
            _ when SharedTopic(book,scene,next,scene.ViewpointId,partner.Id) != null =>
                fr ? "Qu’est-ce qui vous paraît le plus pressé ?" : "What do you think needs doing first?",
            _ => Phrase(book, scene, next, partner, SocialDecision.Clarify,
                fr ? "Pourquoi cette question ?" : "What makes you ask?")
        };
        return Record(book,scene,next,partner,words,stance.ToString());
    }

    // Choose only between equivalent local lines. Scripted exchanges, fixed
    // gestures, pauses, known topics and public deferrals never come here.
    private static string Phrase(BookEdition book, Scene scene, Reading state, ScenePerson partner,
        SocialDecision decision, string original)
    {
        if (decision is not (SocialDecision.Invite or SocialDecision.Clarify or SocialDecision.Decline or
            SocialDecision.AskForEvidence or SocialDecision.WeighRisk or SocialDecision.Probe or
            SocialDecision.Defer)) return original;
        var cadence = ProfileTimeline.ReplyCadence(book, scene, state, partner.Id);
        bool fr = StoryEnvironment.French(book);
        var pace = cadence & ProfileCadence.Pace;
        var emphasis = cadence & ~(ProfileCadence.Pace | ProfileCadence.Learned);
        var learned = VoiceLine(decision, cadence, fr);
        // Keep verified forms of address and a live pattern learned from
        // this listener. Otherwise use the speaker's published construction.
        if (learned == null && ProfileTimeline.PublishedStyle(book, scene.At(state), state, partner.Id) is { } register &&
            InRegister(decision, register, fr, false) is { } preferred)
        {
            var previous = state.CharacterMemories.TakeLast(64).LastOrDefault(m =>
                m.Revision > 0 && m.Revision < state.Revision && m.Revision <= state.Turns.Count &&
                m.SceneId == scene.Id && m.Kind == "said-to" && !m.Confidential &&
                m.CharacterId == partner.Id && m.SubjectId == scene.ViewpointId && KnowledgeHistory.Current(state, m));
            if (previous?.Item == preferred && ExchangeReceipt.DirectDelivery(state.CharacterMemories,
                previous.Revision, previous.SceneId, state.Turns[previous.Revision - 1].Minute,
                partner.Id, scene.ViewpointId, preferred))
                preferred = InRegister(decision, register, fr, true) ?? preferred;
            if (PassageSafety.AllowsSupplement(book, scene, state, preferred))
                learned = preferred;
        }
        if (learned == null && emphasis is not (ProfileCadence.Guarded or ProfileCadence.Contrasting or
            ProfileCadence.Indirect) && pace != ProfileCadence.Measured)
            learned = StructuredLine(decision, ProfileTimeline.SentenceStyle(book, scene.At(state), state, partner.Id), fr);
        if (learned == null && (cadence & ~ProfileCadence.Learned) == 0) return original;
        var line = learned ?? (decision, emphasis, pace) switch
        {
            (SocialDecision.Invite, ProfileCadence.Conversational, ProfileCadence.Measured) =>
                fr ? "Prenez votre temps. Je vous écoute." : "Take your time. I’m listening.",
            (SocialDecision.Invite, ProfileCadence.Conversational, _) =>
                fr ? "Je vous écoute. Par où voulez-vous commencer ?" : "I’m listening. Where would you like to start?",
            (SocialDecision.Invite, ProfileCadence.Precise, _) =>
                fr ? "Commencez par le détail qui compte." : "Start with the detail that matters.",
            (SocialDecision.Invite, ProfileCadence.Purposeful, _) =>
                fr ? "Dites-moi ce qui compte le plus." : "Tell me what matters most.",
            (SocialDecision.Invite, ProfileCadence.Indirect or ProfileCadence.Guarded, _) =>
                fr ? "Qu’aimeriez-vous me dire au juste ?" : "What would you like to tell me, exactly?",
            (SocialDecision.Invite, ProfileCadence.Polished, _) =>
                fr ? "Je vous en prie, dites-moi ce qui vous préoccupe." : "Please, tell me what’s on your mind.",
            (SocialDecision.Invite, ProfileCadence.Light, _) =>
                fr ? "Alors, par quel bout commencer ?" : "So, where shall we start?",
            (SocialDecision.Invite, _, ProfileCadence.Brisk) => fr ? "Dites-m’en plus." : "Tell me more.",
            (SocialDecision.Invite, _, _) =>
                fr ? "Par où aimeriez-vous commencer ?" : "Where would you like to begin?",
            (SocialDecision.Clarify, ProfileCadence.Indirect or ProfileCadence.Polished, _) =>
                fr ? "Qu’est-ce qui vous amène à me poser cette question, si je puis me permettre ?" :
                     "What prompted the question, if I may ask?",
            (SocialDecision.Clarify, ProfileCadence.Guarded, _) =>
                fr ? "Pourquoi me poser la question à moi ?" : "Why put that question to me?",
            (SocialDecision.Clarify, ProfileCadence.Precise, _) =>
                fr ? "Pourquoi me poser cette question, au juste ?" : "What exactly prompted the question?",
            (SocialDecision.Clarify, _, ProfileCadence.Brisk) => fr ? "Pourquoi demander ?" : "Why ask?",
            (SocialDecision.Clarify, _, _) =>
                fr ? "Qu’est-ce qui vous amène à me demander ça ?" : "What led you to ask me that?",
            (SocialDecision.Decline, _, ProfileCadence.Measured) =>
                fr ? "Non. Je préfère en rester là." : "No. I’d rather leave it there.",
            (SocialDecision.Decline, ProfileCadence.Precise, ProfileCadence.Brisk) =>
                fr ? "Non. La question est close." : "No. The matter is closed.",
            (SocialDecision.Decline, ProfileCadence.Indirect or ProfileCadence.Polished, _) =>
                fr ? "Non, merci. Restons-en là." : "No, thank you. Let’s leave it there.",
            (SocialDecision.Decline, _, ProfileCadence.Brisk) => fr ? "Non. Ça suffit." : "No. That’s enough.",
            (SocialDecision.Decline, _, _) => fr ? "Non. Restons-en là." : "No. Let’s leave it there.",
            (SocialDecision.Defer, ProfileCadence.Indirect or ProfileCadence.Guarded, _) =>
                fr ? "C’est une chose que je préfère garder pour moi." : "That’s something I’d rather keep to myself.",
            (SocialDecision.AskForEvidence, ProfileCadence.Indirect or ProfileCadence.Guarded, _) =>
                fr ? "Puis-je vous demander sur quoi vous vous fondez ?" : "May I ask what you’re basing that on?",
            (SocialDecision.AskForEvidence, ProfileCadence.Precise, _) =>
                fr ? "Quels sont les faits précis ?" : "Which facts are you relying on?",
            (SocialDecision.Probe, ProfileCadence.Indirect or ProfileCadence.Guarded or ProfileCadence.Polished, _) =>
                fr ? "Que pensez-vous que je sache déjà, si je puis me permettre ?" :
                     "What do you imagine I already know, if I may ask?",
            (SocialDecision.Probe, ProfileCadence.Precise, _) =>
                fr ? "Que pensez-vous que je sache, au juste ?" : "What exactly do you think I know?",
            (SocialDecision.WeighRisk, _, ProfileCadence.Measured) =>
                fr ? "Quel serait le risque ?" : "What would the risk be?",
            _ => null
        };
        return line != null && PassageSafety.Allows(book, scene, state, $"“{line}”") ? line : original;
    }

    private static bool CanRespond(Scene scene, Reading before, Reading next, ScenePerson partner) =>
        SocialDynamics.Transcript(next) == null && !CharacterReality.Interrupted(next) &&
        before.SituationHistory.Count == next.SituationHistory.Count && Recognized(scene,next,partner) &&
        !next.SocialHistory.AsEnumerable().Reverse().TakeWhile(c => c.Revision == next.Revision)
            .Any(c => c.Promise != null || c.Kind is "question" or "inquiry");

    // A custom utterance has already passed through the same delivery and
    // authored dialogue rules. A refusal must survive even a live request.
    internal static Reading ReactToSpeech(BookEdition book, Scene scene, Reading before, Reading next,
        ScenePerson partner, string words, bool local)
    {
        if (ReaderIntentions.Freedom(before) != NarrativeFreedom.Free || !ReaderIntentions.Available(scene,before) ||
            scene.ReplyReturn != null || !CanRespond(scene,before,next,partner)) return next;
        scene = scene.At(next);
        var stance = Stance(scene,next,partner.Id,scene.ViewpointId);
        if (stance is Response.Guarded or Response.Withdraw || local && words.TrimEnd().EndsWith('?') &&
            (stance == Response.Open || SocialHabits.Observed(book,scene,next,partner.Id).Count > 0 ||
             CanPhraseFallback(book, scene, next, partner) ||
             StoryEngine.MatchText(words) == StoryEngine.MatchText(Opening(book,scene,before,partner)) ||
             before.Turns.LastOrDefault()?.Starter is { } starter && starter.Target == partner.Id &&
                 StoryEngine.MatchText(words) == StoryEngine.MatchText(starter.Words)))
            return Respond(book,scene,next,partner,words,false);
        return next;
    }

    internal static bool CanPhraseFallback(BookEdition book, Scene scene, Reading state, ScenePerson partner) =>
        ProfileTimeline.Enabled(book, state) && Negotiations.OfferedNow(scene, state, partner.Id) == null &&
        (partner.ReviewedSpeaker && !partner.Masked ||
            ProfileTimeline.ReplyCadence(book, scene, state, partner.Id) != ProfileCadence.Original);

    private static Reading Silence(BookEdition book, Scene scene, Reading state, ScenePerson partner, bool reviewed=false,
        bool deliberate=false)
    {
        string line = StoryEnvironment.French(book) ? $"{partner.Name} garde le silence." :
            StoryEnvironment.Past(book,scene) ? $"{partner.Name} gave no answer." : $"{partner.Name} gives no answer.";
        if (!PassageSafety.Allows(book,scene,state,line)) return state;
        return Exchange(state,scene,partner,line,reviewed ? "reviewed-silence" : "silent",null,deliberate);
    }

    private static Reading Record(BookEdition book, Scene scene, Reading state, ScenePerson partner, string words,
        string response, bool deliberate=false, ProfileReaction? reaction=null)
    {
        bool signal = response is "signal" or "reviewed-signal";
        string? language = null;
        if (!signal && !CharacterDialogue.CanReply(scene,state,partner.Id,out language)) return state;
        var line = signal ? CharacterDialogue.SignalText(partner.Name,words) : $"“{words}”";
        if (!PassageSafety.Allows(book,scene,state,line)) return state;
        var memories = new List<CharacterMemory>(state.CharacterMemories);
        CharacterDialogue.Remember(scene,partner,state.Revision,memories,words,language,signal,answer:true,state);
        return Exchange(state with { CharacterMemories=memories },scene,partner,line,response,
            signal ? null : [new(0,line.Length,partner.Id)],deliberate,reaction);
    }

    private static Reading Exchange(Reading state, Scene scene, ScenePerson partner, string line,
        string response, List<SpokenSpan>? speech, bool deliberate, ProfileReaction? reaction=null)
    {
        var change = new SocialChange(state.Revision,scene.Id,"interaction/" + state.Turns[^1].ActionId,
            partner.Id,scene.ViewpointId,"exchange")
            { Minute=state.Minute, Detail=line, Speech=speech, Response=response, DeliberateReply=deliberate,
                ProfileReaction=reaction };
        return state with { SocialHistory=[..state.SocialHistory,change] };
    }

    // Only the final, locally composed answer may be reworded. Remove that
    // provisional delivery (including any fragments) from the writing context.
    // The original immutable result remains the fallback if review fails.
    internal static Reading? BeforeReply(Reading state, StoryAction action)
    {
        if (action.Interaction is not { Mode.Signal: false } interaction ||
            state.Turns[^1].ActionId != action.Id ||
            state.SocialHistory.LastOrDefault() is not { Kind:"exchange", Response: nameof(Response.Ask) or nameof(Response.Open) } receipt ||
            receipt.Key != "interaction/" + action.Id || receipt.Revision != state.Revision ||
            receipt.ActorId != interaction.Target || receipt.SceneId != state.SceneId) return null;
        int sender = state.CharacterMemories.FindLastIndex(m => m.Revision == state.Revision &&
            m.CharacterId == receipt.ActorId && m.SubjectId == receipt.SubjectId && m.Kind == "said-to");
        return sender < 0 ? null : state with
        {
            CharacterMemories = state.CharacterMemories.GetRange(0,sender),
            SocialHistory = state.SocialHistory.GetRange(0,state.SocialHistory.Count-1)
        };
    }

    internal static Reading WithReviewedReply(BookEdition book, Reading original, StoryAction action, Reply reply)
    {
        if (BeforeReply(original,action) is not { } state) return original;
        var scene = book.ScenesById[state.SceneId].At(state);
        var partner = scene.People.Single(p => p.Id == action.Interaction!.Target);
        Reading revised;
        if (reply.Signal && reply.Words == null && PossibleSignal(book,scene,state,partner) is { } signal)
            revised = Record(book,scene,state,partner,signal,"reviewed-signal");
        else if (reply.Signal) return original;
        else if (reply.Words is not { } words) revised = Silence(book,scene,state,partner,reviewed:true);
        else
        {
            if (!CommunicationProfile.ValidSignal(words) ||
                !ReferenceEquals(state,Negotiations.Hear(book,scene,state,partner.Id,scene.ViewpointId,words))) return original;
            revised = Record(book,scene,state,partner,words,"reviewed");
        }
        return ReferenceEquals(state,revised) ? original : revised;
    }
}
