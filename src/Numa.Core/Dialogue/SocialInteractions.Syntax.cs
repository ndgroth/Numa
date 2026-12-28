namespace Numa.Core;

internal static partial class SocialInteractions
{
    // One speech act, several grammatical constructions. None supplies
    // a name, an opinion of the speaker, a fact, a promise or consent.
    private static string? StructuredLine(SocialDecision decision, SentenceForm rhythm, bool french)
    {
        string L(string english, string translated) => french ? translated : english;
        return (decision, rhythm.Form) switch
        {
            (SocialDecision.AskForEvidence, ReplySyntax.Concise) => L("What proof?", "Quelles preuves ?"),
            (SocialDecision.AskForEvidence, ReplySyntax.Personal) => rhythm.Short
                ? L("What can you show me?", "Que pouvez-vous me montrer ?")
                : L("I’d like to know what you’re going on.", "J’aimerais savoir sur quoi vous vous fondez."),
            (SocialDecision.AskForEvidence, ReplySyntax.Address) =>
                L("You tell me. What supports that?", "À vous de me dire. Sur quoi vous appuyez-vous ?"),
            (SocialDecision.AskForEvidence, ReplySyntax.Sequential) =>
                L("And how did you come to that conclusion?", "Et comment expliquer cette conclusion ?"),
            (SocialDecision.AskForEvidence, ReplySyntax.Direct) => rhythm.Separate
                ? L("Be specific. What evidence do you have?", "Précisez. Quelles preuves avez-vous ?")
                : L("Tell me what you’re basing that on.", "Dites-moi sur quoi vous vous fondez."),
            (SocialDecision.AskForEvidence, ReplySyntax.Reasoned) =>
                L("How did you get there? I’d like to follow your reasoning.", "Comment expliquer cette conclusion ? J’aimerais suivre votre raisonnement."),
            (SocialDecision.AskForEvidence, ReplySyntax.Courteous) =>
                L("Would you care to give your reasons?", "Voudriez-vous me donner vos raisons ?"),
            (SocialDecision.AskForEvidence, ReplySyntax.Tentative) =>
                L("Could you give me an example, perhaps?", "Vous pourriez peut-être me donner un exemple ?"),
            (SocialDecision.AskForEvidence, ReplySyntax.Inquiring) =>
                L("How do you know? What convinced you?", "Comment le savez-vous ? Quelle est votre preuve ?"),
            (SocialDecision.AskForEvidence, ReplySyntax.Practical) =>
                L("What can we check?", "Qu’est-ce qu’on peut vérifier ?"),
            (SocialDecision.AskForEvidence, ReplySyntax.Precise) =>
                L("Which fact led you to that conclusion?", "Quel fait permet cette conclusion ?"),
            (SocialDecision.Invite, ReplySyntax.Concise) => L("Go on.", "Continuez."),
            (SocialDecision.Invite, ReplySyntax.Address) => L("You can start wherever you like.", "Commencez où vous voulez."),
            (SocialDecision.Invite, ReplySyntax.Personal) => rhythm.Question
                ? L("I’m listening. Where shall we begin?", "Je vous écoute. Par où commençons-nous ?")
                : L("I’d like to hear the rest.", "J’aimerais entendre la suite."),
            (SocialDecision.Invite, ReplySyntax.Direct) => L("Start at the beginning.", "Reprenez depuis le début."),
            (SocialDecision.Invite, ReplySyntax.Reasoned) =>
                L("Take me through it from the beginning, so I can follow.", "Reprenez depuis le début pour que je puisse suivre."),
            (SocialDecision.Invite, ReplySyntax.Sequential) => L("And then? Tell me more.", "Et ensuite ? Racontez-moi."),
            (SocialDecision.Invite, ReplySyntax.Practical) => L("Start with what needs doing.", "Commencez par ce qu’il faut faire."),
            (SocialDecision.Invite, ReplySyntax.Courteous) => L("Please, go ahead.", "Je vous en prie, continuez."),
            (SocialDecision.Invite, ReplySyntax.Inquiring) => L("What else can you tell me?", "Que pouvez-vous me dire de plus ?"),
            (SocialDecision.Invite, ReplySyntax.Precise) => L("Tell me exactly what you have in mind.", "Dites-moi exactement ce que vous avez en tête."),
            (SocialDecision.Invite, ReplySyntax.Tentative) => L("Would you like to say a little more?", "Vous aimeriez en dire un peu plus ?"),
            (SocialDecision.Clarify, ReplySyntax.Personal) => L("I’m not sure I follow. Which part?", "J’ai du mal à suivre. Quel passage ?"),
            (SocialDecision.Clarify, ReplySyntax.Concise) => L("Which part?", "Quel passage ?"),
            (SocialDecision.Clarify, ReplySyntax.Reasoned) => L("What would you like me to go over again?", "Que voulez-vous que je reprenne ?"),
            (SocialDecision.Clarify, ReplySyntax.Direct) => L("Tell me which part you mean.", "Précisez le point qui vous intéresse."),
            (SocialDecision.Clarify, ReplySyntax.Practical) => L("Where should I start?", "Par où commencer ?"),
            (SocialDecision.Clarify, ReplySyntax.Courteous) => L("Which point would you like me to clarify?", "Quel point souhaitez-vous éclaircir ?"),
            (SocialDecision.Clarify, ReplySyntax.Inquiring) => L("What are you wondering about?", "Qu’est-ce qui vous intrigue ?"),
            (SocialDecision.Decline, ReplySyntax.Direct) => L("No. Leave it there.", "Non. Restons-en là."),
            (SocialDecision.Decline, ReplySyntax.Personal) => L("No. I’d rather stop here.", "Non. Je préfère en rester là."),
            (SocialDecision.Decline, ReplySyntax.Concise) => L("No.", "Non."),
            (SocialDecision.Decline, ReplySyntax.Reasoned) => L("No. I don’t want to take this any further.", "Non. Je ne veux pas aller plus loin."),
            _ => null
        };
    }
}
