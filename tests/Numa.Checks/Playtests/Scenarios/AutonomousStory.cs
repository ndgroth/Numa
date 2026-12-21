using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// The actor receives the goal, the currently displayed passage and its own
// recent decisions. No validator predicates, action IDs or future passages.
internal static class AutonomousStory
{
    internal static string Goal(bool fr,bool east) => (fr,east) switch
    {
        (true,true)=>"Fais parvenir le colis au moulin avant la fin de la journée. Il faut une preuve de dépôt.",
        (true,false)=>"Envoie le colis au phare et obtiens une preuve de dépôt.",
        (false,true)=>"Get the parcel to the mill by the end of the day and obtain a receipt.",
        _=>"Send the parcel to the lighthouse and obtain a receipt."
    };

    internal static PublishedBook Edition(bool fr)
    {
        string S(string en,string french)=>fr?french:en;
        StoryAction Act(string id,string label,string result,string to,string? flag=null,string? needs=null)=>
            new(){Id=id,Label=label,Passage=result,To=to,Add=flag==null?[]:[flag],Requires=needs==null?[]:[needs]};
        Scene Room(string id,int chapter,string title,string text,params StoryAction[] actions)=>new()
        {
            Id=id,Chapter=chapter,Title=title,Location=title,ViewpointName="Camille",
            Passage=text,Actions=[..actions],Ending=actions.Length==0
        };
        var book=new BookEdition
        {
            Id=fr?"estuaire":"estuary",Edition="1.0",FormatVersion=12,Title=S("Last dispatch","Dernier départ"),
            Author="Fixture",Cover="cover.png",Description="A journey.",StartScene="office",IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense=S("Present","Présent"),Perspective=S("First person","Première personne"),Tone=S("Plain","Sobre")},
            Facts=[new(){Id="river",Kind="event",Label=S("I chose the river route.","J'ai choisi la voie fluviale."),ReaderVisible=true},
                new(){Id="sea",Kind="event",Label=S("I chose the sea route.","J'ai choisi la voie maritime."),ReaderVisible=true},
                new(){Id="receipt",Kind="event",Label=S("I have a receipt.","J'ai un reçu."),ReaderVisible=true}],
            Scenes=[
                Room("office",1,S("Parcel office","Bureau des colis"),
                    S("My parcel is on the scale. To send it today, I can read the route chart or leave it here until tomorrow.",
                      "Mon colis est sur la balance. Pour l'expédier aujourd'hui, je peux lire le tableau des trajets ou le laisser ici jusqu'à demain."),
                    Act("chart",S("Read the route chart","Lire le tableau des trajets"),S("I read the route chart.","Je lis le tableau des trajets."),"labels"),
                    Act("defer",S("Leave the parcel until tomorrow","Laisser le colis jusqu'à demain"),S("I decide to wait.","Je décide d'attendre."),"closed")),
                Room("labels",1,S("Labels","Étiquettes"),
                    S("The blue label sends a parcel to sea, to the lighthouse. The yellow label sends it upriver to the mill. I must attach one label.",
                      "L'étiquette bleue envoie le colis au phare par la mer. La jaune l'envoie au moulin par le fleuve. Je dois coller une étiquette."),
                    Act("blue",S("Attach the blue label","Coller l'étiquette bleue"),S("I attach the blue label.","Je colle l'étiquette bleue."),"lane","sea"),
                    Act("yellow",S("Attach the yellow label","Coller l'étiquette jaune"),S("I attach the yellow label.","Je colle l'étiquette jaune."),"lane","river")),
                Room("lane",2,S("The lane","La ruelle"),
                    S("A covered lane leads to the quay. The other way leads home with the parcel.",
                      "Une ruelle couverte mène au quai. Dans l'autre sens, je rentre chez moi avec le colis."),
                    Act("quay",S("Walk to the quay","Aller au quai"),S("I walk down to the quay.","Je descends au quai."),"desk"),
                    Act("return",S("Go home","Rentrer chez moi"),S("I turn back.","Je fais demi-tour."),"closed")),
                Room("desk",2,S("Dispatch desk","Guichet"),
                    S("The clerk offers a stamped receipt. I can accept it or decline before boarding.",
                      "Au guichet on me propose un reçu tamponné. Je peux l'accepter ou le refuser avant d'embarquer."),
                    Act("decline",S("Decline the receipt","Refuser le reçu"),S("I decline the receipt.","Je refuse le reçu."),"dock"),
                    Act("stamp",S("Accept the receipt","Accepter le reçu"),S("I accept the stamped receipt.","J'accepte le reçu tamponné."),"dock","receipt")),
                Room("dock",3,S("Dispatch","Expédition"),
                    S("Only the boat matching my label accepts the parcel. The other boat has gone. I may also take the parcel home.",
                      "Seul le bateau correspondant à mon étiquette accepte le colis. L'autre est parti. Je peux aussi ramener le colis chez moi."),
                    Act("tow",S("Send the parcel by river","Envoyer le colis par le fleuve"),S("I send the parcel upriver.","J'envoie le colis par le fleuve."),"mill",needs:"river"),
                    Act("ship",S("Send the parcel by sea","Envoyer le colis par la mer"),S("I send the parcel by sea.","J'envoie le colis par la mer."),"light",needs:"sea"),
                    Act("keep",S("Take the parcel home","Ramener le colis chez moi"),S("I keep the parcel.","Je garde le colis."),"closed")),
                Room("mill",3,S("Mill","Moulin"),S("At dusk the mill confirms delivery.","À la tombée du jour le moulin confirme la livraison.")),
                Room("light",3,S("Lighthouse","Phare"),S("The lighthouse keeper confirms delivery.","Le gardien du phare confirme la livraison.")),
                Room("closed",3,S("Closed","Fermé"),S("The office closes for the day.","Le bureau ferme pour la journée."))
            ]
        };
        book.Validate();
        return new(book,new(),"synthetic-estuary",new Dictionary<string,string>());
    }
}
