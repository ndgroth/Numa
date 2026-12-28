using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    private static async Task ConfrontationEditorAsync(Dictionary<string,StringValues> opening)
    {
        const string cue="Roy stood beside Ina with the tape key.";
        string[] places=["Archive","Landing","Office","Booth"];
        string[] texts=[cue+" The steps led to the landing.",cue+" Two paths led to the booth.",
            cue+" The booth was across the hall.",cue+" The reel was on the table."];
        var source=new ImportedBook("studio-paths.md",new string('c',64),4,texts.Select((line,i)=>
            new ImportedChapter(i+1,places[i],[new($"p{i+1}",i+1,i+1,line)])).ToArray(),[]);
        StudioEvidence Cite(int chapter)=>new($"p{chapter}",texts[chapter-1]);
        static SceneChoice Choice(string label,string result,int? to=null,bool local=false)=>
            new(label,result,"",null,null,"",""){TargetOrder=to,Local=local};
        AdaptedScene Room(int order,List<SceneChoice> choices,params (int Choice,int Time)[] routes)
        {
            var evidence=Cite(order);
            return new(order,order,"ina",places[order-1],places[order-1],texts[order-1],
                ["roy"],[],[evidence],[],choices)
            {
                Participants=[new("roy",true,null,[evidence]){CanConverse=true,HearsSpeech=true}],
                Possessions=[new("key","tape key","roy",evidence)],
                World=new()
                {
                    Routes=routes.Select(r=>new CitedWorldRule<SpatialRoute>(
                        new(choices[r.Choice-1].Label,r.Time),"source",evidence)).ToArray(),
                    Social=new(){Attention=[new(new("roy",cue){SpeakerId="ina",Distance="close"},
                        "source",evidence with {Quote=cue})]}
                }
            };
        }
        var draft=new StudioDraft(new("Today","Studio",["Recording staff only."],[],[Cite(1)]),
            [new("ina","Ina",[],"Singer.","","",[Cite(1)]),new("roy","Roy",[],"Producer.","","",[Cite(1)])],
            [
                Room(1,[Choice("Take the stairs","Ina climbed the stairs."),
                    Choice("Step back","Ina stayed in the archive.",local:true),
                    Choice("Go to the office","Ina left for the office.",3)],(1,2)),
                Room(2,[Choice("Take the walkway","Ina crossed the walkway.",4),
                    Choice("Stop at the rail","Ina stopped at the rail.",local:true),
                    Choice("Take the long path","Ina walked round the building.",4),
                    Choice("Walk to the office","Ina entered the office.")],(1,3),(3,5)),
                Room(3,[Choice("Answer the call","Ina crossed the hall."),
                    Choice("Stay in the office","Ina stayed where she was.",local:true),
                    Choice("Finish filing","Ina finished her filing.")],(1,3)),
                Room(4,[Choice("End the session","Ina closed the booth."),Choice("Put down the score","Ina put the score away.")])
            ]);
        Dictionary<string,StringValues> fields=new(opening)
        {
            ["exchange.cue"]=cue,["exchange.laterOrder"]="",["exchange.laterChoice"]="",["exchange.stage"]="",
            ["exchange.follow.approve"]="yes",["exchange.follow.trigger"]="opening",
            ["exchange.follow.item"]="key",["exchange.follow.route"]="1",["exchange.follow.resist"]="2",
            ["exchange.follow.destination"]="4",["exchange.follow.order"]="3",["exchange.follow.answer"]="1",
            ["exchange.follow.attempt"]="Roy pointed to the stairs.",["exchange.follow.summons"]="Come to the booth.",
            ["exchange.follow.delay"]="1",["exchange.follow.expires"]="30",["exchange.follow.private"]="yes",
            ["exchange.follow.step0.order"]="2",["exchange.follow.step0.route"]="1",["exchange.follow.step0.resist"]="2",
            ["exchange.follow.step1.order"]="2",["exchange.follow.step1.route"]="3",["exchange.follow.step1.resist"]="2",
            ["exchange.follow.step2.order"]="3",["exchange.follow.step2.route"]="1",["exchange.follow.step2.resist"]="2"
        };
        var saved=await EditPrivateSceneAsync(draft,source,0,fields);
        var book=saved.Book;
        var origin=book.Scenes.Single(s=>s.Exchanges!=null);
        Scene At(int chapter)=>book.Scenes.Single(s=>s.ViewpointId=="ina" && s.Chapter==chapter && !s.Ending);
        string Id(int chapter,string label)=>At(chapter).Actions.Single(a=>a.Label==label).Id;
        var plan=origin.Exchanges!.Single().FollowThrough!;
        Check.That(saved.Form.Contains("name=\"exchange.follow.step2.route\"") &&
            saved.Reopened.Contains("name=\"exchange.follow.step1.route\" type=\"number\" min=\"1\" value=\"3\"") &&
            book.FormatVersion==BookEdition.DeliberationFormat && plan.Steps is {Count:3} &&
            plan.Steps[1]==new ConfrontationStep(At(2).Id,Id(2,"Take the long path"),Id(2,"Stop at the rail")) &&
            plan.Steps[2].SceneId==plan.SummonSceneId && plan.Steps[2].RouteActionId==plan.AnswerActionId &&
            plan.DestinationSceneId==At(4).Id,"the Studio form reloads the route rows and binds actual scene and choice IDs");
        var start=StoryEngine.Start(book,book.Scenarios.Single(s=>s.Scene==origin.Id).Id);
        var offered=CharacterDialogue.Speak(book,start,"roy","Release the velin.",null).State;
        var landing=StoryEngine.Apply(book,offered,plan.RouteActionId!);
        var resisted=StoryEngine.Apply(book,landing,Id(2,"Stop at the rail"));
        var arrived=StoryEngine.Apply(book,landing,Id(2,"Take the long path"));
        Check.That(landing.SceneId==At(2).Id && arrived.SceneId==plan.DestinationSceneId &&
            arrived.Minute-start.Minute==7 && resisted.SceneId==landing.SceneId &&
            StoryEngine.Available(book,resisted).All(a=>a.ExchangeRequires==null) &&
            StoryEngine.Available(book,landing).Any(a=>a.Id==Id(2,"Take the walkway")),
            "the rebuilt edition offers two playable paths and an independent way to resist");
        Console.WriteLine("Passed Studio route submission, reopened bindings, alternate travel and resistance.");
    }
}
