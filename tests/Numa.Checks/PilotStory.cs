using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// Deliberately isolated from the catalogue. Both languages follow the same
// causal route, with the intended option in alternating positions.
internal static class PilotStory
{
    internal sealed record Beat(string Scene,string Command,string Label,string Outcome,string Alternative,string OtherOutcome);
    internal static Beat[] Beats(bool french) => french ? [
        new("La pluie a vidé le quai. Une valise bleue et un sac brun attendent sous le banc.","Je regarde de près la valise bleue.","Examiner la valise bleue","Je me penche sur la valise bleue sans la toucher.","Examiner le sac brun","Je regarde le sac brun."),
        new("Une étiquette pend à la poignée de la valise. Une adresse figure au dos.","Je lis ce qui est écrit au dos de l’étiquette.","Lire le dos de l’étiquette","Je lis au dos de l’étiquette le nom de la rue du Port.","Lire le numéro du quai","Je lis le numéro du quai."),
        new("Le dernier bus pour la rue du Port part dans dix minutes. Le bureau des objets trouvés est ouvert.","Je vais à pied au bureau des objets trouvés.","Marcher jusqu’au bureau des objets trouvés","Je rejoins à pied le bureau des objets trouvés.","Attendre le bus","Je reste sur le quai."),
        new("Sur le comptoir, une sonnette de cuivre tient compagnie à un registre fermé.","Je fais sonner une seule fois la sonnette.","Appuyer une fois sur la sonnette","Je presse une seule fois le bouton de la sonnette.","Ouvrir le registre","Je soulève la couverture du registre."),
        new("Une employée arrive avec une fiche et un crayon. Elle attend une description.","Je lui décris la valise bleue.","Décrire la valise bleue à l’employée","Je décris à l’employée la valise bleue et son étiquette.","Décrire le sac brun à l’employée","Je lui décris le sac brun."),
        new("Elle me tend la fiche. Les deux cases permettent de préciser le lieu et l’heure.","J’indique sur la fiche où se trouve la valise.","Inscrire le lieu sur la fiche","Je note sur la fiche que la valise se trouve sous le banc.","Inscrire l’heure sur la fiche","Je note l’heure sur la fiche."),
        new("L’employée réclame la fiche. Le crayon est encore dans ma main droite.","Je lui rends la fiche.","Rendre la fiche à l’employée","Je rends la fiche à l’employée en gardant le crayon.","Rendre le crayon à l’employée","Je lui rends le crayon."),
        new("Un pot vide attend sur le comptoir. Des crayons dépassent d’une tasse.","Je mets le crayon dans le pot vide.","Déposer le crayon dans le pot vide","Je dépose le crayon dans le pot vide.","Déposer le crayon dans la tasse","Je le glisse dans la tasse."),
        new("Par la fenêtre du bureau, je distingue le banc et le panneau des départs.","Je regarde le banc par la fenêtre.","Observer le banc par la fenêtre","À travers la vitre, je distingue encore la valise sous le banc.","Observer le panneau des départs","Je regarde les horaires."),
        new("L’employée me propose de lui montrer le banc. La porte donne sur le quai.","Je l’accompagne jusqu’au banc.","Accompagner l’employée au banc","Je marche avec l’employée jusqu’au banc.","Rester au bureau","Je reste près du comptoir."),
        new("Elle compare ma fiche aux deux bagages. La pluie a cessé.","Je montre la valise bleue du doigt.","Désigner la valise bleue","Je désigne du doigt la valise bleue sous le banc.","Désigner le sac brun","Je lui montre le sac brun."),
        new("L’employée prend la valise. Le bus de la rue du Port ouvre ses portes.","Je monte dans le bus.","Monter dans le bus","Je monte dans le bus de la rue du Port.","Attendre sur le quai","Je laisse partir le bus.")
    ] : [
        new("Rain has cleared the platform. A blue case and a brown bag sit under the bench.","I take a closer look at the blue case.","Examine the blue case","I bend over the blue case without touching it.","Examine the brown bag","I look at the brown bag."),
        new("A tag hangs from the handle of the case. An address is on the back.","I read what is on the back of the tag.","Read the back of the tag","I read the street name on the back of the tag. Harbour Road.","Read the platform number","I read the platform number."),
        new("The last bus to Harbour Road leaves in ten minutes. The lost property office is open.","I head to the lost property office on foot.","Walk to the lost property office","I walk across to the lost property office.","Wait for the bus","I stay on the platform."),
        new("A brass bell sits beside a closed register on the counter.","I ring the bell just once.","Press the bell once","I press the button on the bell once.","Open the register","I lift the cover of the register."),
        new("A clerk appears with a form and a pencil. She waits for a description.","I tell her what the blue case looks like.","Describe the blue case to the clerk","I describe the blue case and its tag to the clerk.","Describe the brown bag to the clerk","I describe the brown bag to her."),
        new("She hands me the form. It has spaces for the location and time.","I write down where the case is on the form.","Enter the location on the form","I write on the form that the case is under the bench.","Enter the time on the form","I write down the time."),
        new("The clerk asks for the form back. The pencil is still in my right hand.","I hand the form back to her.","Return the form to the clerk","I give the form back to the clerk and keep the pencil.","Return the pencil to the clerk","I give her the pencil."),
        new("An empty jar stands on the counter. Several pencils stick out of a cup.","I put the pencil into the empty jar.","Place the pencil in the empty jar","I drop the pencil into the empty jar.","Place the pencil in the cup","I put it in the cup."),
        new("Through the office window I can see the bench and the departure board.","I look through the window at the bench.","Observe the bench through the window","Through the glass I can still see the case under the bench.","Observe the departure board","I look at the timetable."),
        new("The clerk asks me to show her the bench. The door opens onto the platform.","I go with her to the bench.","Accompany the clerk to the bench","I walk with the clerk to the bench.","Stay in the office","I stay by the counter."),
        new("She compares my form with the two pieces of luggage. The rain has stopped.","I point out the blue case.","Indicate the blue case","I point to the blue case under the bench.","Indicate the brown bag","I show her the brown bag."),
        new("The clerk takes the case. The Harbour Road bus opens its doors.","I get on the bus.","Board the bus","I board the bus for Harbour Road.","Wait on the platform","I let the bus go.")
    ];

