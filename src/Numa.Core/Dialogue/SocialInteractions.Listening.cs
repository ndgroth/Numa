namespace Numa.Core;

internal static partial class SocialInteractions
{
    // The viewpoint can make room for a conversation, but cannot select who
    // starts it or whether the other person will answer. Limit the pair search.
    private static bool OfferListening(BookEdition book, Scene scene, Reading state, List<StoryAction> pool)
    {
        const string id = "listen-in-company";
        if (scene.People.Count < 2 || state.SituationHistory.Count == 0 ||
            state.Turns.Exists(t => t.FromSceneId == scene.Id && t.ActionId == id)) return false;
        var people = scene.People.Where(p => p.CanConverse && p.Id != scene.ViewpointId && Identified(scene,state,p))
            .Take(6).ToArray();
        for (int i = 0; i < people.Length; i++)
            for (int j = i+1; j < people.Length; j++)
            {
                var a = people[i];
                var b = people[j];
                if (!CanOverhear(scene,state,a.Id,b.Id) || SharedTopic(book,scene,state,a.Id,b.Id) == null) continue;
                bool fr = StoryEnvironment.French(book);
                var actor = DialogueCast.Viewpoint(book,scene)?.Name;
                if (actor == null) return false;
                return ConsequenceActions.TryOffer(book,scene,state,pool,new()
                {
                    Id=id, Listening=new(a.Id,b.Id), Quiet=true, FollowUp=FollowUpKind.Dialogue,
                    Label=fr ? $"Écouter {a.Name} et {b.Name}" : $"Listen to {a.Name} and {b.Name}",
                    Passage=fr ? $"{actor} écoute." : StoryEnvironment.Past(book,scene)
                        ? $"{actor} listened." : $"{actor} listens."
                });
            }
        return false;
    }

    private static bool CanOverhear(Scene scene, Reading state, string first, string second)
    {
        bool Audible(string from, string to)
        {
            string? language = null;
            return CharacterReality.Identity(state,from,to) is not { State: not "recognized" } &&
                Attention.SoundReaches(scene,state,from,to) &&
                Attention.SoundReaches(scene,state,from,scene.ViewpointId) &&
                CharacterDialogue.TryGroupLanguage(scene,from,to,ref language);
        }
        return Audible(first,second) && Audible(second,first);
    }

    internal static Reading Listen(BookEdition book, Scene scene, Reading state, ListeningPair pair)
    {
        if (CharacterReality.Interrupted(state) || SocialDynamics.Transcript(state) != null ||
            !CanOverhear(scene,state,pair.First,pair.Second) ||
            !scene.People.Any(p => p.Id == pair.First && Identified(scene,state,p)) ||
            !scene.People.Any(p => p.Id == pair.Second && Identified(scene,state,p)) ||
            SharedTopic(book,scene,state,pair.First,pair.Second) is not { } topic) return state;

        var (a,b) = pair;
        Response Initiative(string speaker,string listener)
        {
            var stance = Stance(scene,state,speaker,listener);
            if (stance == Response.Withdraw || book.FormatVersion < BookEdition.SimulationFormat) return stance;
            if (CharacterDeliberation.Withdrawn(book,state,speaker,listener)) return Response.Withdraw;
            return CharacterDeliberation.Policy(scene,speaker,listener)?.Aim switch
            {
                "protect" when KnowledgeHistory.InCompany(scene,state,speaker,listener) => Response.Withdraw,
                "distance" => Response.Guarded,
                "probe" or "verify" or "support" when stance == Response.Ask => Response.Open,
                _ => stance
            };
        }
        var first = Initiative(a,b);
        var second = Initiative(b,a);
        if (second > first) ((a,b),(first,second)) = ((b,a),(second,first));
        if (first < Response.Ask) return state;
        var fr = StoryEnvironment.French(book);
        var opener = CharacterDeliberation.Policy(scene,a,b)?.Aim switch
        {
            "verify" => fr ? $"Comment vérifier ce qu’on dit sur {topic} ?" : $"How do we check what we've heard about {topic}?",
            "probe" => fr ? $"Que savez-vous sur {topic} ?" : $"What do you know about {topic}?",
            _ when first == Response.Open => fr ? $"Que proposez-vous pour {topic} ?" : $"What would you do about {topic}?",
            _ => fr ? $"On peut parler de {topic} ?" : $"Can we talk about {topic}?"
        };
        List<ConversationBeat> beats = [new(a,b,"say",opener)];
        if (second == Response.Guarded && CharacterDialogue.KnownSignal(scene,b) is { } signal &&
            !CharacterDialogue.IsAudibleSignal(signal) && Attention.Sees(scene,b,a) &&
            Attention.Sees(scene,b,scene.ViewpointId))
            beats.Add(new(b,a,"gesture",CharacterDialogue.SignalText(scene.People.Single(p => p.Id == b).Name,signal)));
        else if (second != Response.Withdraw)
        {
            var reply = second switch
            {
                Response.Guarded => fr ? "Pas ici." : "Not here.",
                Response.Open => fr ? "Dites-moi ce que vous avez en tête." : "Tell me what you have in mind.",
                _ => fr ? "Pourquoi maintenant ?" : "Why now?"
            };
            beats.Add(new(b,a,"say",reply));
        }
        return SocialDynamics.Overhear(book,scene,state,topic,beats);
    }
}
