namespace Numa.Core;

internal static partial class SocialInteractions
{
    // These follow-ups have narrower meanings than an ordinary refusal.
    // The calling decision has already verified the earlier exchange.
    private static string? RefusalInRegister(string tactic, SpeechStyle shape, bool french)
    {
        string Line(string en, string fr) => french ? fr : en;
        return (tactic, shape.Construction) switch
        {
            ("EndExchange", Construction.Clipped or Construction.Imperative) =>
                Line("No. Stop.", "Non. Arrêtez."),
            ("EndExchange", Construction.Address) when shape.Beats =>
                Line("No. I want you to stop asking.", "Non. Je vous demande de ne plus insister."),
            ("EndExchange", Construction.Address or Construction.Question) =>
                Line("Will you stop? My answer is no.", "Vous voulez bien arrêter ? Ma réponse est non."),
            ("EndExchange", Construction.Courteous or Construction.Qualified) =>
                Line("No, thank you. Please leave it there.", "Non, merci. Je vous prie d’en rester là."),
            ("EndExchange", Construction.Personal or Construction.Extended) =>
                Line("No. I don’t want to discuss this any further.", "Non. Je ne veux plus en discuter."),
            ("Acknowledge", Construction.Clipped or Construction.Imperative) =>
                Line("I heard you. No.", "J’ai entendu. Non."),
            ("Acknowledge", Construction.Address) when shape.Beats =>
                Line("I heard your apology. My answer is no.", "J’ai entendu vos excuses. Ma réponse est non."),
            ("Acknowledge", Construction.Address or Construction.Question) =>
                Line("You’ve apologised. My answer is no.", "Vous avez présenté vos excuses. Ma réponse est non."),
            ("Acknowledge", Construction.Personal or Construction.Extended) =>
                Line("I hear what you’re saying. I’d rather leave it there.", "J’entends ce que vous dites. Je préfère en rester là."),
            ("Acknowledge", Construction.Courteous or Construction.Qualified) =>
                Line("Thank you for the apology. I must decline.", "Merci pour vos excuses. Je préfère en rester là."),
            _ => null
        };
    }

