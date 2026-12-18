using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

// A synthetic campaign with competing uses for stores, deadlines and three
// alternative endings. None of the decision-making code has the route key.
internal static class VoyageStory
{
    internal const int Shifts=104;

    internal static string Goal(bool fr,int turn)
    {
        if(turn<=32)return fr ? "Avant la fin du quart 32, réparer au moins 14 pontons et ouvrir 5 abris." :
            "By shift 32, repair at least 14 piers and open 5 shelters.";
        if(turn<=67)return fr ? "Crue. Au quart 67, avoir évacué 19 familles au total et ouvert 12 abris." :
            "Flood. By shift 67, evacuate 19 families in total and have 12 shelters open.";
        return fr ? "Finir avec 24 pontons, 25 familles évacuées et 20 abris au minimum. Inaugurer le réseau." :
            "Finish with at least 24 piers, 25 evacuated families and 20 shelters. Open the network.";
    }

    internal static int[] Resources(Reading state)=>new[]{"stores","piers","families","shelters"}
        .Select(id=>(int)state.SituationHistory.Last(r=>r.SituationId==id).Value!.Value).ToArray();

    internal static bool Met(Reading state,int shift)
    {
        var a=Resources(state);
        return shift switch
        {
            32=>a[1]>=14 && a[3]>=5,
            67=>a[2]>=19 && a[3]>=12,
            _=>a[1]>=24 && a[2]>=25 && a[3]>=20
        };
    }

    internal static PublishedBook Edition(bool fr)
    {
        string S(string en,string french)=>fr?french:en;
        var places=fr ? new[]{"Anse des Ormes","La Traverse","Les Trois Îles","Port de Verre","Canal du Sud","Les Écluses","Pointe des Grues","Îlot Vert"} :
            new[]{"Elm Cove","The Crossing","Three Isles","Glass Harbour","South Canal","The Locks","Crane Point","Green Island"};
        var book=new BookEdition
        {
            Id=fr?"crue":"high-water",Edition="1.0",FormatVersion=12,StartScene="shift-1",
            Title=S("Along the flood line","Au fil de la crue"),Description=S("A river relief voyage.","Secours sur le fleuve."),
            Cover="cover.png",Author="Fixture",NarrativeStyle=new(){Tense=S("Present","Présent"),Perspective=S("First person","Première personne"),Tone=S("Plain","Sobre")},IncidentalPolicy=new(),
            Situations=[
                new("stores","protagonist",S("Stores","Réserves")){Minimum=0,InitialValue=6,Maximum=6},
                new("piers","protagonist",S("Piers","Pontons")){Minimum=0,InitialValue=0},
                new("families","protagonist",S("Evacuated families","Familles évacuées")){Minimum=0,InitialValue=0},
                new("shelters","protagonist",S("Open shelters","Abris ouverts")){Minimum=0,InitialValue=0}]
        };
        for(int i=1;i<=Shifts;i++)
        {
            int chapter=1+(i-1)/13;
            var place=places[chapter-1];
            bool loss=i is 18 or 43 or 83;
            int cost=i%8==0 ? 2 : 1;
            var forecast=i switch
            {
                33=>S("The river has overtopped the bank. Families need transport.","Le fleuve déborde. Des familles attendent une barque."),
                68=>S("The flood is falling. Reconnect the islands.","La crue se retire. Il faut relier les îles."),
                _ when loss=>S("A leak has spoiled all remaining stores.","Une fuite a détruit toutes les réserves."),
                _ when cost==2=>S("High winds double the cost of each job.","Le vent double le coût de chaque tâche."),
                _=>S("The crew is ready for one task.","L’équipage attend une tâche.")
            };
            var destination=i==Shifts?"council":"shift-"+(i+1);
            StoryAction Job(string id,string label,string outcome)=>new(){Id=id,Label=label+$" (−{cost})",To=destination,Minutes=30,
                Passage=outcome,SituationChanges=[new("stores"){Delta=-cost},new(id){Delta=1}]};
            var actions=new List<StoryAction>{
                new(){Id="stores",Label=S("Restock to 6","Refaire les réserves à 6"),Passage=S("We refill the hold.","Nous remplissons la cale."),
                    Minutes=30,To=destination,SituationChanges=[new("stores"){Set=6}]},
                Job("piers",S("Repair one pier","Réparer un ponton"),S("Another pier is sound.","Un ponton est réparé.")),
                Job("families",S("Evacuate one family","Évacuer une famille"),S("A family reaches dry land.","Une famille est à l’abri.")),
                Job("shelters",S("Open one shelter","Ouvrir un abri"),S("One more shelter opens.","Un autre abri ouvre."))
            };
            // Rotate the list and change opportunities without revealing later stages.
            if(i%11==0)actions.RemoveAt(2);
            if(i%17==0)actions.RemoveAt(1);
            int rotate=i%actions.Count;
            book.Scenes.Add(new(){Id="shift-"+i,Chapter=chapter,Title=place,Location=place,ViewpointName="Alix",
                Passage=place+" · "+i+". "+forecast,
                SituationChanges=loss ? [new("stores"){Set=0}] : [],
                Actions=[..actions.Skip(rotate),..actions.Take(rotate)]});
        }
        book.Scenes.Add(new(){Id="council",Title=S("Council","Conseil"),Chapter=9,Location=places[^1],ViewpointName="Alix",
            Passage=S("At the council table I must choose our future.","Au conseil, je dois choisir notre avenir."),
            Actions=[
                new(){Id="close",Label=S("Return to port","Rentrer au port"),Passage=S("We depart.","Nous repartons."),To="port"},
                new(){Id="ferry",Label=S("Keep a ferry service","Conserver un bac"),Passage=S("The boat stays.","Le bac reste."),To="ferry-end",
                    SituationRequires=[new("families"){AtLeast=19}]},
                new(){Id="network",Label=S("Open the network","Inaugurer le réseau"),Passage=S("We open the network.","Nous inaugurons le réseau."),To="network-end",
                    SituationRequires=[new("families"){AtLeast=25},new("piers"){AtLeast=24},new("shelters"){AtLeast=20}]}]});
        foreach(var (id,last) in new[]{("port",S("The quay falls silent.","Le quai se tait.")),
            ("ferry-end",S("A ferry crosses at dawn.","Un bac passe à l’aube.")),
            ("network-end",S("The islands are linked again.","Les îles sont de nouveau reliées."))})
            book.Scenes.Add(new(){Id=id,Title=book.Title,Chapter=9,Location=places[^1],ViewpointName="Alix",Passage=last,Ending=true});
        book.Validate();
        return new(book,new(),"synthetic-flood",new Dictionary<string,string>());
    }
}
