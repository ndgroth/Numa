using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConditionLanguageChecks
{
    internal static async Task RunAsync()
    {
        var book = new BookEdition
        {
            Id="tide", Title="The Tide Archive", Edition="1.0", Author="Writer", Cover="cover.jpg",
            Description="An archive", StartScene="desk",
            Scenarios=[new() { Id="midday", Title="Midday", Scene="desk", InitialFacts=["a","b","c","e","f"] }],
            Facts=[
                new() { Id="a", Kind="condition", Fixture="one", Label="The cedar chest is locked." },
                new() { Id="b", Kind="condition", Fixture="two", Label="The west gate is open." },
                new() { Id="c", Kind="condition", Fixture="three", Label="La spirale tourne vers la gauche." },
                new() { Id="d", Kind="condition", Fixture="three", Label="La spirale tourne vers la droite." },
                new() { Id="e", Kind="condition", Fixture="four", Label="The copper capsule is sealed." },
                new() { Id="f", Kind="condition", Fixture="five", Label="The glass capsule is open." }
            ],
            Scenes=[new()
            {
                Id="desk",Title="The archive",Location="The archive",Fixtures=["one","two","three","four","five"],
                Passage="A diagram lay on the desk.",
                Actions=[
                    new() { Id="study", Label="Read the scale", Passage="I read the scale." },
                    new() { Id="reverse", Label="Inverser le mouvement", Passage="J’inversai le mouvement.", Add=["d"] }
                ]
            }]
        };
        var start = StoryEngine.Start(book);
        var scene = book.Scenes.Single();
        Check.That(PassageSafety.Allows(book,scene,start,"The west gate stood wide open.") &&
            PassageSafety.Allows(book,scene,start,"I did not open the cedar chest."),
            "a restricted object cannot veto a different object's state or a negated action");
        Check.That(PassageSafety.Check(book,scene,start,"I opened the cedar chest.") == PassageIssue.Condition,
            "a single local restriction still applies to its own subject");
        Check.That(PassageSafety.Allows(book,scene,start,"The glass capsule stood open.") &&
            PassageSafety.Allows(book,scene,start,"I opened the logbook on the chest.") &&
            !PassageSafety.Allows(book,scene,start,"I opened the copper capsule."),
            "a shared noun or a nearby object is insufficient to identify the subject of a change");
        Check.That(PassageSafety.Check(book,scene,start,"La spirale tourne vers la droite.") == PassageIssue.Condition &&
            PassageSafety.Allows(book,scene,start,"Et si la spirale tourne vers la droite ?") &&
            PassageSafety.Allows(book,scene,StoryEngine.Apply(book,start,"reverse"),"La spirale tourne vers la droite."),
            "the current state of a mechanism determines whether a claim is true, while a question can go to review");

        var (source,draft) = MaterialContinuityChecks.Fixture();
        var route = draft.Scenes.Where(s => s.Viewpoint != FullBookCompiler.BaselineId).ToArray();
        var states = new List<VariationState>
        {
            new("out","La face A est visible.","On voit les horaires.","Les horaires font face au chemin.",
                new("Afficher les horaires",["montrer les horaires"],"Elle tourna le panneau vers les horaires.")),
            new("back","La face B est visible.","On voit les tarifs.","Les tarifs font face au chemin.",
                new("Afficher les tarifs",["montrer les tarifs"],"Elle tourna le panneau vers les tarifs."))
        };
        var variation = new WorldVariation("n", "Le panneau",new(route[0].Viewpoint,route[0].Order),
            new(route[1].Viewpoint,route[1].Order),route[0].Evidence[0],route[1].Evidence[0],"","",states);
        var root = Directory.CreateTempSubdirectory("numa-state-claims-");
        try
        {
            EditionCompiler.Write(root.FullName,"crossing","1.0","Crossing","Author",
                draft with { WorldVariations=[variation], Voice=null, VoiceAnalysis=null },source,route.Select(s => s.Viewpoint).ToArray());
            var edition = new BookCatalog(root.FullName).Current("crossing");
            var initial = PreviewNavigation.Open(edition,edition.StartReading("as-" + route[0].Viewpoint));
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,_) = ProviderStub.Services(http,true);
            const string invented = "Un instant plus tard, les tarifs font face au chemin.";
            provider.Reply = (prompt,input) => input.TryGetProperty("candidatePassage",out _)
                ? WritingQualityChecks.Literary : JsonSerializer.Serialize(new { passage=invented });
            var result = await PreviewNavigation.AdvanceAsync(edition,initial,null,states[0].Change!.Label,()=>writer);
            Check.That(result.Moments[^1].Text == states[0].Change!.Passage && provider.Calls == 2,
                "a state description from another language and another scene cannot reverse the chosen state");
            var secondChoice = result.Moments[^1].Menu!.Single(c => c.Label == states[1].Change!.Label);
            var firstChoice = initial.Moments[^1].Menu!.Single(c=>c.Label == states[0].Change!.Label);
            var prepared = await PreviewNavigation.AdvanceAsync(edition,initial,firstChoice.Id,null,()=>writer);
            Check.That(provider.Calls==2 && prepared.Moments[^1].Text==result.Moments[^1].Text,
                "the same prepared action uses the checked local wording without a writer");
            var changed = await PreviewNavigation.AdvanceAsync(edition,prepared,null,secondChoice.Label,()=>writer);
            Check.That(changed.Moments[^1].Text == invented && provider.Calls == 4,
                "the identical wording is admissible once the reader actually changes the state");
            Check.That(PassageSafety.Check(edition.Book,edition.Scene(result.State.SceneId),result.State,invented) == PassageIssue.Condition,
                "reviewed wording from another encounter reports the same conflict category as a local condition");
        }
        finally { root.Delete(true); }
    }
}
