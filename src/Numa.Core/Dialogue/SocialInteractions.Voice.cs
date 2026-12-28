namespace Numa.Core;

internal static partial class SocialInteractions
{
    // Use a closed set of equivalent phrasings. No name, title, personal
    // detail, new commitment or instruction from an earlier scene is replayed.
    private static string? VoiceLine(SocialDecision decision, ProfileCadence cadence, bool french)
    {
        var style = cadence & ProfileCadence.Learned;
        if (style == 0 || (cadence & (ProfileCadence.Guarded | ProfileCadence.Contrasting)) != 0) return null;
        bool Has(ProfileCadence flag) => (style & flag) != 0;
        string Line(string en, string fr) => french ? fr : en;
        string Lead() => Has(ProfileCadence.ConnectiveOpening) ? Line("So", "Alors") :
            Has(ProfileCadence.ImmediateOpening) ? Line("Now", "Bon") : Line("Well", "Eh bien");
        if (decision == SocialDecision.Decline)
        {
            if (Has(ProfileCadence.PoliteNo)) return Line("No, thank you. I’ll leave it there.", "Non, merci. Je préfère en rester là.");
            if (Has(ProfileCadence.FirmNo)) return Line("No. That’s my answer.", "Non. C’est ma réponse.");
            return null;
        }
        bool formal = Has(ProfileCadence.FormalVoice);
        // Keep the speaker's clause structure when the decision allows it.
        // The only rationale here concerns following this conversation.
        // Nothing about the subject of the exchange is supplied by history.
        if (!formal && !Has(ProfileCadence.Tone | ProfileCadence.Tentative))
        {
            if (Has(ProfileCadence.Explanatory))
            {
                if (decision == SocialDecision.Invite)
                    return Has(ProfileCadence.SeparateBeats)
                        ? Line("Go on. I’m listening because I want to understand.", "Continuez. Je vous écoute parce que je veux comprendre.")
                        : Line("Go on, because I want to follow your reasoning.", "Continuez, parce que je veux suivre votre raisonnement.");
                if (decision == SocialDecision.Clarify)
                    return Line("Which part do you mean? I ask because I want to get it right.",
                        "Je vous le demande parce que je tiens à bien comprendre. Que voulez-vous dire ?");
            }
            if (Has(ProfileCadence.Imperative))
            {
                if (decision == SocialDecision.Invite)
                    return Has(ProfileCadence.SeparateBeats)
                        ? Line("Go on. Tell me the rest.", "Continuez. Dites-moi la suite.")
                        : Line("Tell me the rest.", "Racontez-moi la suite.");
                var question = decision switch
                {
                    SocialDecision.Clarify => Line("what do you mean?", "que voulez-vous dire ?"),
                    SocialDecision.Probe => Line("what do you think I know?", "que pensez-vous que je sache déjà ?"),
                    SocialDecision.WeighRisk => Line("what could go wrong?", "qu’est-ce qui pourrait mal tourner ?"),
                    SocialDecision.AskForEvidence => Line("what are you basing that on?", "sur quoi vous fondez-vous ?"),
                    _ => null
                };
                if (question != null) return Line("Tell me, ", "Dites-moi, ") + question;
            }
        }
        switch (decision)
        {
            case SocialDecision.Invite:
                if (formal) return Line("Please, go on. I am listening.", "Je vous en prie, continuez.");
                if (Has(ProfileCadence.Dry)) return Line("By all means. Go on.", "Je vous écoute. Continuez.");
                if (Has(ProfileCadence.Playful)) return Line("Go on, I’m all ears.", "Allez-y, je suis tout ouïe.");
                if (Has(ProfileCadence.Ironic)) return Line("Go on, then. I’m listening.", "Alors, allez-y. Je vous écoute.");
                if (Has(ProfileCadence.Tentative)) return Line("Perhaps you could tell me a little more?", "Vous pourriez peut-être m’en dire un peu plus ?");
                if (Has(ProfileCadence.Elaborate)) return Line("I’m listening. Which part would you like to explain first?", "Je vous écoute. Quel point aimeriez-vous expliquer en premier ?");
                if (Has(ProfileCadence.LeadIn)) return Lead() + (Has(ProfileCadence.Questioning)
                    ? Line(", where shall we start?", ", par où commençons-nous ?")
                    : Line(", I’m listening.", ", je vous écoute."));
                if (Has(ProfileCadence.Pauses)) return Line("Go on. I’m listening…", "Continuez. Je vous écoute…");
                if (Has(ProfileCadence.Questioning)) return Line("What would you like to tell me?", "Qu’aimeriez-vous me dire ?");
                if (Has(ProfileCadence.ContractedVoice)) return Line("Go on, I’m listening.", "Allez-y, je vous écoute.");
                if (Has(ProfileCadence.SeparateBeats)) return Line("Go on. Tell me more.", "Allez-y. Continuez.");
                break;
            case SocialDecision.Clarify:
                if (formal) return Line("May I ask what prompted that question?", "Puis-je vous demander pourquoi cette question ?");
                if (Has(ProfileCadence.Dry)) return Line("What, precisely, prompted that?", "Pourquoi cette question, au juste ?");
                if (Has(ProfileCadence.Playful)) return Line("And what’s behind that question?", "Et pourquoi cette question ?");
                if (Has(ProfileCadence.Ironic)) return Line("Now, what prompted the question?", "Alors, d’où vient cette question ?");
                if (Has(ProfileCadence.Tentative)) return Line("Could you perhaps explain what you mean?", "Vous pourriez peut-être préciser votre pensée ?");
                if (Has(ProfileCadence.Elaborate)) return Line("Could you clarify the point you have in mind?", "Pourriez-vous préciser le point que vous avez en tête ?");
                if (Has(ProfileCadence.LeadIn)) return Lead() + Line(", what makes you ask?", ", pourquoi cette question ?");
                if (Has(ProfileCadence.ContractedVoice)) return Line("What’s behind the question?", "Qu’est-ce qui vous fait demander ça ?");
                if (Has(ProfileCadence.Pauses)) return Line("Why… what makes you ask?", "Pourquoi… qu’est-ce qui vous fait demander ça ?");
                break;
            case SocialDecision.AskForEvidence when formal:
                return Line("May I ask what evidence you have?", "Puis-je vous demander de quelles preuves vous disposez ?");
            case SocialDecision.WeighRisk when formal:
                return Line("What risk do you foresee?", "Quel risque prévoyez-vous ?");
            case SocialDecision.Probe when formal:
                return Line("What do you suppose I already know?", "Que supposez-vous que je sache déjà ?");
            case SocialDecision.Defer when formal:
                return Line("I would prefer to keep that private.", "Je préférerais garder cela pour moi.");
        }
        return null;
    }
}
