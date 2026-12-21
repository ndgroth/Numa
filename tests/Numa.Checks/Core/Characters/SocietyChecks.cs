using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class SocietyChecks
{
    private const string Pact="The keeper accepts only a signal from the small chime within five minutes.";
    private const string Local="The council opens a berth every two minutes. The records office must take priority. " +
        "Ren and Val discuss their plans outside the office. Val can check the lamp if Ren agrees. Rehearsals need a two-minute gap. " +
        "Four idle minutes undo a step of practice but the first step always remains.";

    private static BookEdition Edition(bool negotiate=true,bool barrier=false,bool eligible=true)
    {
        ScenePerson Person(string id,string name,bool watch=true)=>new()
        { Id=id,Name=name,CanConverse=true,SubjectName="Ari",ObservesActions=watch,HearsSpeech=true };
        var social=new SocialRules
        {
            Conversations=[new("terms","signal",[new("ren","ari","say","Only if you ring the chime by minute 5.")])
                {WhenAddressed=true,WhenNegotiating="offered",Repeat=true}]
        };
        var training=new Adaptation(2,4,1,"Rehearsals need a two-minute gap. Four idle minutes undo a step of practice but the first step always remains.");
        var workshops=new SceneWorld
        {
            Social=negotiate?social:null,
            Development=[
                new("timing","ability","The chime feels heavy.","The chime is easy to sound.")
                    {Threshold=2,Adaptation=training,Experiences=[new("practise",1)]},
                new("confidence","confidence","I need a reminder.","I can begin.")
                    {Threshold=2,Adaptation=training,Experiences=[new("practise",1)],After=["conduct"]}
            ],
            Body=new("worker","Standing",2,9,[new("chime"){Effort=2,Practice=new("timing",1,"Rehearsals need a two-minute gap.")}])
        };
        StoryEventRule Bid(string id,string actor,int priority,string fact)=>new(id,null,actor,"office","Use the free berth.")
        {
            Delay=3,OnEntry=["office"],Contest=new("berth",priority),Evidence=Local,Add=[fact]
        };
        return new()
        {
            Id="estuary-office",Edition="1.0",FormatVersion=12,Title="Last Signal",Author="Fixture",Cover="cover.png",
            Description="One evening.",StartScene="office",NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},
            IncidentalPolicy=new(),
            Facts=[
                new(){Id="val-used",Kind="event",Label="Val took the berth.",KnownTo=["val"]},
                new(){Id="ren-used",Kind="event",Label="Ren took the berth.",KnownTo=["ren"]},
                new(){Id="pass",Kind="event",Label="Ren has a pass.",KnownTo=["ren"]}
            ],
            Situations=[new("berths","ari","Berths at the council")
                { InitialValue=0,Minimum=0,Maximum=8,KnownTo=["ari"] }],
            EventRules=[
                new("open",null,"ren","office","Release a berth.")
                {
                    OnEntry=["office"],Delay=2,Evidence=Local,
                    SituationChanges=[new("berths"){Delta=1}],Recurrence=new("local council",2,4)
                },
                new("discussion",null,"val","office","Discuss the work.")
                {
                    Delay=1,OnEntry=["office"],Evidence=Local,Topic="signal",
                    Exchange=[
                        new("val","ren","say","I promise to check the lamp within 6 minutes."){ Intent="support" },
                        new("ren","val","say","I accept."){Intent="support"}
                    ]
                },
                Bid("low","val",1,"val-used"),
                Bid("high","ren",5,"ren-used") with
                    { RelationshipRequires=null,Requires=eligible?[]:["pass"] }
            ],
            Scenes=[
                new(){Id="office",Title="Office",Location="The office",ViewpointId="ari",ViewpointName="Ari",Chapter=1,
                    Passage=Pact+" "+Local,People=[Person("ren","Ren"),Person("val","Val"),Person("sam","Sam",false)],
                    Communication=barrier ? new() {
                        ["val"]=new(){Speaks=["Vale"],Understands=["Vale"]},
                        ["ren"]=new(){Speaks=["Hill"],Understands=["Hill"]}
                    }:null,
                    World=workshops,
                    Actions=[
                        new(){Id="chime",Label="Ring the chime",Passage="I ring the small chime."},
                        new(){Id="practise",Label="Rehearse",Passage="I try the stroke."},
                        new(){Id="conduct",Label="Lead the work",Passage="I set the pace."},
                        new(){Id="leave",Label="Go to the beach",Passage="I walk downhill.",To="beach"},
                        new(){Id="other",Label="Follow Ren",Passage="I follow Ren.",To="counter"},
                        new(){Id="end",Label="Go home",Passage="I leave.",To="home"}
                    ]},
                new(){Id="counter",Title="Counter",Location="The counter",ViewpointId="ren",ViewpointName="Ren",Chapter=1,
                    Passage="Ari waits by the counter.",People=[new(){Id="ari",Name="Ari",CanConverse=true,SubjectName="Ren",
                        HearsSpeech=true,ObservesActions=true}],Actions=[
                        new(){Id="return",Label="Follow Ari",Passage="Ari takes over.",To="office"},
                        new(){Id="end",Label="Go home",Passage="I leave.",To="home"}
                    ]},
                new(){Id="beach",Title="Beach",Location="The beach",ViewpointId="ari",ViewpointName="Ari",Chapter=2,
                    Passage="There is no sign of anyone.",
                    Actions=[new(){Id="return",Label="Go inside",Passage="I return.",To="office"},
                        new(){Id="end",Label="Go home",Passage="I leave.",To="home"}]},
                new(){Id="home",Title="Home",Location="Home",ViewpointId="ari",ViewpointName="Ari",Chapter=3,
                    Passage="Home at last.",Ending=true}
            ]
        };
    }

    private static Reading Wait(BookEdition book,Reading state,int minutes)=>
        PhysicalItems.Wait(book,state,$"wait {minutes} minutes")!.Value.State;

    private static void Negotiation()
    {
        var book=Edition();
        var start=StoryEngine.Start(book);
        Reading Say(Reading state,string words,string recipient="ren")=>CharacterDialogue.Speak(book,state,recipient,words,null).State;
        Agreement Latest(Reading state,string actor="ari")=>Negotiations.Known(state,actor).First(p=>p.Debtor=="ari");
        var tentative=Say(start,"I might ring the chime.");
        Check.That(Negotiations.Known(tentative,"ari").Count==0 && SocialDynamics.Transcript(tentative)==null,
            "a tentative line cannot create an offer or trigger an authored counteroffer");
        var offer=Say(start,"I promise to check the roof tomorrow.");
        Check.That(Latest(offer) is {Status:"countered",Terms:"ring the chime",Deadline:5} &&
            SocialDynamics.Transcript(offer)?.Detail?.Contains("Only if you ring")==true &&
            Negotiations.Known(offer,"sam").Count==0 &&
            offer.CharacterMemories.Any(m=>m.CharacterId=="sam" && m.Kind=="overheard-speech"),
            "an exact negotiated exchange distinguishes a witness from a contracting party");
        var declined=Say(offer,"No deal.");
        Check.That(Latest(declined).Status=="declined" && Latest(offer).Status=="countered",
            "a counteroffer can be declined on one reading");
        var accepted=Say(offer,"I accept.");
        Check.That(Latest(accepted).Status=="accepted" && Negotiations.NextDeadline(book.Scenes[0],accepted)==5 &&
            Negotiations.Visible(book,book.Scenes[0],accepted).Any(t=>t.Contains("ring the chime") && t.Contains("accepted")),
            "a mutual decision preserves the deadline and visible terms");
        var snapshot=JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(accepted))!;
        var onTime=Wait(book,snapshot,20);
        Check.That(onTime.Minute==5,"waiting stops at a promise deadline");
        var kept=StoryEngine.Apply(book,onTime,"chime");
        var keptAgain=StoryEngine.Apply(book,kept,"chime");
        Check.That(Latest(kept,"ren").Status=="fulfilled" && SocialDynamics.Attitude(keptAgain,"ren","ari").Trust==1 &&
            SocialDynamics.Attitude(keptAgain,"sam","ari").Trust==0 && Latest(snapshot).Status=="accepted",
            "only a witnessed completion changes trust, once");
        var missed=Wait(book,onTime,1);
        Check.That(Latest(missed).Status=="overdue" && Latest(StoryEngine.Apply(book,missed,"chime")).Status=="overdue" &&
            SocialDynamics.Attitude(missed,"ren","ari").Trust==-1,
            "late performance cannot retroactively meet the prior deadline");
        var claimed=Say(accepted,"I have kept my promise.");
        Check.That(Latest(claimed).Status=="claimed" && claimed.StateUnchanged(accepted),
            "an unsupported report cannot manufacture delivery");
        var broken=Say(accepted,"I broke my promise.");
        var disputed=Say(broken,"I kept my promise.");
        Check.That(Latest(disputed).Status=="contradicted" && SocialDynamics.Attitude(disputed,"ren","ari").Suspicion==1,
            "a listener can distinguish a contradicted statement from the underlying event");
        var amendment=Say(accepted,"I promise to send a note instead.");
        Check.That(Negotiations.Known(amendment,"ari").Any(p=>p.Status=="accepted") &&
            Negotiations.Known(amendment,"ari").Any(p=>p.Status=="countered"),"a counterproposal preserves the existing duty");
        var amended=Say(amendment,"I agree.");
        Check.That(Negotiations.Known(amended,"ari").Count(p=>p.Status=="accepted")==1 &&
            Negotiations.Known(amended,"ari").Any(p=>p.Status=="superseded"),"accepting a new agreement retires its predecessor");
        var carry=Negotiations.Carry(accepted,start,new HashSet<string>{"ari","ren"});
        Check.That(Latest(carry).Deadline==5 && Latest(carry).Origin<0 &&
            Negotiations.Known(Negotiations.Carry(accepted,start,new HashSet<string>{"ari"}),"ari").Count==0,
            "cross-volume promises require both parties and new distinct identifiers");
    }

    private static bool StateUnchanged(this Reading result,Reading parent)=>result.Facts.SequenceEqual(parent.Facts) &&
        result.PersonalItems.SequenceEqual(parent.PersonalItems) && result.Minute==parent.Minute;

    private static void Offscreen()
    {
        foreach(bool barrier in new[]{false,true})
        {
            var book=Edition(false,barrier);
            var first=StoryEngine.Apply(book,StoryEngine.Start(book),"leave");
            var remote=Wait(book,first,12);
            var conversation=remote.Events.Single(e=>e.RuleId=="discussion");
            Check.That(conversation.Outcome==(barrier?EventOutcome.Cancelled:EventOutcome.Applied) &&
                !remote.CharacterMemories.Any(m=>m.CharacterId=="ari" && m.Item.Contains("lamp")) &&
                Negotiations.Known(remote,"ari").Count==0 &&
                SocialDynamics.Attitude(remote,"ren","val").Trust==(barrier?0:1),
                "a remote exchange is private and depends on a shared language");
            if(!barrier)
                Check.That(Negotiations.Known(remote,"ren").Any(p=>p.Debtor=="val" && p.Terms=="check the lamp" &&
                    p.Deadline==7 && p.Status=="overdue"),"a remote pact can be formed and fall due during one wait");
            Check.That(remote.Facts.Contains("ren-used") && !remote.Facts.Contains("val-used") &&
                remote.Events.Single(e=>e.RuleId=="low").Outcome==EventOutcome.Cancelled,
                "a later-declared feasible rival has priority over an earlier claimant");
            Check.That(remote.Events.Where(e=>e.RuleId=="open").Select(e=>e.DueMinute).SequenceEqual([2,4,6,8]) &&
                remote.SituationHistory.Last().Value==4 && Wait(book,remote,60).SituationHistory.Last().Value==4,
                "a finite public process progresses in story time and stops after four events");
        }
        foreach(var barrier in new[]{true,false})
        {
            var meeting=Edition(false,barrier);
            meeting.EventRules.Add(new("service",null,"val","office","Perform the agreed inspection.")
                {OnEntry=["office"],Delay=4,Evidence=Local,Witnesses=["ren"],Fulfils=new("ren","check the lamp")});
            var result=Wait(meeting,StoryEngine.Apply(meeting,StoryEngine.Start(meeting),"leave"),12);
            Check.That(result.Events.Single(e=>e.RuleId=="service").Outcome==
                (barrier ? EventOutcome.Cancelled:EventOutcome.Applied) &&
                (barrier || Negotiations.Known(result,"ren").Single() is {Status:"fulfilled"} &&
                    SocialDynamics.Attitude(result,"ren","val").Trust==2) &&
                Negotiations.Known(result,"ari").Count==0,
                "a due witnessed task honours an earlier private agreement only if its parties understood one another");
        }
        var blocked=Edition(false,false,false);
        var other=Wait(blocked,StoryEngine.Start(blocked),4);
        Check.That(other.Facts.Contains("val-used") && !other.Facts.Contains("ren-used"),
            "a failed bid cannot reserve an unavailable opportunity");
        var invalid=Edition();
        invalid.EventRules[0]=invalid.EventRules[0] with { Recurrence=new("office",0,16) };
        Check.Throws<BookValidationException>(invalid.Validate,"zero-minute loops cannot be published");
    }

    private static void Practice()
    {
        var book=Edition();
        var one=StoryEngine.Apply(book,StoryEngine.Start(book),"practise");
        var repeated=StoryEngine.Apply(book,one,"practise");
        bool Ready(Reading r)=>StoryEngine.Available(book,r).Any(a=>a.Id=="conduct");
        Check.That(!Ready(repeated),"instant repeats cannot replace spaced practice");
        var spaced=StoryEngine.Apply(book,Wait(book,repeated,2),"practise");
        var relaxed=Wait(book,spaced,12);
        Check.That(Ready(spaced) && !Ready(relaxed) && StoryEngine.Apply(book,spaced,"chime").BodyHistory[^1].Fatigue==1 &&
            StoryEngine.Apply(book,relaxed,"chime").BodyHistory[^1].Fatigue==2,
            "confidence and physical effort reflect the active, practised level");
        Check.That(Ready(StoryEngine.Apply(book,relaxed,"practise")),"a retained step survives a long interval");
    }

    internal static async Task RunAsync()
    {
        Negotiation();
        Offscreen();
        Practice();
        var root=Directory.CreateTempSubdirectory("numa-society-");
        try
        {
            var book=Edition(false);
            await File.WriteAllBytesAsync(Path.Combine(root.FullName,"book.json"),
                JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName,"world.json"),"""{"entries":[]}""");
            var assets=root.CreateSubdirectory("assets");
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
            var catalog=new BookCatalog(root.FullName);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var store=new MemoryStore();
            var reader=new ReaderLibrary(catalog,store,new TestIdentity("society-test"),writer,menus);
            var first=await reader.StartAsync(book.Id);
            var proposed=await reader.CustomAsync(first.Id,first.Revision,"Tell Ren, Je promets de sonner la cloche dans 12 minutes.");
            var other=await reader.CustomAsync(first.Id,proposed.Revision,"Follow Ren");
            var agreed=await reader.CustomAsync(first.Id,other.Revision,"Tell Ari, J'accepte.",other.SubmissionId);
            var retry=await reader.CustomAsync(first.Id,other.Revision,"Tell Ari, J'accepte.",other.SubmissionId);
            var fork=await reader.ForkAsync(first.Id,proposed.History.Count-1);
            var accepted=(await store.GetAsync("society-test",first.Id)).Save.State;
            var earlier=(await store.GetAsync("society-test",fork.Id)).Save.State;
            Check.That(agreed.Revision==retry.Revision && Negotiations.Known(accepted,"ren").Single() is
                {Status:"accepted",Deadline:12} && Negotiations.Known(earlier,"ari").Single().Status=="offered",
                "a role switch accepts an offer without double settlement or changing the earlier fork");
            var edition=catalog.Current(book.Id);
            var start=PreviewNavigation.Open(edition,StoryEngine.Start(edition.Book));
            var preview=await PreviewNavigation.AdvanceAsync(edition,start,null,"Tell Ren, I promise to ring the chime tomorrow.",()=>null);
            Check.That(Negotiations.Known(preview.State,"ren").Single().Deadline==1440 && provider.Calls==0,
                "the ordinary preview records a direct offer without a model call");
            var (live,_)=ProviderStub.Services(http,true);
            var approved=false;
            var line="I accept.";
            provider.Reply=(instruction,data)=>
            {
                Check.That(!data.GetRawText().Contains("Ren has a pass.") && !data.GetRawText().Contains("ren-used"),
                    "the negotiator receives no hidden obligations or private prerequisites");
                return data.TryGetProperty("proposedReply",out _) ?
                    JsonSerializer.Serialize(new{grounded=true,consent=approved,unchangedTerms=true}) :
                    JsonSerializer.Serialize(new{reply=line});
            };
            Task<(StoryAction Action,Reading State)> Submit()=>ReaderActions.SpeakAsync(edition,start,"ren",
                "I promise to ring the chime by minute 5.",()=>live);
            var rejected=await Submit();
            Check.That(provider.Calls==2 && !rejected.Action.HasGeneratedReply &&
                Negotiations.Known(rejected.State,"ari").Single().Status=="offered",
                "a failed consent check leaves the original proposal open");
            approved=true;
            line="Only if you open every door by minute 1.";
            var changed=await Submit();
            Check.That(provider.Calls==3 && !changed.Action.HasGeneratedReply,
                "a model cannot change obligations or replace the object");
            line="Only if you ring the chime by minute 9.";
            var counter=await Submit();
            Check.That(provider.Calls==5 && counter.Action.HasGeneratedReply && Negotiations.Known(counter.State,"ari")
                .Single() is {Status:"countered",Deadline:9},"a verified counter can revise only the deadline");
            line="I accept.";
            var acceptedLive=await Submit();
            Check.That(provider.Calls==7 && acceptedLive.Action.HasGeneratedReply &&
                Negotiations.Known(acceptedLive.State,"ari").Single().Status=="accepted",
                "a live listener can explicitly accept a reviewed offer");
        }
        finally {root.Delete(true);}
        Console.WriteLine("Passed spoken terms, deferred decisions, private autonomous exchanges, competition, spaced practice and recurring changes.");
    }
}
