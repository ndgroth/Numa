using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class ReanalysisChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-reanalysis-");
        try
        {
            var input=root.CreateSubdirectory("input");
            var output=Path.Combine(root.FullName,"outputs");
            const string text="I remember the old crossing. To open the sluice, I must hold the crank. I am kneeling with 2 grips and 3 endurance points.";
            var book=new BookEdition
            {
                Id="delta",Edition="1.0",FormatVersion=7,Title="Delta",Cover="cover.png",StartScene="bank",
                Author="Example",Description="A narrow bank.",NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},
                IncidentalPolicy=new(),Facts=[new(){Id="token",Kind="item",Label="Brass token",ReaderVisible=true}],Scenes=[
                    new()
                    {
                        Id="bank",Chapter=1,Location="Cut",Title="West",ViewpointName="Iris",Passage=text,
                        People=[new(){Id="ra",Name="Ra",ObservesActions=true},new(){Id="sol",Name="Sol"}],
                        Possessions=[new("crank","crank","protagonist")],
                        Actions=[
                            new(){ Id="stand",Label="Stand",Passage="I am standing.",WitnessSummary="stood up" },
                            new(){ Id="open",Label="Open the sluice",Passage="I turn the crank.",Add=["token"] },
                            new(){ Id="listen",Label="Listen for footsteps",Passage="A measured sound." },
                            new(){ Id="leave",Label="Cross the bank",Passage="I cross.",To="marsh" }
                        ]
                    },
                    new()
                    {
                        Id="marsh",Chapter=2,Location="Marsh",Title="Reeds",ViewpointName="Iris",
                        Passage="The basket is out of my reach. “I believe the crossing is safe.”",
                        Surfaces=["shelf"],InitialPlacements=[new("basket","basket","shelf")],
                        Actions=[new(){Id="leave",Label="Go to the hill",Passage="I go on.",To="hill"}]
                    },
                    new()
                    {
                        Id="hill",Chapter=3,Location="The hill",Title="Hillside",ViewpointName="Iris",
                        Passage="I cannot carry anything. If I thought of the river, I would miss home.",
                        Actions=[new(){Id="leave",Label="Continue",Passage="I continue.",To="path"}]
                    },
                    new()
                    {
                        Id="path",Chapter=4,Location="Lane",Title="Lane",ViewpointName="Iris",Passage="I think the path is clear.",
                        Actions=[new(){Id="use",Label="Use the bridge token",Passage="I hold up the token.",Requires=["token"]},
                            new(){Id="leave",Label="Go home",Passage="I reach the door.",To="home"}]
                    },
                    new(){Id="home",Chapter=5,Location="Home",Title="Night",Passage="The day is done.",Ending=true}
                ]
            };
            var original=JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web);
            await File.WriteAllBytesAsync(Path.Combine(input.FullName,"book.json"),original);
            await File.WriteAllTextAsync(Path.Combine(input.FullName,"world.json"),"""
                {"entries":[
                    {"id":"bridge","name":"Bridge","kind":"place","source":"Passage 4","status":"established",
                     "description":"The bridge requires a token.","publicFrom":4,"tags":["scene:path"]},
                    {"id":"private","name":"Bridge","kind":"place","source":"Passage 5","status":"established",
                     "description":"The bridge requires a token after dark.","publicFrom":5,"tags":["scene:path"]},
                    {"id":"guarded","name":"Bridge","kind":"place","source":"Passage 4","status":"established",
                     "description":"The bridge requires a token on Sundays.","publicFrom":4,"tags":["scene:path","requires:token"]}
                ]}
                """);
            await File.WriteAllBytesAsync(Path.Combine(input.CreateSubdirectory("assets").FullName,"cover.png"),[3,5,8]);
            var report=await EditionUpgrade.CreateAsync(input.FullName,output,"2.0",reanalyse:true);
            var upgraded=StoryPackage.Load(report.Directory);
            var scene=upgraded.Book.FindScene("bank")!;
            Check.That(scene.World?.Laws is [{RequiresTool:"crank"}] &&
                scene.World.Body is {Grips:2,Endurance:3} && scene.World.Requirements is [{Sense:"hearing"}] &&
                scene.World.Social?.Experiences is [{ObserverId:"ra"}],"only supported local requirements and witnessed actions apply");
            Check.That(upgraded.Book.FindScene("path")!.World?.Laws is
                [{Principle:"The bridge requires a token.",RequiresFact:"token",Governs:["use"]}],
                "only an established public guide principle can bind to the existing action and inventory fact");
            var start=upgraded.StartReading(null);
            var empty=start with { PersonalItems=[] };
            Check.That(StoryEngine.Available(upgraded.Book,start).Any(a=>a.Id=="open") &&
                StoryEngine.Available(upgraded.Book,empty).All(a=>a.Id!="open") &&
                start.ExperienceHistory.Any(e=>e.ActorId=="protagonist" && e.State=="recollection"),
                "the local law and private recollection reach a real reading");
            var stood=StoryEngine.Apply(upgraded.Book,start,"stand");
            Check.That(stood.BodyHistory.Last().Posture=="standing" && stood.SocialHistory is [{ActorId:"ra"}] &&
                start.SocialHistory.Count==0 && start.BodyHistory.Count==0,"a physical change is remembered only on the active branch");
            var marsh=StoryEngine.Apply(upgraded.Book,stood,"leave");
            Check.That(!WorldRules.CanReach(upgraded.Book.FindScene("marsh")!,marsh,"basket") &&
                upgraded.Book.FindScene("marsh")!.World!.Reality==null && upgraded.Book.FindScene("hill")!.World==null &&
                upgraded.Book.FindScene("hill")!.Capabilities?.CanCarry==false,
                "a quotation or conditional cannot become an experience, and physical limitations apply locally");
            var audit=JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(
                Path.Combine(report.Directory,"authoring","reanalysis.json")));
            var retained=await File.ReadAllBytesAsync(Path.Combine(input.FullName,"book.json"));
            Check.That(audit.GetProperty("citations").GetArrayLength()>6 && !audit.ToString().Contains("I am kneeling") &&
                original.SequenceEqual(retained),
                "the editorial audit links evidence without copying its manuscript or rewriting source data");
        }
        finally {root.Delete(true);}
        Console.WriteLine("Passed cited edition reanalysis, physical and social state, knowledge and replay checks.");
    }
}
