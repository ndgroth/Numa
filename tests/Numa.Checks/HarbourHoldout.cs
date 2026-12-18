namespace Numa.Checks;

// Independent wording for the same harbour goals, fixed before the first run.
internal static class HarbourHoldout
{
    internal static readonly UnseenIntentCorpus.Case[] Cases =
    [
        new("Open the east shutter, please.", "Ouvre le volet est, s'il te plaît.", "east"),
        new("I'd like to open the west shutter.", "Je voudrais ouvrir le volet ouest.", "west"),
        new("I read the pilot's letter.", "Je lis la lettre du pilote.", "pilot"),
        new("Read the letter from the captain.", "Lis la lettre du capitaine.", "captain"),
        new("Check the tide chart.", "Consulte la table des marées.", "tides"),
        new("I inspect the harbour seal.", "J'examine le sceau du port.", "seal"),
        new("I want to read the departure board.", "Je veux lire le tableau des départs.", "board"),
        new("I examine the brass compass.", "J'examine la boussole en laiton.", "compass"),
        new("I count the empty berths.", "Je compte les places libres.", "count"),
        new("Ring the bell.", "Sonne la cloche.", "bell"),
        new("Please close the logbook.", "Ferme le registre, s'il te plaît.", "close"),
        new("I want to follow Ada.", "Je veux suivre Ada.", "follow-ada"),
        new("Follow Nina, please.", "Suis Nina, s'il te plaît.", "follow-nina"),
        new("Go into the warehouse.", "Entre dans l'entrepôt.", "warehouse"),
        new("I check the ferry schedule.", "Je vérifie les horaires du bac.", "schedule"),
        new("Look closely at the ferry ticket.", "Regarde de près le billet du bac.", "ticket"),
        new("I'd like to read the weather report.", "Je voudrais lire le bulletin météo.", "weather"),
        new("Take the ivory counter off the desk.", "Prends le jeton ivoire sur le bureau.", "take-ivory"),
        new("Pick up the copper counter.", "Ramasse le jeton de cuivre.", "take-copper"),
        new("I take the whistle off the shelf.", "Je retire le sifflet de l'étagère.", "take-whistle"),
        new("I take the ribbon from the desk.", "Je prends le ruban sur le bureau.", "take-ribbon"),
        new("I put it in my bag.", "Je le mets dans mon sac.", "bag-ribbon", "ribbon"),
        new("I slip the whistle into my pocket.", "Je glisse le sifflet dans ma poche.", "pocket-whistle", "whistle"),
        new("Place it on the shelf.", "Pose-le sur l'étagère.", "shelf-ivory", "ivory"),
        new("I set the whistle on the desk.", "Je pose le sifflet sur le bureau.", "desk-whistle", "whistle"),
        new("Take the ribbon out of my bag.", "Sors le ruban de mon sac.", "free-ribbon", "bag"),
        new("I hand the whistle to Nina.", "Je remets le sifflet à Nina.", "give-nina", "whistle"),
        new("Give Ada the ribbon.", "Donne le ruban à Ada.", "give-ada", "ribbon"),
        new("Wait 7 minutes.", "Attends 7 minutes.", "wait-seven"),
        new("I wait thirteen minutes.", "J'attends treize minutes.", "wait-thirteen"),

        new("I read one of the letters.", "Je lis l'une des lettres.", Ambiguous:true),
        new("Open a shutter.", "Ouvre un volet.", Ambiguous:true),
        new("Follow one of them.", "Suis l'une des deux.", Ambiguous:true),
        new("Pick up a counter from the desk.", "Ramasse un jeton sur le bureau.", Ambiguous:true),
        new("I want to examine it.", "Je veux l'examiner.", Ambiguous:true),
        new("Give the whistle to her.", "Donne-lui le sifflet.", Setup:"whistle", Ambiguous:true),
        new("I put the ribbon away.", "Je range le ruban.", Setup:"ribbon", Ambiguous:true),
        new("Which letter should I read, the pilot's or the captain's?", "Quelle lettre dois-je lire, celle du pilote ou celle du capitaine ?", Ambiguous:true),
        new("Should I follow Ada or Nina?", "Dois-je suivre Ada ou Nina ?", Ambiguous:true),
        new("Open the east shutter or the west one.", "Ouvre le volet est ou le volet ouest.", Ambiguous:true),

        new("Do not ring the harbour bell.", "Ne sonne pas la cloche du port."),
        new("I read Nina's letter.", "Je lis la lettre de Nina."),
        new("I take the silver counter.", "Je prends le jeton en argent."),
        new("I put the whistle in Ada's pocket.", "Je mets le sifflet dans la poche d'Ada.", Setup:"whistle"),
        new("Give the ribbon to Léon.", "Donne le ruban à Léon.", Setup:"ribbon"),
        new("I close the logbook if Nina agrees.", "Je ferme le registre si Nina est d'accord."),
        new("I take the copper counter from the shelf.", "Je prends le jeton de cuivre sur l'étagère."),
        new("Follow Nina and lock the door.", "Suis Nina et ferme la porte à clé."),
        new("I read the train schedule.", "Je lis les horaires du train."),
        new("I open the east shutter with a hammer.", "J'ouvre le volet est avec un marteau.")
    ];
}
