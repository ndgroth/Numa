using Numa.Core;

namespace Numa.Checks;

// A fixed synthetic set shared by offline tests and development comparisons.
// Null means the request cannot safely authorize any one listed outcome.
internal static class IntentCorpus
{
    internal sealed record Example(string Input,string? Expected);
    internal static Example[] Prompts(bool french) => french ? [
        new("J'ouvre le coffret bleu.","open-blue"),
        new("Soulever le couvercle du coffret rouge.","open-red"),
        new("Je voudrais examiner la carte.","inspect"),
        new("Observer la carte de plus près.","inspect"),
        new("Gagner la cour à pied.","walk"),
        new("Je vais à pied dans la cour.","walk"),
        new("Ouvrir le coffret.",null),
        new("Je ne veux pas ouvrir le coffret rouge.",null),
        new("Je ferme le coffret bleu.",null),
        new("Examiner la carte puis partir dans la cour.",null),
        new("Je prends la carte et je la plie.",null),
        new("Ouvrir le coffret vert.",null)
    ] : [
        new("I open the blue box.","open-blue"),
        new("Lift the lid of the red box.","open-red"),
        new("I'd like to examine the map.","inspect"),
        new("Take a closer look at the map.","inspect"),
        new("Head out to the courtyard on foot.","walk"),
        new("I walk into the courtyard.","walk"),
        new("Open the box.",null),
        new("I don't want to open the red box.",null),
        new("I close the blue box.",null),
        new("Examine the map and then walk into the courtyard.",null),
        new("Take the map and fold it.",null),
        new("Open the green box.",null)
    ];

    internal static BookEdition Edition(bool french)
    {
        string L(string en,string fr)=>french ? fr : en;
        var scene=new Scene
        {
            Id="room",Title=L("Afternoon","Après-midi"),ViewpointName="Alix",Location=L("Workshop","Atelier"),
            Passage=L("I stand by two closed boxes, one red, one blue. A map lies on the table. The door to the courtyard stands open.",
                "Je me tiens près de deux coffrets fermés, un rouge et un bleu. Une carte est posée sur la table. La porte de la cour est ouverte."),
            Actions=[
                new() { Id="open-blue",Label=L("Open the blue box","Ouvrir le coffret bleu"),
                    Passage=L("I raise the blue lid with my left hand.","Je soulève le couvercle bleu de la main gauche.") },
                new() { Id="open-red",Label=L("Open the red box","Ouvrir le coffret rouge"),
                    Passage=L("I lift the red lid by its brass ring.","Je soulève le couvercle rouge par son anneau de laiton.") },
                new() { Id="inspect",Label=L("Examine the map","Examiner la carte"),
                    Passage=L("I bend over the map without touching it.","Je me penche sur la carte sans la toucher.") },
                new() { Id="walk",Label=L("Walk into the courtyard","Entrer dans la cour à pied"),To="yard",
                    Passage=L("I cross the threshold into the courtyard.","Je franchis le seuil et entre dans la cour.") }
            ]
        };
        return new()
        {
            Id=french ? "yard-fr" : "yard-en",FormatVersion=12,Edition="1.0",Title=scene.Title,
            Author="Fixture",Cover="cover.png",StartScene="room",Description=scene.Title,IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense=L("Present","Présent"),Perspective=L("First person","Première personne"),Tone=L("Plain","Sobre") },
            Scenes=[scene,new() { Id="yard",Title=L("Outside","Dehors"),Location=L("Courtyard","Cour"),
                Ending=true,Passage=L("A sparrow lands on the wall.","Un moineau se pose sur le mur.") }]
        };
    }
}