    internal static PublishedBook Edition(bool fr)
    {
        var beats=Beats(fr);
        var scenes=beats.Select((b,i)=>{
            var advance=new StoryAction {Id="advance",Label=b.Label,Passage=b.Outcome,To=i==beats.Length-1?"home":$"stop-{i+1}"};
            var other=new StoryAction {Id="other",Label=b.Alternative,Passage=b.OtherOutcome,To="stay"};
            return new Scene { Id=$"stop-{i}",Chapter=1+i/4,Title=fr?"Correspondance":"Connection",
                Location=fr?"Gare":"Station",ViewpointName="Alix",Passage=b.Scene,
                Actions=i%2==0 ? [advance,other] : [other,advance] };
        }).ToList();
        scenes.Add(new(){Id="home",Chapter=4,Title=fr?"Le retour":"Home",Location=fr?"Bus":"Bus",ViewpointName="Alix",
            Passage=fr?"La gare disparaît au premier virage.":"The station disappears at the first corner.",Ending=true});
        scenes.Add(new(){Id="stay",Chapter=4,Title=fr?"Un autre soir":"Another evening",Location=fr?"Gare":"Station",
            ViewpointName="Alix",Passage=fr?"La nuit tombe sur la gare.":"Night comes to the station.",Ending=true});
        var book=new BookEdition {Id=fr?"connection-fr":"connection-en",Edition="1.0",FormatVersion=fr?2:12,Title=scenes[0].Title,
            StartScene=scenes[0].Id,Scenes=scenes,Author="Numa",Description=scenes[0].Title,Cover="cover.png",IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense=fr?"Présent":"Present",Perspective=fr?"Première personne":"First person",Tone=fr?"Sobre":"Plain"}};
        book.Validate();
        return new(book,new(),"synthetic-connection",new Dictionary<string,string>());
    }
}
