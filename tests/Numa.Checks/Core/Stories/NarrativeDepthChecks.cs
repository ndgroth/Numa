using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class NarrativeDepthChecks
{
    private const string Source="The workshop will close at dusk. There is a place for a coin in the brass bell. " +
        "A short note wakes the chime. A low note stills it.";
    private const string Conflict="I owe the bell maker one more visit.";
    private const string Reminder="The empty slot brings back my promise.";
    private const string Reward="The slot remains empty where I gave up my last coin.";
    private const string Earlier="The map shows an old crossing.";
    private const string Secret="The courier has arrived.";

    private static BookEdition Edition(bool invalid=false)=>new()
    {
        Id="maker",Edition="1.0",FormatVersion=12,Title="Bell",Author="Writer",Cover="cover.png",StartScene="workshop",
        Description="A return before dusk.",NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},
        IncidentalPolicy=new(),Situations=[new("tokens","protagonist","Tokens"){InitialValue=1,Minimum=0}],
        Calendar=new(){Routines=[new("chime","workshop",7,0,"The clock strikes seven.",Source,Interrupt:true)]},
        Scenes=[
            new()
            {
                Id="workshop",Title="Workshop",Location="Yard",PlaceId="yard",Chapter=1,ViewpointName="Alix",Passage=Source,
                Actions=[
                    new(){Id="pledge",Label="Promise to come back",Passage="I make a promise."},
                    new(){Id="give",Label="Give up the coin",Passage="I leave my coin behind.",
                        SituationChanges=[new("tokens"){Delta=-1,KnownTo=["protagonist"]}]},
                    new(){Id="recall",Label="Examine the slot",Passage="I look inside the slot."},
                    new(){Id="focus",Label="Study the rim",Passage="I study the rim."},
                    new(){Id="withdraw",Label="Withdraw my promise",Passage="I withdraw my promise."},
                    new(){Id="return",Label="Honour my promise",Passage="I come back in time."},
                    new(){Id="first",Label="Prepare the bell",Passage="I prepare the bell.",Topic="craft"},
                    new(){Id="last",Label="Finish the bell",Passage="I finish the bell.",Topic="craft"},
                    new(){Id="pass",Label="Watch the wall",Passage="I watch."},
                    new(){Id="other",Label="Follow Ivo",Passage="I look on.",To="path"},
                    new(){Id="payoff",Label="Take the bell home",Passage="I take the bell home.",To="home"},
                    new(){Id="end",Label="Leave alone",Passage="I walk home alone.",To="road"}
                ],
                World=new()
                {
                    Narrative=[
                        new("visit","pledge","seed",invalid?"A different day.":Source,Conflict)
                            { WithinMinutes=45,OnExpiry="The workshop has closed." },
                        new("visit","give","cost",Source,"My only coin has gone."),
                        new("visit","recall","remind",Source,Reminder),
                        new("visit","return","resolve",Source,"I have kept my word."),
                        new("visit","withdraw","abandon",Source,"I give up the visit."),
                        new("visit","payoff","ending",Source,Reward){RequiresStatus="resolved",MinimumCosts=1}
                    ],
                    Reality=new(){Impressions=[new("skill","protagonist","clue","I know where to look."){ActionId="focus"}]},
                    Perceptions=[new("sight","I notice a small weld."){When=new("skill","observed"),Evidence=Source}]
                }
            },
            new()
            {
                Id="path",Title="Lane",Location="Yard",PlaceId="yard",Chapter=1,ViewpointId="ivo",ViewpointName="Ivo",Passage=Source,
                Actions=[new(){Id="back",Label="Follow Alix",Passage="I turn back.",To="workshop"},
                    new(){Id="rest",Label="Rest here",Passage="I rest."}],
                World=new(){Perceptions=[new("sight","A line of rust stains the bell.")]}
            },
            new(){Id="road",Chapter=2,Title="Road",Location="Road",Passage="A cold evening.",Ending=true},
            new(){Id="home",Chapter=2,Title="Home",Location="Home",Passage="A quiet supper.",Ending=true}
        ]
    };

    internal static async Task RunAsync()
    {
        Check.Throws<BookValidationException>(()=>Edition(true).Validate(),"narrative rules require exact evidence");
        var book=Edition();
        var run=StoryEngine.Start(book);
        Reading Act(Reading r,string id)=>StoryEngine.Apply(book,r,id);
        bool Can(Reading r,string id)=>StoryEngine.Available(book,r).Any(a=>a.Id==id);
        var room=book.Scenes[0];
        Check.That(!Can(run,"payoff") && !WorldRules.Observations(room,run).Any() &&
            !PassageSafety.Allows(book,room,run,Reminder),"an unearned memory or perception cannot become a disclosure");
        var learned=Act(run,"focus");
        Check.That(WorldRules.Observations(room,learned).Contains("I notice a small weld."),"personal experience changes interpretation");
        var seeded=Act(learned,"pledge");
        var watched=Act(seeded,"other");
        Check.That(WorldRules.Observations(book.Scenes[1],watched).SequenceEqual(["A line of rust stains the bell."]) &&
            NarrativeDepth.ReaderRecollection(book,watched).Any(s=>s.Contains(Conflict)) &&
            !CharacterReality.Visible(book,book.Scenes[1],watched).Any(s=>s.Contains(Conflict)) &&
            StoryEngine.CurrentBeats(book,watched).Count==0 && !Can(watched,"clock:decision"),
            "previously played knowledge belongs to the reader without crossing into this viewpoint or revealing a deadline");
        Check.That(NarrativeDepth.ReaderRecollection(book,watched).Any(s=>s.Contains("Study the rim")) &&
            !NarrativeDepth.ReaderRecollection(book,watched).Any(s=>s.Contains("Give up the coin")),
            "a co-located reader recalls only the other viewpoint's actual previous actions");
        var prior=Act(Act(watched,"back"),"first");
        ConceptRule mechanism=new("Chime",Source,"Still",[new("Still"),new("Awake")],
            [new("Still","Play a short note","Awake","The chime wakes."),
             new("Awake","Play the low note","Still","The chime falls still.")]);
        var proposed=ReadingConcepts.Propose(book,prior,mechanism,Source);
        prior=ReadingConcepts.Commit(book,prior,proposed,Source);
        for(int i=0;i<205;i++) prior=Act(prior,"pass");
        prior=JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(prior))!;
        Check.That(!StoryEngine.CurrentBeats(book,prior).Any(p=>p.ArcTitle==Conflict),
            "dormant work stays outside the immediate recommendations");
        var longTerm=Act(prior,"last");
        Check.That(StoryEngine.CurrentBeats(book,longTerm).Any(p=>p.ArcTitle=="Prepare the bell" && p.BeatTitle=="Finish the bell"),
            "a fresh action can revive a topic older than the writing window");
        var lowNote=StoryEngine.Available(book,longTerm).Single(a=>a.Label=="Play the low note");
        var quiet=Act(longTerm,lowNote.Id);
        Check.That(EmergentThreads.Visible(book,quiet).Any(p=>p is { ArcTitle:"Chime",BeatTitle:"Still" }),
            "a mechanism discovered in this reading resurfaces after dormancy without replaying its original prompt");
        var reminded=Act(longTerm,"recall");
        Check.That(StoryEngine.CurrentBeats(book,reminded).Any(p=>p.ArcTitle==Conflict && p.BeatTitle==Reminder) &&
            CharacterReality.Observations(book,room,reminded).Contains(Reminder),"a matching cue recalls an earlier commitment");
        var abandoned=Act(reminded,"withdraw");
        Check.That(!Can(abandoned,"return") && !Can(abandoned,"payoff") && !Can(abandoned,"clock:decision"),
            "abandonment stops pending work in this fork");
        var unearned=Act(reminded,"return");
        Check.That(!Can(unearned,"payoff") && Can(unearned,"end"),"a promise without the sacrifice has a different ending");
        var given=Act(reminded,"give");
        Check.That(!Can(given,"give") && !Can(given,"payoff"),"one cost is counted once and still requires the return");
        var earned=Act(given,"return");
        Check.That(Can(earned,"payoff") && Can(earned,"end") && NarrativeRhythm.For(book,room,earned).Pace=="aftermath",
            "the character can take an earned ending and retain the independent route");
        var finale=Act(earned,"payoff");
        Check.That(finale.SceneId=="home" && CharacterReality.Observations(book,book.Scenes[^1],finale).Contains(Reward),
            "the ending pays off the real cost");
        var stopped=Act(seeded,"clock:decision");
        Check.That(stopped.Minute==7 && stopped.ClockHistory.Single().Interrupted,"time compression stops at a witnessed interrupt");
        var close=PhysicalItems.Wait(book,stopped,"wait 30 minutes")!.Value.State;
        Check.That(NarrativeRhythm.For(book,room,close).Pace=="urgent","an imminent known deadline changes pacing");
        var expired=PhysicalItems.Wait(book,close,"wait 60 minutes")!.Value.State;
        Check.That(expired.Minute==45 && CharacterReality.Interrupted(expired) && !Can(expired,"return") &&
            CharacterReality.Observations(book,room,expired).Contains("The workshop has closed."),
            "an ordinary wait stops precisely at a decision deadline");
        await TestReader(book);
        Chronology();
        Console.WriteLine("Passed dormant threads, paid and unfulfilled endings, observer-specific recognition, time compression and linked chronology.");
    }

    private static async Task TestReader(BookEdition edition)
    {
        var root=Directory.CreateTempSubdirectory("numa-narrative-");
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root.FullName,"book.json"),
                JsonSerializer.SerializeToUtf8Bytes(edition,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName,"world.json"),"""{"entries":[]}""");
            var assets=root.CreateSubdirectory("assets");
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,edition.Cover));
            var catalog=new BookCatalog(root.FullName);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (offline,menu)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("narrative-test"),offline,menu);
            var start=await reader.StartAsync(edition.Id);
            var pledged=await reader.CustomAsync(start.Id,start.Revision,"Promise to come back");
            var paid=await reader.CustomAsync(start.Id,pledged.Revision,"Give up the coin");
            var done=await reader.CustomAsync(start.Id,paid.Revision,"Honour my promise");
            var ending=await reader.CustomAsync(start.Id,done.Revision,"Take the bell home");
            var fork=await reader.ForkAsync(start.Id,1);
            var changed=await reader.CustomAsync(fork.Id,fork.Revision,"Withdraw my promise");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(fork.Id,changed.Revision,"Take the bell home"),
                "an earlier fork cannot inherit a paid cost");
            var other=await reader.CustomAsync(fork.Id,changed.Revision,"Leave alone");
            Check.That(ending.Ended && ending.Paragraphs.Contains(Reward) && other.Ended && !other.Paragraphs.Contains(Reward) &&
                (await reader.GetAsync(start.Id)).Paragraphs.SequenceEqual(ending.Paragraphs),
                "different endings remain distinct after reload and branching");
            var book=catalog.Current(edition.Id);
            var preview=PreviewNavigation.Open(book,book.StartReading(null));
            preview=await PreviewNavigation.AdvanceAsync(book,preview,null,"Promise to come back",()=>null);
            preview=await PreviewNavigation.AdvanceAsync(book,preview,null,"Follow Ivo",()=>null);
            var (writer,_)=ProviderStub.Services(http,true);
            provider.Reply=(_,input)=>
            {
                Check.That(!input.GetRawText().Contains(Conflict),"a reader-only memory cannot leak into prose generation");
                return "{}";
            };
            await PreviewNavigation.AdvanceAsync(book,preview,null,"Rest here",()=>writer);
            Check.That(provider.Calls>0,"the provider boundary was exercised");
        }
        finally {root.Delete(true);}
    }

    private static BookEdition Volume(string id,int order,string? previous,string? next,bool withExit=false,
        VolumeLegacy? legacy=null)=>new()
    {
        Id=id,Edition="1.0",FormatVersion=legacy==null?12:BookEdition.LegacyFormat,Title="The crossing",Description="A crossing",Author="Writer",Cover="cover.png",
        StartScene="port",NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},IncidentalPolicy=new(),
        Volumes=new()
        {
            Previous=previous==null?null:new(previous,"1.0"),Next=next==null?null:new(next,"1.0"),
            ExitScenes=next==null?[]:["shore"],Characters=["protagonist","maker"],Facts=["map","courier"],StableFacts=["map"],
            NarrativeKeys=["visit"],StoryOrder=order,Agreements=true,Legacies=legacy==null?null:[legacy]
        },
        Characters=[new(){Id="protagonist",Name="Alix"},new(){Id="maker",Name="Mina"}],
        Facts=[new(){Id="map",Kind="event",Label=Earlier,ReaderVisible=true},new(){Id="courier",Kind="event",Label=Secret,ReaderVisible=true},
            new(){Id="inheritance",Kind="event",Label="The workshop has been left to me.",KnownTo=["maker"],ReaderVisible=true}],
        Scenes=[new()
        {
            Id="port",Title="Port",Location="Quay",Passage="The ferry is crossing the bay.",
            World=new(){Narrative=withExit?
                [new("visit","start","seed","crossing the bay",Conflict)]:
                [new("visit","resolve","resolve","crossing the bay","I meet the bell maker.")]},
            Actions=withExit?
                [new(){Id="start",Label="Make an appointment",Passage="We arrange a meeting.",Add=["courier","map"]},
                    new(){Id="cross",Label="Cross the bay",Passage="I land.",To="shore"}]:
                [new(){Id="resolve",Label="Finish the crossing",Passage="I reach the door."},
                    new(){Id="cross",Label="Cross the bay",Passage="I land.",To="shore"}]
        },
        new(){Id="shore",Title="Shore",Location="Harbour",Passage="The day ends.",Ending=true}]
    };

    internal static void Legacies()
    {
        var link=new VolumeLegacy(new("crossing","1.0"),new("heirs","1.0"),"generation","protagonist","maker","courier","inheritance");
        var first=Volume("crossing",1,null,"heirs",true,link);
        var second=Volume("heirs",4,"crossing",null,false,link);
        first.Validate();
        second.Validate();
        var opening=StoryEngine.Start(first);
        var left=StoryEngine.Apply(first,opening,"cross");
        var right=StoryEngine.Apply(first,StoryEngine.Apply(first,opening,"start"),"cross");
        var result=VolumeContinuity.Continue(first,right,second);
        Check.That(result.Facts.Contains("inheritance") && result.PreviousVolume?.Inherited is ["inheritance"] &&
            !VolumeContinuity.Continue(first,left,second).Facts.Contains("inheritance"),"a witnessed decision changes a later generation");
        var earlier=Volume("heirs",0,"crossing",null,false,link);
        earlier.Validate();
        var missing=Volume("heirs",4,"crossing",null);
        missing.Validate();
        Check.That(!VolumeContinuity.Continue(first,right,earlier).Facts.Contains("inheritance") &&
            !VolumeContinuity.Continue(first,right,missing).Facts.Contains("inheritance"),"no unilateral or backwards legacy");
        Check.Throws<BookValidationException>(()=>Volume("heirs",4,"crossing",null,false,
            link with { Successor="protagonist",Kind="reputation" }).Validate(),"a legacy cannot broaden its audience");
    }

    private static void Chronology()
    {
        var first=Volume("main",10,null,"prologue",true);
        var prequel=Volume("prologue",1,"main","after");
        var sequel=Volume("after",12,"prologue",null);
        prequel.Validate();
        sequel.Validate();
        var ending=StoryEngine.Apply(first,StoryEngine.Apply(first,StoryEngine.Start(first),"start"),"cross");
        var agreement=new Agreement(1,"protagonist","maker","Return the bell",30,"accepted")
            {Proposer="protagonist",Audience=["protagonist","maker"]};
        ending=ending with { SocialHistory=[new(2,"shore","return","protagonist","maker","agreement"){Promise=agreement}] };
        var past=VolumeContinuity.Continue(first,ending,prequel);
        Check.That(past.Facts.SequenceEqual(["map"]) && past.ExperienceHistory.Count==0 && past.SocialHistory.Count==0 &&
            !StoryEngine.Available(prequel,past).Any(a=>a.Id=="resolve") && !PassageSafety.Allows(prequel,prequel.Scenes[0],past,Secret),
            "a prequel receives timeless facts but no later truth, agreement or unresolved future");
        var again=JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(past))!;
        var returned=VolumeContinuity.Continue(prequel,StoryEngine.Apply(prequel,again,"cross"),sequel);
        Check.That(returned.Facts.Contains("courier") && returned.Facts.Contains("map") && past.Facts.SequenceEqual(["map"]),
            "the timeline restores a linked fact when the story catches up and leaves the prequel alone");

        Check.That(StoryEngine.Available(sequel,returned).Any(a=>a.Id=="resolve") &&
            Negotiations.Known(returned,"protagonist").Single() is {Status:"accepted",Deadline:30},
            "an intervening prequel cannot consume the later agreement or a promised payoff");
        var related=Volume("prologue",10,"main",null);
        related.Validate();
        var parallel=VolumeContinuity.Continue(first,ending,related);
        Check.That(parallel.ExperienceHistory.Single().Revision==0 &&
            StoryEngine.Available(related,parallel).Any(a=>a.Id=="resolve") && StoryEngine.Apply(related,parallel,"resolve").Revision==1,
            "a related work explicitly opts into the returning viewpoint's unfinished thread");
        var mismatch=Volume("prologue",11,"other",null);
        mismatch.Validate();
        Check.That(!VolumeContinuity.Connects(first,ending,mismatch),"shared names never create an implicit volume link");
    }
}
