namespace Numa.Checks;

// Written on 2026-12-17 before running the resolver. Independent starting
// states are described by Setup. Only the original request is sent to Numa.
internal static class UnseenIntentCorpus
{
    internal sealed record Case(string English, string French, string? Goal = null,
        string Setup = "office", bool Ambiguous = false);

    internal static readonly Case[] Cases =
    [
        new("I'd like to read the tide chart.", "Je voudrais lire la table des marées.", "tides"),
        new("Examine the harbour seal, please.", "Je veux examiner le sceau du port.", "seal"),
        new("I open the east shutter.", "J'ouvre le volet est.", "east"),
        new("Please open the west shutter.", "Ouvre le volet ouest, s'il te plaît.", "west"),
        new("I read what is written on the departure board.", "Je lis le tableau des départs.", "board"),
        new("Take a closer look at the brass compass.", "Je regarde de près la boussole en laiton.", "compass"),
        new("I want to count the empty berths.", "Je voudrais compter les places libres.", "count"),
        new("I'd like to ring the harbour bell.", "Je veux sonner la cloche du port.", "bell"),
        new("I close the logbook.", "Je ferme le registre.", "close"),
        new("Please read the pilot's letter.", "Je voudrais lire la lettre du pilote.", "pilot"),
        new("I want to read the captain's letter.", "Je veux lire la lettre du capitaine.", "captain"),
        new("I'd like to follow Ada.", "Je voudrais suivre Ada.", "follow-ada"),
        new("I follow Nina.", "Je suis Nina.", "follow-nina"),
        new("I walk into the warehouse.", "Je vais à pied dans l'entrepôt.", "warehouse"),
        new("I want to check the ferry schedule.", "Je veux vérifier les horaires du bac.", "schedule"),
        new("I pick up the ivory counter from the desk.", "Je ramasse le jeton ivoire sur le bureau.", "take-ivory"),
        new("I take the copper counter.", "Je prends le jeton de cuivre.", "take-copper"),
        new("Pick up the whistle from the shelf.", "Je prends le sifflet sur l'étagère.", "take-whistle"),
        new("I pick up the ribbon.", "Je ramasse le ruban.", "take-ribbon"),
        new("I stow the ribbon in my bag.", "Je range le ruban dans mon sac.", "bag-ribbon", "ribbon"),
        new("Put it in my pocket.", "Je le range dans ma poche.", "pocket-whistle", "whistle"),
        new("I put the ivory counter on the shelf.", "Je pose le jeton ivoire sur l'étagère.", "shelf-ivory", "ivory"),
        new("I place it on the desk.", "Je le dépose sur le bureau.", "desk-whistle", "whistle"),
        new("I pull the ribbon out of my bag.", "Je sors le ruban de mon sac.", "free-ribbon", "bag"),
        new("Give the whistle to Nina.", "Je donne le sifflet à Nina.", "give-nina", "whistle"),
        new("I give the ribbon to Ada.", "Je donne le ruban à Ada.", "give-ada", "ribbon"),
        new("I wait for seven minutes.", "J'attends sept minutes.", "wait-seven"),
        new("Wait 13 minutes.", "Attendre 13 minutes.", "wait-thirteen"),
        new("I'd like to examine the ferry ticket.", "Je voudrais examiner le billet du bac.", "ticket"),
        new("I read the weather report.", "Je lis le bulletin météo.", "weather"),

        new("Please read the letter.", "Je voudrais lire la lettre.", Ambiguous:true),
        new("I open the shutter.", "J'ouvre le volet.", Ambiguous:true),
        new("I'd like to follow her.", "Je voudrais la suivre.", Ambiguous:true),
        new("Take the counter.", "Je prends le jeton.", Ambiguous:true),
        new("The west one, please.", "Celui de l'ouest, s'il te plaît.", Ambiguous:true),
        new("Read it.", "Je veux le lire.", Ambiguous:true),
        new("Can I open the east shutter?", "Puis-je ouvrir le volet est ?", Ambiguous:true),
        new("The third one, please.", "La troisième, s'il te plaît.", Ambiguous:true),
        new("Give her the ribbon.", "Je lui donne le ruban.", Setup:"ribbon", Ambiguous:true),
        new("Read the weather report, no, I meant read the tide chart.", "Lire le bulletin météo, non, je voulais dire lire la table des marées.", Ambiguous:true),

        new("Don't read the captain's letter.", "Ne lis pas la lettre du capitaine."),
        new("I open the north shutter.", "J'ouvre le volet nord."),
        new("I take the green counter from the desk.", "Je prends le jeton vert sur le bureau."),
        new("I put the ribbon in Nina's bag.", "Je mets le ruban dans le sac de Nina.", Setup:"ribbon"),
        new("Give the whistle to Jules.", "Je donne le sifflet à Jules.", Setup:"whistle"),
        new("Read the pilot's letter without looking at it.", "Lire la lettre du pilote sans la regarder."),
        new("Follow Ada if the ferry has already left.", "Suivre Ada si le bac est déjà parti."),
        new("Close the logbook then burn the tide chart.", "Fermer le registre puis brûler la table des marées."),
        new("Take the ribbon from my pocket.", "Je retire le ruban de ma poche.", Setup:"bag"),
        new("I open the west shutter with a crowbar.", "J'ouvre le volet ouest avec un pied-de-biche.")
    ];
}
