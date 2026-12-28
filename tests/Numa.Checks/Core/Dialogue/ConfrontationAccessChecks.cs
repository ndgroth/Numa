using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ConfrontationAccessChecks
{
    private const string Cue="Joss and Rina stood close together at the lodge.";
    private const string Attempt="Joss reached towards Rina’s sleeve.";
    private const string Place="A baton lay on the bench in the workshop.";
    private const string Actor="warden";
    private const string Origin="porch";
    private const string Destination="annex";
    private const string Move="cross";
    private const string Item="equipment";
    private const string Resist="stay";

    internal static BookEdition Edition(string distance="close",string? barrier=null,bool witness=false,
        bool arrivalWitness=false,bool route=true,bool unreachable=false,bool actorThere=true,
        bool touch=true,bool voice=true)
    {
        static ScenePerson Warden()=>new(){Id=Actor,Name="Joss",SubjectName="Rina",CanConverse=true,
            ObservesActions=true,HearsSpeech=true};
        static List<ScenePerson> People(bool onlooker)
        {
            var people=new List<ScenePerson>{Warden()};
            if (onlooker) people.Add(new(){Id="observer",Name="Kit",SubjectName="Rina",HearsSpeech=true,ObservesActions=true});
            return people;
        }
        static ExchangeCondition After(string stage)=>new(Origin,1,stage);
        var demand=new ExchangeRule(Actor,Cue,"demand","intimacy","No. I refuse.","I will not.",null,
            "I said no.","I heard you.","Then leave it there.","It makes no difference.","No, that’s enough.")
        {
            FollowThrough=new("opening",Destination,Item,Move,Resist,Attempt,"atrium","respond",
                "Meet me at the gate.",2,25,true)
        };
        var book=new BookEdition
        {
            Id="lodge",Edition="1.0",FormatVersion=BookEdition.ExchangeFormat,Title="The lodge",
            Author="Writer",Description="A night at the lodge.",Cover="cover.png",StartScene=Origin,
            NarrativeStyle=new(){Perspective="Third person",Tense="Past",Tone="Quiet"},IncidentalPolicy=new(),
            Characters=[new(){Id="protagonist",Name="Rina"},new(){Id=Actor,Name="Joss"},new(){Id="observer",Name="Kit"}],
            Facts=[new(){Id="position",Kind="knowledge",Label=Place,KnownTo=[Actor]},
                new(){Id="open",Kind="event",Label="The door is open.",KnownTo=["protagonist",Actor]}],
            Situations=[new("tokens","protagonist","Gate tokens"){Minimum=0,InitialValue=1}],
            Scenarios=[new(){Id="start",Title="Late evening",Scene=Origin,InitialFacts=["position","open"]}],
            Scenes=[
                new(){ Id=Origin,Chapter=1,PlaceId="outer",Location="Lodge",Title="A question",ViewpointName="Rina",
                    People=People(witness),Passage=Cue+" A bell rested on the table.",Exchanges=[demand],
                    Surfaces=["table"],InitialPlacements=[new("local","bell","table")],
                    Communication=voice ? null : new(){[Actor]=new(){Speaks=[],Understands=[]}},
                    World=new()
                    {
                        WitnessSenses=new Dictionary<string,IReadOnlyList<string>>
                            {{Actor,touch ? ["sight","hearing","touch"] : ["sight","hearing"]}},
                        Routes=route ? [new(Move,3){ RequiresFact="open",BlockedBy=["storm"] }] : [],
                        Body=new("walker","standing",1,2,[new(Move){Effort=1}]),
                        Social=new(){Attention=[new(Actor,Cue){SpeakerId="protagonist",Distance=distance,Barrier=barrier}]}
                    },
                    Actions=[
                        new(){Id=Move,To=Destination,Label="Walk across to the workshop",Passage="Rina walked across the court.",
                            ExchangeRequires=After("go"),SituationChanges=[new("tokens"){Delta=-1}]},
                        new(){Id=Resist,Label="Pull away from Joss",Passage="Rina stepped away.",ExchangeRequires=After("resist")},
                        new(){Id="leave",Label="Leave for the hall",Passage="Rina went inside.",To="atrium",Minutes=3}]
                },
                new(){Id=Destination,PlaceId="inner",Chapter=1,Title="The tools",Location="Workshop",ViewpointName="Rina",
                    People=actorThere ? People(arrivalWitness) : [],Passage=Place,
                    Surfaces=["bench"],InitialPlacements=[new(Item,"baton","bench")],
                    World=unreachable ? new(){OutOfReach=[Item]} : null,
                    Actions=[new(){Id="inside",Label="Go to the hall",Passage="Rina went inside.",To="atrium"}]},
                new(){Id="atrium",Chapter=2,PlaceId="hall",Title="The hall",Location="Hall",ViewpointName="Rina",
                    People=People(false),Passage="Joss waited in the hall.",
                    Actions=[new(){Id="respond",Label="Answer the summons",Passage="Rina replied.",ExchangeRequires=After("summoned")},
                        new(){Id="finish",Label="End the visit",Passage="The clock struck twelve.",To="end"}]},
                new(){Id="end",Chapter=2,Location="Gate",Title="Midnight",ViewpointName="Rina",Ending=true,Passage="The lodge was quiet."}
            ]
        };
        return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()).Book;
    }

    internal static void Run()
    {
        static Reading Start(BookEdition book)=>StoryEngine.Start(book,"start");
        static bool Ready(BookEdition book,Reading state)=>ConfrontationAccess.CanAttempt(book,
            book.FindScene(Origin)!,state,Actor,Destination,Item,Move,true);
        static bool Valid(BookEdition book)=>Ready(book,Start(book));
        var book=Edition();
        var scene=book.FindScene(Origin)!;
        var start=Start(book);
        Check.That(Ready(book,start) && ConfrontationAccess.CanContact(book,scene,start,Actor,true) &&
            ConfrontationAccess.CanSummon(book,scene,start,Actor,true),"a close pair, known tool and feasible route qualify");
        Check.That(ConfrontationAccess.CanAttempt(book,scene,start,Actor,Origin,"local") &&
            !ConfrontationAccess.CanAttempt(book,scene,start,Actor,Destination,Item) &&
            !ConfrontationAccess.CanAttempt(book,scene,start,Actor,Origin,Item),
            "only actual local placements qualify without a separate route");
        var silent=Edition(voice:false);
        Check.That(!Valid(Edition(touch:false)) && !ConfrontationAccess.CanSummon(silent,silent.FindScene(Origin)!,Start(silent),Actor),
            "physical contact and summoning use the right person's sensory and language capabilities");
        var far=Edition(distance:"near");
        Check.That(!Valid(far) && ConfrontationAccess.CanSummon(far,far.FindScene(Origin)!,Start(far),Actor,true) &&
            !Valid(Edition(barrier:"glass")) && !Valid(Edition(barrier:"door")),"speech and sight do not imply physical contact");
        var crowd=Edition(witness:true);
        Check.That(!Valid(crowd) && !Valid(Edition(arrivalWitness:true)) &&
            !ConfrontationAccess.CanSummon(crowd,crowd.FindScene(Origin)!,Start(crowd),Actor,true) &&
            ConfrontationAccess.CanContact(crowd,crowd.FindScene(Origin)!,Start(crowd),Actor),
            "privacy covers actual bystanders at both ends");
        Check.That(!Valid(Edition(route:false)) && !Valid(Edition(unreachable:true)) && !Valid(Edition(actorThere:false)),
            "a chapter link, inaccessible placement or absent companion cannot establish a route");
        var hidden=start with {ExperienceHistory=[new(0,0,Origin,Actor,"person","identity","hidden","Stranger")
            {SubjectId="protagonist"}]};
        Check.That(!Ready(book,hidden) && !ConfrontationAccess.CanSummon(book,scene,hidden,Actor),
            "a private identity cannot be inferred by a speaker");
        var storm=new EnvironmentCondition("Storm","Rain falls.","It rains.","rain","thunder",0){Kind="storm"};
        Check.That(!Ready(book,start with {Facts=["position"]}) && !Ready(book,start with {Facts=["open"]}) &&
            !Ready(book,start with {Environment=storm}) &&
            !Ready(book,start with {SituationHistory=[start.SituationHistory.Single() with {Value=0}]}) &&
            !Ready(book,start with {BodyHistory=[new(0,"protagonist","walker","standing",null,2,0)]}),
            "the door, actor knowledge, weather, payment and actual movement all matter");
        var earlier=new CharacterMemory(Actor,Actor,"observed-detail",Place,Destination,0){ObservedAt=0};
        var unknown=start with {Facts=["open"]};
        Check.That(Ready(book,unknown with {CharacterMemories=[earlier]}) &&
            !Ready(book,unknown with {CharacterMemories=[earlier with {ObservedAt=2}]}) &&
            !Ready(book,unknown with {CharacterMemories=[earlier with {CharacterId="protagonist"}]}),
            "the actor can use their own actual observation, never future evidence or another person's private knowledge");
        var missing=new PersonalItem(Guid.NewGuid(),"baton","observer",Destination){SourceId=Item};
        Check.That(!Ready(book,start with {PersonalItems=[missing]}) &&
            !Ready(book,start with {PersonalItems=[missing with {HolderId=null,Consumed=true}]}) &&
            !Ready(book,start with {PersonalItems=[missing with {HolderId=null,Placement=new("place:outer","bench","on")}]}) &&
            !Ready(book,start with {ItemConditions=new Dictionary<string,string>{{Item,"broken"}}}),
            "current holder, consumption, placement and condition take priority over old prose");
        Integration(book,start);
        ConfrontationRouteChecks.Run();
        Console.WriteLine("Passed confrontation contact, separate summons, privacy, actor knowledge, route costs, item custody, resistance and forks.");
    }

    private static void Integration(BookEdition book,Reading start)
    {
        bool Can(Reading state,string command)=>StoryEngine.Available(book,state).Any(a=>a.Id==command);
        Reading Speak(Reading state)=>CharacterDialogue.Speak(book,state,Actor,"Undress for me.",null).State;
        Check.That(!Can(start,Move) && !Can(start,Resist),"physical access alone cannot begin an encounter");
        var proposed=Speak(start);
        Check.That(SocialDynamics.Transcript(proposed) is { Exchange.Pursuit:"attempt",Detail:{} words } &&
            words.Contains(Attempt) && proposed.SceneId==Origin && proposed.Minute==0 &&
            Can(proposed,Move) && Can(proposed,Resist) && proposed.PersonalItems.Count==0,
            "an attempt leaves the viewpoint in place with a real choice");
        var restored=JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(proposed))!;
        var stayed=StoryEngine.Apply(book,restored,Resist);
        Check.That(!Can(stayed,Move) && !Can(stayed,Resist) && stayed.SceneId==Origin && stayed.Minute==0 &&
            Situations.Last(stayed,"tokens")?.Value==1,"resistance closes the route without a charge");
        var repeated=Speak(stayed);
        Check.That(!Can(repeated,Move) && repeated.SocialHistory.Count(h=>h.Exchange?.Pursuit=="attempt")==1,
            "repeating a demand cannot replay a spent attempt");
        var stale=restored with {Facts=["position"]};
        Check.That(!Can(stale,Move) && Can(stale,Resist),"a changed route is rechecked without removing resistance");
        Check.Throws<InvalidOperationException>(()=>StoryEngine.Apply(book,stale,Move),"a stale go button cannot force travel");
        var moved=StoryEngine.Apply(book,restored,Move);
        Check.That(moved.SceneId==Destination && moved.Minute==3 && Situations.Last(moved,"tokens")?.Value==0 &&
            moved.PersonalItems.Count==0 && moved.Turns[^1].ActionId==Move,
            "the chosen route pays the authored time and cost without taking or using the item");
        var published=new PublishedBook(book,new WorldGuide(),"lodge",new Dictionary<string,string>());
        var reader=new ReaderTurn(()=>null,(p,s,_)=>Task.FromResult(MenuComposer.Local(p,s)),(_,_,_)=>null);
        SavedRun Advance(SavedRun prior,string? id,string? text)=>reader.AdvanceAsync(published,prior,
            new(Guid.NewGuid(),prior.State.Revision,id,false,null,null),text).GetAwaiter().GetResult();
        var archive=ReaderTurn.Open(published,start,MenuComposer.Local(published,start));
        archive=Advance(archive,null,"I tell Joss to undress for me.");
        Check.That(archive.Moments[^1].Menu is {Count:<=4} offered && offered.Any(c=>c.Id==Move) &&
            offered.Any(c=>c.Id==Resist),"the contact response keeps both physical choices in the live menu");
        archive=Advance(archive,Resist,null);
        var fork=ReaderLibrary.ForkSnapshot(archive,1);
        Check.That(Can(fork.State,Move) && !Can(archive.State,Move) &&
            !Can(ReaderLibrary.ForkSnapshot(archive,0).State,Move),
            "forks reopen the decision only after the actual contact attempt");
        var tookRoute=Advance(fork,Move,null);
        Check.That(tookRoute.State.SceneId==Destination && tookRoute.State.Minute==3 &&
            Situations.Last(tookRoute.State,"tokens")?.Value==0,"the reader's other branch pays for the actual route");
    }
}
