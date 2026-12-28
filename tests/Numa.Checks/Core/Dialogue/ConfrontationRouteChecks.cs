using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConfrontationRouteChecks
{
    private const string Listener="guide",Entrance="stairs",Equipment="spanner";
    private const string Cue="Sol stood beside Ira.";
    private const string Place="A wrench lay on the bench in the workshop.";

    private static BookEdition Edition(bool cycle=false,bool old=false,bool witness=false,bool held=false)
    {
        static ScenePerson Guide()=>new(){Id=Listener,Name="Sol",SubjectName="Ira",CanConverse=true,
            ObservesActions=true,HearsSpeech=true};
        static SceneWorld Paths(params SpatialRoute[] routes)=>new()
        {
            Routes=routes,Social=new(){Attention=[new(Listener,Cue){SpeakerId="protagonist",Distance="close"}]}
        };
        static StoryAction Stop(string key)=>new(){Id=key,Label="Step back",Passage="Ira stepped back.",
            ExchangeRequires=new(Entrance,1,"resist")};
        static StoryAction Walk(string id,string label,string to,bool pay=false,bool answer=false)=>new()
        {
            Id=id,Label=label,To=to,Passage="Ira followed the path.",
            ExchangeRequires=new(Entrance,1,answer ? "summoned" : "go"),
            SituationChanges=pay ? [new("fare"){Delta=-1}] : []
        };
        static StoryAction Exit(string id)=>new(){Id=id,Label="Leave the station",To="finish",Passage="Ira left."};
        var plan=new ConfrontationPlan("opening","shop",Equipment,"walk","stop","Sol reached for the gate.",
            "desk","meet","Come over to the gate.",2,20,true)
        {
            Steps=[new("landing","lift","back"),new("landing","tunnel","back"),
                new("landing","bridge","back"),new("desk","meet","decline")]
        };
        var rule=new ExchangeRule(Listener,Cue,"demand","general","No. I refuse.","I will not.",null,
            "I said no.","I heard you.","Then leave it there.","It makes no difference.","No, that’s enough.")
            {FollowThrough=plan};
        var book=new BookEdition
        {
            Id="station",Edition="1.0",FormatVersion=old ? BookEdition.ExchangeFormat : BookEdition.DeliberationFormat,
            Title="The station",Author="Writer",Description="A night shift.",Cover="cover.png",StartScene=Entrance,
            NarrativeStyle=new(){Perspective="Third person",Tense="Past",Tone="Quiet"},IncidentalPolicy=new(),
            Characters=[new(){Id="protagonist",Name="Ira"},new(){Id=Listener,Name="Sol"},new(){Id="guest",Name="Val"}],
            Facts=[new(){Id="known",Kind="knowledge",Label=Place,KnownTo=[Listener]},
                new(){Id="clear",Kind="event",Label="The tunnel is clear."},
                new(){Id="pass",Kind="event",Label="The bridge is open."}],
            Situations=[new("fare","protagonist","Tokens"){Minimum=0,InitialValue=1}],
            Scenarios=[new(){Id="start",Title="Late evening",Scene=Entrance,InitialFacts=["known","clear","pass"]}],
            Scenes=[
                new(){Id=Entrance,Chapter=1,PlaceId="outer",Location="Station",Title="Gate",ViewpointName="Ira",
                    People=[Guide()],Passage=Cue,Exchanges=[rule],World=Paths(new SpatialRoute("walk",2)),
                    Actions=[Walk("walk","Cross the gate","landing",true),Stop("stop"),
                        new(){Id="desk-now",Label="Go to the desk",To="desk",Passage="Ira crossed the hall.",Minutes=3},
                        new(){Id="elsewhere",Label="Walk around the gate",To="landing",Passage="Ira walked alone."}]},
                new(){Id="landing",Chapter=1,PlaceId="middle",Location="Landing",Title="Two paths",ViewpointName="Ira",
                    People=witness ? [Guide(),new(){Id="guest",Name="Val",SubjectName="Ira",HearsSpeech=true}] : [Guide()],
                    Passage=Cue+" The landing was narrow.",
                    World=Paths(new("lift",1),new("bridge",3){RequiresFact="pass"},
                        new("tunnel",4){RequiresFact="clear"}),
                    Actions=[Walk("lift","Pay for the lift","shop",true),
                        Walk("bridge","Take the bridge",cycle ? Entrance : "shop"),Walk("tunnel","Take the tunnel","shop"),
                        Stop("back"),new(){Id="close",Label="Close the bridge",Remove=["pass"],Passage="Ira closed the bridge."},
                        new(){Id="wait",Label="Wait until midnight",Minutes=25,Passage="Time passed."},Exit("out")]},
                new(){Id="desk",Chapter=2,PlaceId="office",Location="Office",Title="The desk",ViewpointName="Ira",
                    People=[Guide()],Passage=Cue+" The desk was empty.",World=Paths(new SpatialRoute("meet",2)),
                    Actions=[Walk("meet","Walk along the corridor","shop",answer:true),Stop("decline"),Exit("home")]},
                new(){Id="shop",PlaceId="inner",Chapter=3,Title="The tools",Location="Workshop",ViewpointName="Ira",
                    People=[Guide()],Passage=Cue+" "+Place,World=Paths(),Surfaces=["bench"],
                    InitialPlacements=held ? [] : [new(Equipment,"wrench","bench")],
                    Possessions=held ? [new(Equipment,"wrench",Listener)] : [],
                    Actions=[Exit("leave")]},
                new(){Id="finish",Chapter=4,Location="Gate",Title="Midnight",ViewpointName="Ira",Ending=true,Passage="The gate was shut."}
            ]
        };
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()).Book;
    }

    internal static void Run()
    {
        Check.Throws<BookValidationException>(()=>Edition(cycle:true),"route cycles cannot be planned");
        Check.Throws<BookValidationException>(()=>Edition(old:true),"earlier editions cannot silently enable more routes");
        var book=Edition();
        Reading Start()=>StoryEngine.Start(book,"start");
        static Reading Speak(BookEdition b,Reading r)=>CharacterDialogue.Speak(b,r,Listener,"I demand that you leave.",null).State;
        bool Can(Reading r,string key)=>StoryEngine.Available(book,r).Any(a=>a.Id==key);
        Reading Choose(Reading r,string key)=>StoryEngine.Apply(book,r,key);
        var start=Start();
        var offered=Speak(book,start);
        Check.That(Can(offered,"walk") && Can(offered,"stop") && offered.Minute==0 &&
            Situations.Last(offered,"fare")?.Value==1,"testing an entire approach never spends the fare");
        var landing=Choose(offered,"walk");
        var restored=JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(landing))!;
        Check.That(restored.Minute==2 && !Can(restored,"lift") && Can(restored,"bridge") && Can(restored,"tunnel") &&
            Can(restored,"back"),"the next step uses remaining tokens and presents alternatives after reload");
        var detour=Choose(restored,"close");
        Check.That(!Can(detour,"bridge") && Can(detour,"tunnel") && Choose(detour,"tunnel").Minute==6 &&
            Choose(restored,"bridge").Minute==5,"a local change redirects the route without changing the prior branch");
        var lost=restored with {ItemConditions=new Dictionary<string,string>{{Equipment,"damaged"}}};
        Check.That(!Can(lost,"bridge") && Can(lost,"back") && !Can(Choose(restored,"back"),"tunnel") &&
            !Can(Choose(restored,"wait"),"bridge"),"equipment, resistance and expiry each affect continued travel");
        Check.Throws<InvalidOperationException>(()=>Choose(lost,"bridge"),"a stale route cannot force movement");
        Check.That(!Can(Choose(offered,"elsewhere"),"bridge") && !Can(Choose(start,"elsewhere"),"back"),
            "an ordinary trip to the same landing cannot manufacture an approach");
        var pending=Speak(book,start with {Facts=["known"]});
        Check.That(!Can(pending,"walk") && pending.SocialHistory.Last().Exchange?.Pursuit=="pending",
            "a second fare cannot be spent from the same token when checking the final leg");
        var call=Choose(pending,"desk-now");
        Check.That(Can(call,"meet") && Can(call,"decline") && !Can(Choose(call,"decline"),"meet") &&
            Choose(call,"meet").SceneId=="shop","a later summons gives a separate, resistible path");
        var broken=Choose(pending with {ItemConditions=new Dictionary<string,string>{{Equipment,"broken"}}},"desk-now");
        Check.That(!Can(broken,"meet") && !Can(broken,"decline") && !broken.SocialHistory.Any(c=>c.SummonsFor!=null),
            "a blocked destination suppresses even the deferred approach");
        var crowd=Edition(witness:true);
        var blocked=Speak(crowd,StoryEngine.Start(crowd,"start"));
        Check.That(blocked.SocialHistory.Last().Exchange?.Pursuit=="pending","a witness at an intermediate stop matters");
        var carried=Edition(held:true);
        var visit=StoryEngine.Start(carried,"start");
        var tool=new PersonalItem(Guid.NewGuid(),"wrench",Listener,Entrance){SourceId=Equipment};
        Check.That(Speak(carried,visit).SocialHistory.Last().Exchange?.Pursuit=="pending" &&
            Speak(carried,visit with {PersonalItems=[tool]}).SocialHistory.Last().Exchange?.Pursuit=="attempt",
            "a future inventory listing cannot substitute for an item actually held before travelling");
        var published=new PublishedBook(book,new WorldGuide(),"station",new Dictionary<string,string>());
        var reader=new ReaderTurn(()=>null,(b,r,_)=>Task.FromResult(MenuComposer.Local(b,r)),(_,_,_)=>null);
        SavedRun Advance(SavedRun prior,string? id,string? text=null)=>reader.AdvanceAsync(published,prior,
            new(Guid.NewGuid(),prior.State.Revision,id,false,null,null),text).GetAwaiter().GetResult();
        var run=ReaderTurn.Open(published,start,MenuComposer.Local(published,start));
        var arrived=Advance(Advance(run,null,"I tell Sol to leave."),"walk");
        var stopped=Advance(arrived,"back");
        var fork=ReaderLibrary.ForkSnapshot(stopped,arrived.State.Revision);
        Check.That(!Can(stopped.State,"bridge") && Can(fork.State,"bridge") &&
            Advance(fork,"bridge").State.SceneId=="shop" && stopped.State.SceneId=="landing",
            "forking before resistance restores only the steps actually travelled");
        Console.WriteLine("Passed multi-step approaches, independent routes, interrupted access, resistance, expiry and delayed summons.");
    }
}
