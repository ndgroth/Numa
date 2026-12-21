using Numa.Core;

namespace Numa.Checks;

// The same setting for both languages. These are canonical commands and their
// effects, not aliases derived from the probe sentences.
internal static class UnseenIntentHarbour
{
    internal static BookEdition Edition(bool french, StoryCalendar? calendar = null)
    {
        string L(string en, string fr) => french ? fr : en;
        var desk = L("desk", "bureau");
        var shelf = L("shelf", "étagère");
        var office = new Scene
        {
            Id="office", Title=L("Between sailings","Entre deux traversées"),
            Location=L("Harbour office","Capitainerie"), ViewpointName="Alix",
            Passage=L("Ada and Nina wait by the east and west shutters. The captain and pilot have each left a letter. " +
                "The open logbook lies between the harbour seal and a brass compass. A ferry ticket holds my place. " +
                "The departure board above the bell carries the tide chart, weather report and ferry schedule. " +
                "I can see the empty berths from here. Outside, a path leads to the warehouse.",
                "Ada et Nina attendent devant les volets est et ouest. Le capitaine et le pilote ont chacun laissé une lettre. " +
                "Le registre est ouvert entre le sceau du port et une boussole en laiton. Un billet du bac me sert de marque-page. " +
                "Le tableau des départs au-dessus de la cloche affiche la table des marées, le bulletin météo et les horaires du bac. " +
                "Je vois les places libres d'ici. Dehors, un chemin mène à l'entrepôt."),
            People=[new() { Id="ada", Name="Ada" }, new() { Id="nina", Name="Nina" }],
            Surfaces=[desk,shelf], Containers=[L("pocket","poche"),L("bag","sac")],
            InitialPlacements=[
                new("ivory",L("ivory counter","jeton ivoire"),desk),
                new("copper",L("copper counter","jeton de cuivre"),desk),
                new("whistle",L("whistle","sifflet"),shelf),
                new("ribbon",L("ribbon","ruban"),desk)
            ]
        };
        var book = new BookEdition
        {
            Id=french ? "harbour-fr" : "harbour-en", Edition="1.0", FormatVersion=25,
            Title=office.Title, Description=office.Location, Author="Numa", Cover="cover.png", StartScene=office.Id,
            NarrativeStyle=new() { Tense=L("Present","Présent"), Perspective=L("First person","Première personne"), Tone=L("Plain","Sobre") },
            AllowIncidentalItems=true, IncidentalPolicy=new(), Calendar=calendar,
            Scenes=[office, new() { Id="warehouse", Title=L("Storage","Stockage"), Location=L("Warehouse","Entrepôt"),
                Passage=L("I smell tar and salt.","Je sens le goudron et le sel."), Ending=true }]
        };
        void Act(string id, string label, string result, string? to = null)
        {
            book.Facts.Add(new() { Id="seen-" + id, Kind="knowledge", Label=result });
            office.Actions.Add(new() { Id=id, Label=label, Passage=result, Add=["seen-" + id], Minutes=1, To=to });
        }
        Act("east", L("Open the east shutter","Ouvrir le volet est"), L("The east latch gives.","Le loquet est cède."));
        Act("west", L("Open the west shutter","Ouvrir le volet ouest"), L("The west hinge squeals.","La charnière ouest grince."));
        Act("pilot", L("Read the pilot's letter","Lire la lettre du pilote"), L("The pilot wants a new berth.","Le pilote veut une autre place."));
        Act("captain", L("Read the captain's letter","Lire la lettre du capitaine"), L("The captain has signed in pencil.","Le capitaine a signé au crayon."));
        Act("tides", L("Read the tide chart","Lire la table des marées"), L("High water is at noon.","La mer sera haute à midi."));
        Act("seal", L("Examine the harbour seal","Examiner le sceau du port"), L("The anchor is chipped.","L'ancre est ébréchée."));
        Act("board", L("Read the departure board","Lire le tableau des départs"), L("I see two cancellations.","Je vois deux annulations."));
        Act("compass", L("Examine the brass compass","Examiner la boussole en laiton"), L("The glass is cracked.","Le verre est fêlé."));
        Act("count", L("Count the empty berths","Compter les places libres"), L("I count five.","J'en compte cinq."));
        Act("bell", L("Ring the harbour bell","Sonner la cloche du port"), L("A gull takes flight.","Une mouette s'envole."));
        Act("close", L("Close the logbook","Fermer le registre"), L("The covers meet.","Les pages se referment."));
        Act("follow-ada", L("Follow Ada","Suivre Ada"), L("I follow Ada to the door.","Je suis Ada jusqu'à la porte."));
        Act("follow-nina", L("Follow Nina","Suivre Nina"), L("I follow Nina to the window.","Je suis Nina jusqu'à la fenêtre."));
        Act("warehouse", L("Walk into the warehouse","Entrer dans l'entrepôt à pied"), L("I step inside.","Je franchis le seuil."), "warehouse");
        Act("schedule", L("Check the ferry schedule","Vérifier les horaires du bac"), L("The crossing takes an hour.","La traversée dure une heure."));
        Act("ticket", L("Examine the ferry ticket","Examiner le billet du bac"), L("One corner is torn.","Un coin est déchiré."));
        Act("weather", L("Read the weather report","Lire le bulletin météo"), L("Fog is expected.","On prévoit du brouillard."));
        return book;
    }
}