    // Each set preserves the already settled speech act. A second version
    // is available when the same speaker has just used the first wording.
    private static string? InRegister(SocialDecision decision, SpeechStyle shape, bool french, bool again)
    {
        string Line(string en, string fr) => french ? fr : en;
        var form = shape.Construction;
        bool split = shape.Beats;
        bool relaxed = shape.Contractions;
        bool personal = shape.LeadsWithMe;
        bool seeking = shape.OftenAsks;
        return decision switch
        {
            SocialDecision.Invite => Invite(),
            SocialDecision.Clarify => Clarify(),
            SocialDecision.AskForEvidence => Evidence(),
            SocialDecision.Decline => Decline(),
            SocialDecision.Probe => Probe(),
            SocialDecision.Defer => Defer(),
            SocialDecision.WeighRisk => Risk(),
            _ => null
        };

        string? Invite() => form switch
        {
            Construction.Courteous => again ? Line("Please, continue.", "Je vous en prie, continuez.") :
                Line("Would you care to go on?", "Voudriez-vous poursuivre ?"),
            Construction.Qualified => again ? Line("A little more, perhaps?", "Un peu plus, peut-être ?") :
                Line("Perhaps you could tell me a bit more.", "Vous pourriez peut-être m’en dire un peu plus."),
            Construction.Explanatory => again ? Line("Tell me more, so I can follow.", "Continuez, que je puisse suivre.") :
                Line("Go on, because I want to understand the rest.", "Continuez, parce que je voudrais comprendre la suite."),
            Construction.Paused => again ? Line("And… the rest?", "Et… la suite ?") :
                Line("Go on… I’m listening.", "Continuez… je vous écoute."),
            Construction.Imperative => again ? Line("Carry on.", "Poursuivez.") :
                Line("Tell me the rest.", "Dites-moi la suite."),
            Construction.Inclusive => again ? Line("Where shall we begin?", "Par où commençons-nous ?") :
                Line("Let’s take it from the beginning. What comes first?", "Reprenons depuis le début. Par quoi commençons-nous ?"),
            Construction.Sequence => again ? Line("All right. What comes next?", "Très bien. Et ensuite ?") :
                Line("Start at the beginning. Then go on.", "Commencez par le début. Ensuite, continuez."),
            Construction.Extended => again ? Line("Take your time. I want to hear the whole of it.", "Prenez votre temps. Je voudrais tout entendre.") :
                Line("I’m listening. Which part would you like to tell me about first?", "Je vous écoute. De quoi aimeriez-vous me parler en premier ?"),
            Construction.Conditional => again ? Line("If you like, start there.", "Si vous voulez, commencez par là.") :
                Line("If there’s more, I’d like to hear it.", "Si vous avez autre chose à dire, je vous écoute."),
            Construction.Question => again ? Line("And what else?", "Et quoi d’autre ?") :
                Line("What else can you tell me?", "Que pouvez-vous me dire de plus ?"),
            Construction.Personal when seeking => again ? Line("Can I hear the rest?", "Je peux entendre la suite ?") :
                Line("I’m listening. What else?", "Je vous écoute. Quoi d’autre ?"),
            Construction.Personal => again ? Line("I’m listening.", "Je vous écoute.") :
                Line("I’d like to hear more.", "J’aimerais en savoir plus."),
            Construction.Address when split && personal => again ? Line("I am listening. Tell me more.", "Je vous écoute. Dites-m’en plus.") :
                Line("I want to hear your side. Go on.", "Je veux entendre votre version. Continuez."),
            Construction.Address when split => again ? Line("Go on. What’s on your mind?", "Allez-y. À quoi pensez-vous ?") :
                Line("You have my attention. Where would you start?", "Vous avez toute mon attention. Par où commenceriez-vous ?"),
            Construction.Address => again ? Line("What else did you want to say?", "Quoi d’autre à ajouter ?") :
                Line("What’s on your mind?", "Qu’avez-vous en tête ?"),
            Construction.Conversational => again ? Line("And then?", "Et après ?") :
                Line("So, where shall we start?", "Alors, par où commençons-nous ?"),
            Construction.Clipped => again ? Line("Go on.", "Continuez.") :
                Line("Go ahead.", "Allez-y."),
            Construction.Deliberate => again ? Line("Tell me more. Take your time.", "Dites-m’en plus. Prenez votre temps.") :
                Line("Take your time. Go ahead.", "Prenez votre temps. Allez-y."),
            _ => null
        };

        string? Clarify() => form switch
        {
            Construction.Courteous => again ? Line("Which point, if I may ask?", "Pourriez-vous préciser ?") :
                Line("May I ask which point you mean?", "Puis-je vous demander de quel point il s’agit ?"),
            Construction.Qualified => again ? Line("Perhaps I missed something?", "Quelque chose m’aurait échappé ?") :
                Line("Which part did you have in mind, perhaps?", "Vous pourriez peut-être préciser un peu ?"),
            Construction.Explanatory => again ? Line("Which part? I want to follow.", "Quelle partie ? Je voudrais suivre.") :
                Line("I ask because I want to be clear. Which part?", "Je demande parce que je voudrais comprendre. Quel point ?"),
            Construction.Paused => again ? Line("What… exactly?", "Quoi… exactement ?") :
                Line("Which… which part do you mean?", "Quelle… quelle partie voulez-vous dire ?"),
            Construction.Imperative => again ? Line("Be specific. Which part?", "Précisez. Quel point ?") :
                Line("Tell me, which part?", "Dites-moi, quel point ?"),
            Construction.Inclusive => again ? Line("Where should we start?", "Par où commencer ?") :
                Line("Which point should we take first?", "Quel point devrions-nous reprendre en premier ?"),
            Construction.Sequence => again ? Line("First things first. Which point?", "Commençons par le début. Quel point ?") :
                Line("One thing at a time. Where do you want to start?", "Une chose à la fois. Par où voulez-vous commencer ?"),
            Construction.Extended => again ? Line("Let me put it another way. Which part should I go over?", "Reprenons autrement. Quel point dois-je éclaircir ?") :
                Line("I want to be sure I understand you. Which part are you asking about?", "Je voudrais bien vous comprendre. Sur quel point porte votre question ?"),
            Construction.Conditional => again ? Line("If I’m to explain, where should I start?", "Pour vous répondre, par où commencer ?") :
                Line("If you mean something in particular, what is it?", "Si vous pensez à un point précis, lequel ?"),
            Construction.Question => again ? Line("What’s behind your question?", "Pourquoi cette question ?") :
                Line("What do you want to know, exactly?", "Que voulez-vous savoir, exactement ?"),
            Construction.Personal when seeking => again ? Line("What did I miss?", "Qu’est-ce qui m’échappe ?") :
                Line("Am I missing something?", "Quelque chose m’échappe ?"),
            Construction.Personal => again ? Line("What did I leave unclear?", "Quel point dois-je préciser ?") :
                Line("I’m not following. Which part?", "J’ai du mal à suivre. Quel point ?"),
            Construction.Address when split && personal => again ? Line("I need a little more. Which part?", "Il me faut une précision. Laquelle ?") :
                Line("I want to understand. Which part do you mean?", "Je veux comprendre. Que voulez-vous dire ?"),
            Construction.Address when split => again ? Line("Tell me. What are you getting at?", "Dites-moi. Où voulez-vous en venir ?") :
                Line("You’ll have to narrow it down. Which part?", "Il faudra préciser votre question. Quel point ?"),
            Construction.Address => again ? Line("Which bit are you asking about?", "Vous parlez de quel point ?") :
                Line("What’s the part you’re asking about?", "Sur quel point porte votre question ?"),
            Construction.Conversational => again ? Line("And which part is that?", "Et quelle partie, au juste ?") :
                Line("So, which part did you mean?", "Alors, que voulez-vous dire ?"),
            Construction.Clipped => again ? Line("Which bit?", "Quel point ?") : Line("Meaning what?", "C’est-à-dire ?"),
            Construction.Deliberate => again ? Line("One point. Which one?", "Un point. Lequel ?") :
                Line("Just a moment. What needs explaining?", "Un instant. Que faut-il expliquer ?"),
            _ => null
        };

        string? Evidence() => form switch
        {
            Construction.Courteous => again ? Line("May I ask what led you to that view?", "Puis-je vous demander pourquoi ?") :
                Line("May I ask what grounds you have for that?", "Voudriez-vous bien me donner vos raisons ?"),
            Construction.Qualified => again ? Line("Some evidence, perhaps?", "Une preuve, peut-être ?") :
                Line("How did you find out, if I may ask?", "Comment le savez-vous, si je peux me permettre ?"),
            Construction.Explanatory => again ? Line("What led you there? I want to follow your reasoning.", "D’où vient cette idée ? Je voudrais suivre votre raisonnement.") :
                Line("I ask because I want to understand the reasoning. What led you to it?", "Je demande parce que je veux comprendre le raisonnement. Sur quoi repose-t-il ?"),
            Construction.Paused => again ? Line("And… the evidence?", "Et… la preuve ?") :
                Line("How… how do you know?", "Comment… comment le savez-vous ?"),
            Construction.Imperative => again ? Line("Give me an example. What supports it?", "Donnez-moi un exemple. Quelle est la preuve ?") :
                Line("Tell me, what have you got to go on?", "Dites-moi, sur quoi vous fondez-vous ?"),
            Construction.Inclusive => again ? Line("What can we check together?", "Que pouvons-nous vérifier ensemble ?") :
                Line("What evidence do we have? What can we check?", "De quelles preuves disposons-nous ? Que pouvons-nous vérifier ?"),
            Construction.Sequence => again ? Line("First, the facts. What have you got?", "Les faits d’abord. Qu’avez-vous ?") :
                Line("Go back a step. What led you there?", "Revenez un peu en arrière. Sur quoi vous appuyez-vous ?"),
            Construction.Extended => again ? Line("I’d like to follow your reasoning. What did you start from?", "J’aimerais suivre votre raisonnement. Quel en était le point de départ ?") :
                Line("There’s one thing I’d like to understand. How did you reach that conclusion?", "Il y a un point que j’aimerais comprendre. Comment expliquer cette conclusion ?"),
            Construction.Conditional => again ? Line("If you have an example, can I see it?", "Si vous avez un exemple, lequel ?") :
                Line("If you’re sure of that, what’s the evidence?", "Si vous en avez la certitude, quelles sont les preuves ?"),
            Construction.Question => again ? Line("How can you tell?", "À quoi le voyez-vous ?") :
                Line("How do you know for sure?", "Comment en avoir la certitude ?"),
            Construction.Personal when seeking => again ? Line("How can I check that?", "Comment puis-je vérifier ça ?") :
                Line("What have I got to go on?", "Sur quoi puis-je m’appuyer ?"),
            Construction.Personal => again ? Line("What can you show me?", "Que pouvez-vous me montrer ?") :
                Line("I’m wondering, what makes you think so?", "Je me demande, qu’est-ce qui vous fait penser cela ?"),
            Construction.Address when split && personal => again ? Line("I need your reasons. What are they?", "Je veux connaître vos raisons. Quelles sont-elles ?") :
                Line("I want the facts. What can you tell me?", "Je veux les faits. Que pouvez-vous me dire ?"),
            Construction.Address when split => again ? Line("You tell me. Why do you think so?", "À vous de me dire. Pourquoi le pensez-vous ?") :
                Line("Be specific. What are you basing that on?", "Précisez. Sur quoi vous fondez-vous ?"),
            Construction.Address => again ? Line("What’s your evidence?", "Quelles sont vos preuves ?") :
                Line("What’ve you got to back that up?", "Sur quoi vous appuyez-vous pour dire ça ?"),
            Construction.Conversational => again ? Line("Well, what backs that up?", "Eh bien, qu’est-ce qui le prouve ?") :
                Line("So, how did you get there?", "Alors, comment expliquer cette conclusion ?"),
            Construction.Clipped => again ? Line("Any proof?", "Une preuve ?") : Line("On what grounds?", "Sur quelle base ?"),
            Construction.Deliberate => again ? Line("One detail. What supports that?", "Une précision. Qu’est-ce qui l’étaye ?") :
                Line("Wait. What can be verified?", "Attendez. Que peut-on vérifier ?"),
            _ => null
        };

        string? Decline() => form switch
        {
            Construction.Courteous => Line("No, thank you. I must decline.", "Non, merci. Je préfère refuser."),
            Construction.Qualified or Construction.Paused => Line("No… I’d rather leave it there.", "Non… je préfère en rester là."),
            Construction.Imperative => Line("No. Drop it.", "Non. Laissez tomber."),
            Construction.Clipped => again ? Line("No.", "Non.") : Line("No. That’s it.", "Non. C’est tout."),
            Construction.Sequence => Line("No. This ends here.", "Non. On en reste là."),
            Construction.Deliberate => Line("No. I prefer to end it here.", "Non. Je préfère arrêter là."),
            Construction.Inclusive => Line("No. Let’s leave it at that.", "Non. Restons-en là."),
            Construction.Personal => Line("No. I don’t want to.", "Non. Je n’en ai pas envie."),
            Construction.Address => relaxed ? Line("No. That’s your answer.", "Non. Vous avez ma réponse.") :
                Line("No. You have my answer.", "Non. Vous avez ma réponse."),
            Construction.Conversational => Line("Well, no. Let’s stop there.", "Eh bien, non. Restons-en là."),
            Construction.Extended or Construction.Explanatory => Line("No. I don’t wish to take the matter any further.", "Non. Je ne souhaite pas poursuivre cette discussion."),
            Construction.Question => Line("No. That’s final.", "Non. Ma réponse est définitive."),
            _ => null
        };

        string? Probe() => form switch
        {
            Construction.Clipped => Line("What do I know, then?", "Que sais-je, alors ?"),
            Construction.Inclusive => Line("What do you think we both know?", "Qu’est-ce que nous savons tous les deux, selon vous ?"),
            Construction.Extended => Line("Before I answer, what do you imagine I already know?", "Avant de répondre, qu’est-ce que je sais déjà, selon vous ?"),
            Construction.Personal => Line("How much do you think I know?", "Que sais-je, à votre avis ?"),
            Construction.Courteous => Line("May I ask what you imagine I already know?", "Puis-je vous demander ce que je sais déjà, selon vous ?"),
            Construction.Address => Line("You tell me. What do you think I know?", "Dites-moi. Que pensez-vous que je sache ?"),
            Construction.Conversational => Line("So, what do you think I know?", "Alors, que pensez-vous que je sache ?"),
            _ => null
        };

        string? Defer() => form switch
        {
            Construction.Clipped => Line("Not now.", "Pas maintenant."),
            Construction.Courteous => Line("I would prefer to keep that to myself.", "Je préférerais garder cela pour moi."),
            Construction.Personal => Line("I’d rather not say.", "Je préfère ne pas répondre."),
            Construction.Inclusive => Line("Let’s leave it for now.", "Laissons cela de côté pour le moment."),
            _ => null
        };

        string? Risk() => form switch
        {
            Construction.Clipped => Line("What’s the risk?", "Quel risque ?"),
            Construction.Inclusive => Line("What risks would we be taking?", "Quels risques prendrions-nous ?"),
            Construction.Address => Line("What risks do you see?", "Quels risques voyez-vous ?"),
            Construction.Personal => Line("What risk am I missing?", "Quel risque m’échappe ?"),
            _ => null
        };
    }
}
