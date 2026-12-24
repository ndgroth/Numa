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
        next = CharacterDialogue.Deliver(book,scene,before,next,id,partner,interaction.Words,interaction.Mode);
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
            Response.Open => fr ? "Je vous écoute. Qu’est-ce qui vous préoccupe ?" : "I’m listening. What’s on your mind?",
            _ when KnowledgeHistory.InCompany(scene,next,partner.Id,scene.ViewpointId) =>
                fr ? "Vous voulez en parler ici ?" : "Do you want to get into it here?",
            _ when SharedTopic(book,scene,next,scene.ViewpointId,partner.Id) != null =>
                fr ? "Qu’est-ce qui vous paraît le plus pressé ?" : "What do you think needs doing first?",
            _ => fr ? "Pourquoi cette question ?" : "What makes you ask?"
        };
        return Record(book,scene,next,partner,words,stance.ToString());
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
             StoryEngine.MatchText(words) == StoryEngine.MatchText(Opening(book,scene,before,partner)) ||
             before.Turns.LastOrDefault()?.Starter is { } starter && starter.Target == partner.Id &&
                 StoryEngine.MatchText(words) == StoryEngine.MatchText(starter.Words)))
            return Respond(book,scene,next,partner,words,false);
        return next;
    }

    private static Reading Silence(BookEdition book, Scene scene, Reading state, ScenePerson partner, bool reviewed=false,
        bool deliberate=false)
    {
        string line = StoryEnvironment.French(book) ? $"{partner.Name} garde le silence." :
            StoryEnvironment.Past(book,scene) ? $"{partner.Name} gave no answer." : $"{partner.Name} gives no answer.";
        if (!PassageSafety.Allows(book,scene,state,line)) return state;
        return Exchange(state,scene,partner,line,reviewed ? "reviewed-silence" : "silent",null,deliberate);
    }

    private static Reading Record(BookEdition book, Scene scene, Reading state, ScenePerson partner, string words,
        string response, bool deliberate=false)
    {
        bool signal = response is "signal" or "reviewed-signal";
        string? language = null;
        if (!signal && !CharacterDialogue.CanReply(scene,state,partner.Id,out language)) return state;
        var line = signal ? CharacterDialogue.SignalText(partner.Name,words) : $"“{words}”";
        if (!PassageSafety.Allows(book,scene,state,line)) return state;
        var memories = new List<CharacterMemory>(state.CharacterMemories);
        CharacterDialogue.Remember(scene,partner,state.Revision,memories,words,language,signal,answer:true,state);
        return Exchange(state with { CharacterMemories=memories },scene,partner,line,response,
            signal ? null : [new(0,line.Length,partner.Id)],deliberate);
    }

    private static Reading Exchange(Reading state, Scene scene, ScenePerson partner, string line,
        string response, List<SpokenSpan>? speech, bool deliberate)
    {
        var change = new SocialChange(state.Revision,scene.Id,"interaction/" + state.Turns[^1].ActionId,
            partner.Id,scene.ViewpointId,"exchange")
            { Minute=state.Minute, Detail=line, Speech=speech, Response=response, DeliberateReply=deliberate };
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
