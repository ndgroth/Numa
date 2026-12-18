using System.Text.Json;
using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;

namespace Numa.Checks;

internal static class EvolvingWorldChecks
{
    private const string Source="At the second pull the stored force lights the lamp after one minute. Practice eases the pull. " +
        "Miri learns the rhythm. Nell watches Miri to decide whether to join in.";
    private const string Topic="private-rhythm";
    private const string Unseen="Nell has begun to trust Miri.";
    private static BookEdition Edition(bool blind=false)
    {
        StoryEventRule Plan(string id,string actor,int delay,string plan)=>new(id,null,actor,"loft","Prepare "+id)
            { OnEntry=["loft"],PlanId=plan,Delay=delay,Evidence=Source };
        return new()
        {
            Id="tides",Edition="1.0",FormatVersion=12,Title="High water",Author="Writer",Cover="cover.png",
            Description="An evening at the tide mill.",StartScene="loft",
            NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},IncidentalPolicy=new(),
            Situations=[
                new("count","kei","Pulls"){InitialValue=0,Minimum=0},
                new("force","kei","Stored force"){InitialValue=0,Minimum=0},
                new("light","kei","Lamp"){InitialValue=0,Minimum=0,Maximum=1}
            ],
            EventRules=[
                new("charge",null,"kei","loft","Store the force.")
                    {Crossing=new("count"){AtLeast=2},SituationChanges=[new("force"){Delta=1}],Evidence=Source},
                new("shine",null,"kei","loft","Light the lamp.")
                    {Crossing=new("force"){AtLeast=1},Delay=1,SituationChanges=[new("light"){Set=1}],
                        Evidence=Source,Discoveries=[new("loft","The lamp comes on.")]},
                new("listen",new("loft","pull"),"miri","loft","Keep time."){Practice=new("beat",1),Evidence=Source},
                Plan("solo","miri",4,"play"),
                Plan("invite","miri",4,"play") with { Preference=new("beat"),Witnesses=["nell"],
                    Reactions=[new("nell",Unseen,Trust:1)],Discoveries=[new("loft","Miri raises the second bow.")] },
                Plan("join","nell",5,"answer") with {RelationshipRequires=new("miri","trust",1),
                    Discoveries=[new("loft","A second rhythm joins the first.")]},
                Plan("decline","nell",5,"answer")
            ],
            Scenes=[
                new(){Id="loft",Title="Rope",Location="Mill",ViewpointId="kei",ViewpointName="Kei",Chapter=1,Passage=Source,
                    People=[new(){Id="miri",Name="Miri"},new(){Id="nell",Name="Nell",ObservesActions=true}],
                    World=new(){
                        WitnessSenses=new Dictionary<string,IReadOnlyList<string>> {["nell"]=blind ? [] : ["sight"]},
                        Development=[
                            new("grip","ability","The pull costs me effort.","The stroke feels easy.")
                                {Threshold=2,Experiences=[new("pull",1)]},
                            new("ease","confidence","I need a cue.","I can begin on my own.")
                                {Threshold=2,Experiences=[new("pull",1)],After=["start"]},
                            new("beat","habit","Miri waits for the beat.","Miri leads the rhythm.")
                                {ActorId="miri",Threshold=2}
                        ],
                        Body=new("worker","Upright",2,5,[new("pull"){Effort=2,Practice=new("grip",1,"Practice eases the pull.")}])
                    },
                    Actions=[
                        new(){Id="pull",Label="Pull the cord",Passage="I pull the cord.",Minutes=1,
                            SituationChanges=[new("count"){Delta=1}],Topic=Topic},
                        new(){Id="start",Label="Set the rhythm",Passage="I tap out the rhythm.",Topic=Topic,Minutes=1},
                        new(){Id="drain",Label="Drain the reserve",Passage="I release the stored force.",
                            SituationChanges=[new("force"){Set=0}]},
                        new(){Id="visit",Label="Visit the workshop",Passage="I take the stairs.",To="shop"},
                        new(){Id="leave",Label="Go home",Passage="I take the road home.",To="home"}
                    ]},
                new(){Id="shop",Title="The bench",Location="Workshop",ViewpointId="kei",ViewpointName="Kei",Chapter=2,
                    Passage="A row of small bells hangs from the beam.",
                    Actions=[
                        new(){Id="ring",Label="Test a bell",Passage="I try the smallest bell.",Topic=Topic},
                        new(){Id="admit",Label="Join the bell makers",To="guild",Passage="I take the empty place by the fire.",
                            Pursuit=new(Topic,3,2),SituationRequires=[new("light"){AtLeast=1}]},
                        new(){Id="end",Label="Take the road",To="home",Passage="I leave the mill."}
                    ]},
                new(){Id="home",Title="Road",Location="Road",ViewpointId="kei",ViewpointName="Kei",
                    Passage="I walk home with the tide.",Ending=true},
                new(){Id="guild",Title="The new apprentice",Location="Mill",ViewpointId="kei",ViewpointName="Kei",
                    Passage="At high tide I join the bell makers.",Ending=true}
            ]
        };
    }

    private static void CheckRules()
    {
        var edition=Edition();
        var state=StoryEngine.Start(edition);
        Reading Act(Reading before,string id)=>StoryEngine.Apply(edition,before,id);
        bool Can(Reading before,string id)=>StoryEngine.Available(edition,before).Any(a=>a.Id==id);
        var once=Act(state,"pull");
        var twice=Act(once,"pull");
        Check.That(!Can(once,"start") && Can(twice,"start") && twice.BodyHistory[^1].Fatigue==4 &&
            twice.Events.Any(e=>e.RuleId=="shine" && e.Outcome==EventOutcome.Pending) &&
            twice.SituationHistory.Single(s=>s.SituationId=="force" && s.Cause==SituationCause.Event).Value==1,
            "a precise threshold links two situations without pre-empting a delayed effect");
        Check.That(!EmergentThreads.Advanced(edition,twice),"one repeated action cannot earn a new plot direction");
        var drained=Act(twice,"drain");
        Check.That(drained.Events.Single(e=>e.RuleId=="shine").Outcome==EventOutcome.Cancelled,
            "an obsolete threshold cancels a pending link");
        var three=Act(twice,"pull");
        Check.That(three.BodyHistory[^1].Fatigue==5 && !Can(three,"pull") &&
            three.Events.Count(e=>e.RuleId=="charge")==1 && three.Events.Count(e=>e.RuleId=="shine")==1 &&
            StoryEvents.Causes(three,three.Events.FindIndex(e=>e.RuleId=="shine")).Select(e=>e.RuleId)
                .SequenceEqual(["charge","shine"]),"learned effort applies to the next act and a threshold does not repeat");
        var started=Act(three,"start");
        Check.That(EmergentThreads.Advanced(edition,started) &&
            StoryEngine.CurrentBeats(edition,started).Any(b=>b.Kind=="emergent" && b.ArcTitle=="Pull the cord" &&
                b.BeatTitle=="Set the rhythm") && !JsonSerializer.Serialize(EmergentThreads.Visible(edition,started)).Contains(Topic),
            "an emerging arc uses actual visible labels and keeps private topic keys out of context");
        var repeat=Act(started,"start");
        Check.That(!EmergentThreads.Advanced(edition,repeat) && EmergentThreads.Visible(edition,repeat).Any(),
            "a repeated step preserves an existing thread without creating another independent offer");
        var firstStep=ReadingConcepts.Propose(edition,state,new ConceptRule("Rhythm",Source,"Slow",
            [new("Slow"),new("Quick")],[new("Slow","Double the beat","Quick","The rhythm quickens."),
            new("Quick","Halve the beat","Slow","The rhythm slows.")]),Source);
        var quick=ReadingConcepts.Commit(edition,state,firstStep,Source);
        var slowed=Act(quick,StoryEngine.Available(edition,quick).Single(a=>a.Label=="Halve the beat").Id);
        Check.That(EmergentThreads.Visible(edition,slowed).Single() is {ArcTitle:"Rhythm",BeatTitle:"Slow"},
            "a discovered thread gives the writer the reviewed meaning without the original request");
        var shop=Act(started,"visit");
        Check.That(!Can(shop,"admit") && Can(Act(shop,"ring"),"admit"),"an additional independent decision earns another ending");
        Check.Throws<InvalidOperationException>(()=>Act(shop,"admit"),"an unearned route cannot be committed by ID");
        var late=Act(shop,"ring");
        for(var i=0;i<130;i++) late=PhysicalItems.Wait(edition,late,"wait 1 minute")!.Value.State;
        Check.That(Can(JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(late))!,"admit"),
            "a qualified path remains available after the active writing window and a reload");
        var blind=Edition(true);
        var unseen=StoryEngine.Apply(blind,StoryEngine.Apply(blind,StoryEngine.Start(blind),"pull"),"pull");
        unseen=PhysicalItems.Wait(blind,unseen,"wait 10 minutes")!.Value.State;
        Check.That(unseen.Events.Any(e=>e.RuleId=="decline" && e.Outcome==EventOutcome.Applied) &&
            unseen.SocialHistory.Count==0 && !unseen.CharacterMemories.Any(m=>m.CharacterId=="nell" && m.EventId=="invite"),
            "a witness without the necessary sense never acquires the response");

        var cyclic=Edition();
        cyclic.EventRules[1]=cyclic.EventRules[1] with {SituationChanges=[new("count"){Set=3}]};
        Check.Throws<BookValidationException>(cyclic.Validate,"cyclic threshold chain");
        var uncited=Edition();
        uncited.EventRules[0]=uncited.EventRules[0] with {Evidence="An unmentioned outcome."};
        Check.Throws<BookValidationException>(uncited.Validate,"unknown evidence");
        var forged=Edition();
        forged.EventRules[2]=forged.EventRules[2] with {Practice=new("grip",1)};
        Check.Throws<BookValidationException>(forged.Validate,"cannot adjust another actor's learned ability");
    }

    private static async Task CheckIndependentOffer(PublishedBook edition)
    {
        var scene=PreviewNavigation.Open(edition,edition.StartReading(null));
        scene=await PreviewNavigation.AdvanceAsync(edition,scene,"pull",null,()=>null);
        scene=await PreviewNavigation.AdvanceAsync(edition,scene,"pull",null,()=>null);
        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,_)=ProviderStub.Services(http,true);
        int threads=0,reviews=0;
        provider.Reply=(instruction,data)=>
        {
            Check.That(!data.GetRawText().Contains(Unseen) && !data.GetRawText().Contains(Topic),
                "a fresh branch cannot leak internal grouping or offscreen relationships");
            if(data.TryGetProperty("threads",out var visible))
            {
                threads=visible.GetArrayLength();
                return """
                {"accepted":true,"title":"Listen to the pattern","location":"Mill","objectChanges":[],
                 "passage":"The rope hums with the rhythm of the tide.",
                 "choices":[{"label":"Stay for the season","outcome":"I stay for the season. I must learn the tide.",
                    "commitment":"I stay for the season.","objective":"I must learn the tide.",
                    "next":[{"label":"Stay through high water","outcome":"I keep the rhythm through high water."}]}]}
                """;
            }
            if(data.TryGetProperty("context",out _) && data.TryGetProperty("choices",out _) &&
                data.TryGetProperty("passage",out _))
            {
                reviews++;
                return """{"opening":true,"choices":[true,true]}""";
            }
            return "{}";
        };
        var offered=await PreviewNavigation.AdvanceAsync(edition,scene,null,"Set the rhythm",()=>writer);
        Check.That(threads>0 && reviews==1 && offered.Moments[^1].OfferedDetour!=null && offered.State.Branch==null,
            "a recurring thread can propose a reviewed new route without committing it");
        var saved=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(offered))!;
        var opened=await PreviewNavigation.AdvanceAsync(edition,saved,ReaderDetours.FollowDetour,null,()=>null);
        var committed=await PreviewNavigation.AdvanceAsync(edition,opened,"detour-0",null,()=>null);
        var ended=await PreviewNavigation.AdvanceAsync(edition,committed,"detour-0",null,()=>null);
        Check.That(ended.State.Branch?.EndingRevision==ended.State.Revision && ended.Moments[^1].Detour?.Ending==true &&
            saved.State.Branch==null && committed.State.Branch?.Commitment=="I stay for the season.",
            "accepted independent chapters and endings replay offline and leave the earlier route intact");
    }

    internal static async Task RunAsync()
    {
        CheckRules();
        var root=Directory.CreateTempSubdirectory("numa-evolving-");
        try
        {
            var book=Edition();
            await File.WriteAllBytesAsync(Path.Combine(root.FullName,"book.json"),
                JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName,"world.json"),"""{"entries":[]}""");
            var assets=root.CreateSubdirectory("assets");
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
            var catalog=new BookCatalog(root.FullName);
            await CheckIndependentOffer(catalog.Current("tides"));
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var store=new MemoryStore();
            var reader=new ReaderLibrary(catalog,store,new TestIdentity("tide-test"),writer,menus);
            var start=await reader.StartAsync(book.Id);
            var first=await reader.CustomAsync(start.Id,0,"Pull the cord");
            var twice=await reader.CustomAsync(start.Id,1,"Pull the cord",first.SubmissionId);
            var retry=await reader.CustomAsync(start.Id,1,"Pull the cord",first.SubmissionId);
            Check.That(twice.Revision==2 && retry.Revision==2,"retransmission cannot repeat practice or a consequence");
            var awakened=await reader.CustomAsync(start.Id,2,"Set the rhythm");
            var reached=await reader.CustomAsync(start.Id,awakened.Revision,"wait 10 minutes");
            var state=(await store.GetAsync("tide-test",start.Id)).Save.State;
            Check.That(state.Events.Single(e=>e.RuleId=="invite").Decisions?.Select(d=>d.RuleId).SequenceEqual(["solo","invite"])==true &&
                state.Events.Single(e=>e.RuleId=="join").Decisions?.Select(d=>d.RuleId).SequenceEqual(["decline","join"])==true &&
                SocialDynamics.Attitude(state,"nell","miri").Trust==1 && !reached.KnownFacts.Contains(Unseen) &&
                !SocialDynamics.Visible(book,book.Scenes[0],state).Contains(Unseen),
                "two off-screen actors revise plans using their own histories without revealing private judgments");
            var shop=await reader.CustomAsync(start.Id,reached.Revision,"Visit the workshop");
            var played=await reader.CustomAsync(start.Id,shop.Revision,"Test a bell");
            var ending=await reader.CustomAsync(start.Id,played.Revision,"Join the bell makers");
            var other=await reader.ForkAsync(start.Id,first.Revision);
            var alternate=await reader.CustomAsync(other.Id,other.Revision,"wait 10 minutes");
            var branch=(await store.GetAsync("tide-test",other.Id)).Save.State;
            var alternateShop=await reader.CustomAsync(other.Id,alternate.Revision,"Visit the workshop");
            var last=await reader.CustomAsync(other.Id,alternateShop.Revision,"Test a bell");
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(other.Id,last.Revision,"Join the bell makers"),
                "an earlier branch cannot import a later apprenticeship");
            var road=await reader.CustomAsync(other.Id,last.Revision,"Take the road");
            Check.That(ending.Ended && road.Ended && ending.SceneTitle!=road.SceneTitle && branch.Events.Any(e=>e.RuleId=="solo" &&
                e.Outcome==EventOutcome.Applied) && branch.Events.All(e=>e.RuleId is not ("invite" or "join" or "charge")) &&
                branch.SocialHistory.Count==0 && provider.Calls==0,"causal chains and independent endings survive reader forks");
            Console.WriteLine("Passed causal thresholds, offscreen learning, adaptive effort, private reactions and earned endings.");
        }
        finally {root.Delete(true);}
    }
}
