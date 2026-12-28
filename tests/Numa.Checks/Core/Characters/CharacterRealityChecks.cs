using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class CharacterRealityChecks
{
    private const string Name = "Davin Vale";
    private const string Private = "The courier hopes to conceal a missed appointment.";
    private const string Cue = "The courier smooths a cuff.";
    private const string Confirmed = "The seal and the stitch identify the messenger.";
    private const string Favoured = "Mira suspects another pattern from the dream.";
    private const string Gossip = "Orin says the courier found the parcel.";
    private const string Description = "A confidential family connection.";
    private const string Dream = "In the dream the stars flowed backwards.";

    internal static async Task RunAsync()
    {
        CheckPerspectives();
        CheckCouncils();
        await CheckSubtextAsync();
        await CheckReader();
        await CheckStudio();
        Console.WriteLine("Passed observer-specific identity, subjective clues, inference, group decisions, rumours, subtext and cast continuity.");
    }

    private static CharacterRealityRules Rules() => new()
    {
        Identities=[
            new("mira","keeper","The courier","uncertain") { Aliases=["courier"] },
            new("mira","keeper",Name,"recognized") { When=new("identity","confirmed"),Aliases=["Davin"] },
            new("tess","keeper","The inspector","mistaken")
        ],
        Impressions=[
            new("dream","mira","dream",Dream) { RetentionMinutes=3 },
            new("light","mira","illusion","The light seems to split in two.") { Sense="sight",RetentionMinutes=1 },
            new("seal","mira","clue","The seal carries three stripes.") { ActionId="seal",Sense="sight" },
            new("thread","mira","clue","One stitch is green.") { ActionId="stitch",Sense="sight" },
            new("map","mira","clue","The ink marks a pier.") { Interpretation="Mira mistakes the pier for a tower.",CorrectionKey="seal" },
            new("record","mira","clue","The signature belongs to another person.") { ActionId="record" },
            new("parcel","tess","clue","The parcel was recovered.") { Shareable=true }
        ],
        Reasoning=[
            new("mira","Mira compares patterns.","Measured words.") { BiasClue="dream",FavouredHypothesis=Favoured },
            new("keeper","The clerk checks the evidence in reverse.","Soft, measured questions.")
                { EmotionalVocabulary=["uneasy","relieved"] }
        ],
        Deductions=[
            new("identity","mira",["dream","light","seal","thread"],"Mira suspects a familiar messenger.",Confirmed)
                { ContraryClue="record",Refutation="The signature rules out the messenger." }
        ],
        Dispositions=[
            new("nerves","mira","fear","Mira breathes evenly.","Mira cannot face the stairs.")
                { Experiences=[new("alarm",2)],DecayMinutes=2 },
            new("loyal","mira","interest","Mira abstains.","Mira votes to stay.") { Initial=2 },
            new("loyal","tess","attachment","Tess abstains.","Tess votes to stay.") { Experiences=[new("rally",2)] },
            new("restraint","keeper","boundary","The courier will wait.","The courier wants to leave.")
                { Experiences=[new("alarm",2)] }
        ],
        Groups=[new("council","A decision on staying.",["mira","tess"],"loyal",2,"The vote carries.","The council is divided.")],
        Reports=[
            new("parcel","tess","orin",1,"Tess reports a found parcel."),
            new("parcel","orin","mira",1,Gossip) { AboutId="keeper",Reputation=1 },
            new("parcel","orin","tess",1,"The claim comes back to Tess."),
            new("parcel","tess","rex",0,"Rex hears about the parcel.")
        ],
        Subtext=[new("deflect",Private,Cue) { When=new("restraint","strong") }],
        Encounters=[
            new("arrival","orin","enter","Orin steps inside.") { ActionId="ring" },
            new("papers","orin","background","Orin stacks the pages.") { AfterMinutes=2 },
            new("break","orin","interrupt","Orin breaks in.") { ActionId="bell" },
            new("departure","orin","exit","Orin goes outside.") { ActionId="close" }
        ],
        Gates=[
            new("know",new("identity","confirmed")),new("climb",new("nerves","quiet")),
            new("stay",new("council","agreed")),new("trace",new("parcel","reported"))
        ]
    };

    private static BookEdition Edition(int version=12,CharacterRealityRules? rules=null,
        IReadOnlyList<AttentionRule>? attention=null,IReadOnlyList<ConversationBeat>? lines=null,
        IReadOnlyList<string>? senses=null)
    {
        static ScenePerson Person(string id,string name) => new()
            { Id=id,Name=name,CanConverse=true,SubjectName="Mira",ObservesActions=true,HearsSpeech=true };
        static StoryAction Choice(string id,string label,int minutes=0) => new()
            { Id=id,Label=label,Passage="Mira looks up.",Minutes=minutes,WitnessSummary="Mira looks up." };
        var speech = new CommunicationProfile { Speaks=["Coastal"] };
        return new()
        {
            Id="seal",Title="The seal",Description="A narrow quay.",Edition="1.0",Author="Writer",FormatVersion=version,
            Cover="cover.png",StartScene="room",NarrativeStyle=new() { Tense="Present",Perspective="Third person",Tone="Quiet" },
            IncidentalPolicy=new(),Characters=[new() { Id="keeper",Name=Name,Aliases=["Davin"],PublicDescription=Description,Portrait="portrait.png" }],
            Scenes=[
                new()
                {
                    Id="room",Title="The meeting",Location="The quay",ViewpointId="mira",ViewpointName="Mira",
                    Passage="The courier waits.",Image="plate.png",
                    People=[Person("keeper",Name),Person("tess","Tess"),Person("orin","Orin"),Person("rex","Rex")],
                    Communication=new() { ["mira"]=speech,["keeper"]=speech,["tess"]=speech,["orin"]=speech,
                        ["rex"]=new() { Speaks=["Mountain"] } },
                    World=new() { Reality=rules ?? Rules(),Senses=senses,Social=new() { Attention=attention,Conversations=[
                        new("deflect","the hour",lines ?? [new("keeper","mira","indirect","How late is it?")]) { ActionId="alarm" }
                    ] } },
                    Actions=[
                        Choice("seal","Study the seal"),Choice("stitch","Check the stitch"),Choice("record","Inspect the record"),
                        Choice("know","Recognize the messenger"),Choice("alarm","Sound the alarm"),Choice("climb","Climb the stairs"),
                        Choice("ring","Ring the chime",1),Choice("bell","Strike the bell"),Choice("close","Close the gate"),
                        Choice("rally","Call a vote"),Choice("stay","Adopt the motion"),Choice("trace","Trace the report"),
                        Choice("wait","Watch the clock",1),
                        new() { Id="follow",Label="Follow Tess",Passage="Tess looks up.",To="other" },
                        new() { Id="finish",Label="Leave the meeting",Passage="Mira leaves.",To="home" }
                    ]
                },
                new() { Id="other",Title="Another seat",Location="The quay",ViewpointId="tess",ViewpointName="Tess",
                    Passage="The inspector waits.",People=[Person("keeper",Name)],Ending=true },
                new() { Id="home",Title="Home",Location="Home",ViewpointId="mira",ViewpointName="Mira",Passage="Home.",Ending=true }
            ]
        };
    }

    internal static void CheckCouncils()
    {
        static BookEdition Council(string[] members,int quorum,string? quiet=null,AttentionRule? barrier=null)
        {
            var rules = Rules();
            var book = Edition(23,rules with
            {
                Dispositions = [..rules.Dispositions.Where(d => d.Key!="loyal"),
                    ..members.Select(id => new DispositionRule("loyal",id,"interest","I abstain.","I vote to stay.")
                        { Initial=id==quiet ? 0 : 2 })],
                Groups = [rules.Groups[0] with { Members=members, Quorum=quorum }]
            },barrier == null ? null : [barrier]);
            var room = book.Scenes[0];
            foreach (var id in members.Where(id => id.StartsWith("ally-",StringComparison.Ordinal)))
            {
                room.People.Add(new() { Id=id, Name="Ally "+id[5..], CanConverse=true, HearsSpeech=true });
                room.Communication![id] = new() { Speaks=["Coastal"] };
            }
            return book;
        }
        static CharacterExperience? Vote(Reading state,string member) =>
            state.ExperienceHistory.FindLast(e=>e.Kind=="group" && e.ActorId==member);
        static bool Carried(BookEdition book,Reading state) =>
            StoryEngine.Available(book,state).Any(a=>a.Id=="stay");
        static Reading Change(Reading state,string actor,string other,int resentment,int loyalty=0) =>
            state with { SocialHistory=[..state.SocialHistory, new(state.Revision,state.SceneId,"prior",actor,other,"reaction")
                { Minute=state.Minute, Attitude=new(Loyalty:loyalty) { Resentment=resentment } }] };

        var coast = Council(["mira","tess","rex"],2);
        var meeting = StoryEngine.Start(coast);
        Check.That(Carried(coast,meeting) && Vote(meeting,"rex")==null && Vote(meeting,"tess")?.Level==2,
            "a member who speaks another language neither vetoes a quorum nor learns its decision");
        var bridge = Council(["rex","tess","mira"],2,"rex");
        bridge.Scenes[0].Communication!["tess"] = new() { Speaks=["Coastal","Mountain"] };
        var separate = StoryEngine.Start(bridge);
        Check.That(Vote(separate,"mira")?.State=="agreed" && Vote(separate,"tess")?.Level==2 &&
            Vote(separate,"rex") is { State:"divided", Level:1 },
            "a bilingual participant hears both discussions without passing votes between them");
        var wall = Council(["mira","tess","keeper"],2,"keeper",
            new("tess","The courier waits.") { SpeakerId="mira", Barrier="wall" });
        var divided = StoryEngine.Start(wall);
        Check.That(!Carried(wall,divided) && Vote(divided,"keeper") is { State:"divided", Level:1 },
            "hearing both supporters separately cannot combine their votes through a one-way barrier");

        var local = Council(["mira","tess","orin"],2,"orin");
        var joined = StoryEngine.Apply(local,StoryEngine.Start(local),"ring");
        var left = StoryEngine.Apply(local,joined,"close");
        var reload = JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(left))!;
        var split = StoryEngine.Apply(local,Change(reload,"tess","mira",3),"wait");
        var restored = StoryEngine.Apply(local,Change(split,"tess","mira",3,1),"wait");
        Check.That(Carried(local,joined) && !Carried(local,split) && Vote(split,"tess")?.Level==1 &&
            Vote(split,"orin")?.State=="agreed" && Vote(split,"orin")?.Revision==Vote(joined,"orin")?.Revision &&
            Carried(local,restored) && Carried(local,left),
            "one-sided resentment can divide a vote after reload, loyalty can restore it, and an absentee keeps their old result");

        string[] full = ["mira","tess",..Enumerable.Range(1,10).Select(n => $"ally-{n}")];
        foreach (var seats in new[] { full, full.Reverse().ToArray() })
        {
            var book = Council(seats,11);
            var prior = StoryEngine.Start(book);
            foreach (var other in full.Skip(1)) prior=Change(prior,"mira",other,3);
            var vote = StoryEngine.Apply(book,prior,"wait");
            Check.That(Carried(book,vote) && Vote(vote,"mira")?.Level==11 &&
                Vote(vote,"ally-10")?.Level==11,
                "a full council finds the largest willing coalition even when the first supporter rejects every other member");
        }
        Console.WriteLine("Passed council quorums, hearing, loyalty, recall and member order.");
    }

    private static async Task CheckReader()
    {
        var temp = Directory.CreateTempSubdirectory("numa-voices-");
        try
        {
            var book = Edition();
            var assets = Directory.CreateDirectory(Path.Combine(temp.FullName,"assets"));
            foreach (var file in new[]{"cover.png","plate.png","portrait.png"})
                File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,file));
            await File.WriteAllBytesAsync(Path.Combine(temp.FullName,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(temp.FullName,"world.json"),"""{"entries":[]}""");
            var catalog = new BookCatalog(temp.FullName);
            var published = catalog.Current(book.Id);
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menu) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,store,new TestIdentity("reality"),writer,menu);
            var start = await reader.StartAsync(book.Id);
            var alias = start.Contacts.Single(p=>p.Name=="The courier");
            var first = (await store.GetAsync("reality",start.Id)).Save;
            Check.That(alias.Id!="keeper" && !start.Contacts.Any(p=>p.Name=="Orin") && start.Portraits.Count==0 &&
                !PassageLayout.AllowsArt(published,first,"portrait.png",null,0) &&
                !published.ContextFor(published.Scene(first.State.SceneId),first.State).Any(s=>s.Contains(Name) || s.Contains(Description)),
                "unknown people and profiles stay out of public contacts, illustrations and provider context");
            var contact = await reader.SpeakAsync(start.Id,start.Revision,alias.Id,"Good afternoon.");
            var alarm = await reader.CustomAsync(start.Id,contact.Revision,"Sound the alarm");
            var clue = await reader.CustomAsync(start.Id,alarm.Revision,"Study the seal");
            var solved = await reader.CustomAsync(start.Id,clue.Revision,"Check the stitch");
            var saved = (await store.GetAsync("reality",start.Id)).Save;
            var replay = PassageLayout.At(published.Book,saved,alarm.Revision);
            Check.That(solved.Contacts.Any(p=>p.Name==Name) && solved.Portraits.Any(p=>p.Name==Name) &&
                replay.Any(p=>p.Speaker=="The courier" && p.Portrait==null) && !replay.Any(p=>p.Speaker==Name),
                "a later recognition cannot relabel a saved voice or attach a portrait to a past exchange");
            var branch = await reader.ForkAsync(start.Id,clue.Revision);
            var arrival = await reader.CustomAsync(branch.Id,branch.Revision,"Ring the chime");
            var interruption = await reader.CustomAsync(branch.Id,arrival.Revision,"Strike the bell then Watch the clock");
            var closed = await reader.CustomAsync(branch.Id,interruption.Revision,"Close the gate");
            Check.That(branch.Contacts.Any(p=>p.Name=="The courier") && !branch.KnownFacts.Contains(Confirmed) &&
                arrival.Contacts.Any(p=>p.Name=="Orin") && interruption.Sequence is { Stopped:not null,Next:null } &&
                interruption.Paragraphs.Contains("Orin breaks in.") && closed.Paragraphs.Contains("Orin goes outside.") &&
                !closed.Contacts.Any(p=>p.Name=="Orin") && provider.Calls==0,
                "journal forks restore the evidence, and physical entrances and interruptions affect real reader actions offline");
        }
        finally { temp.Delete(true); }
    }

    private const string Source = "Only a shadow was visible. Looking again would reveal a spiral scratched into the wood.";
    private static async Task CheckStudio()
    {
        var temp = Directory.CreateTempSubdirectory("numa-reality-");
        try
        {
            var anchor = new StudioEvidence("wall",Source);
            var source = new ImportedBook("Wall.pdf","wall",2,[
                new(1,"Wall",[new("wall",1,1,Source + " Later came a revelation.")]),
                new(2,"Return",[new("return",2,2,"Jo came back.")])],[]);
            SceneChoice Choice(string label,bool here=false) =>
                new(label,"Time passes.","",null,null,"","") { Local=here, Minutes=1 };
            var wall = new AdaptedScene(1,1,"jo","Wall","Hall",Source,[],[],[anchor],[],
                [Choice("Look again",true),Choice("Trace the mark",true),Choice("Go upstairs")]);
            var home = new AdaptedScene(2,2,"jo","Return","Home","Jo came back.",[],[],
                [new("return","Jo came back.")],[],[Choice("Stay")]) {WorldPrepared=true,SituationEvidence=[]};
            var draft = new StudioDraft(new("A summer","Hall",["Follow the source."],[],[anchor]),
                [new("jo","Jo",[],"A visitor.","","",[anchor])],[wall,home]);
            var planner = new Planner();
            var prepared = await WorldPreparation.EnrichAsync(draft,source,planner,Path.Combine(temp.FullName,"cache"));
            var scene = prepared.Scenes[0];
            var world = scene.World!;
            var edition = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(edition,"wall","1.0","Wall","Writer",prepared with
                { Scenes=[scene with { Choices=[..scene.Choices.AsEnumerable().Reverse()] },home] },source,["jo"]);
            var published = new BookCatalog(edition).Current("wall");
            var preview = PreviewNavigation.Open(published,published.StartReading("as-jo"));
            var next = await PreviewNavigation.AdvanceAsync(published,preview,null,"Look again",()=>null);
            Check.That(planner.Reviewed && published.Book.FormatVersion==12 && world.ReviewDetails(scene).Count()==2 &&
                StoryEngine.ResolveCustom(published.Book,preview.State,"Trace the mark")==null &&
                StoryEngine.ResolveCustom(published.Book,next.State,"Trace the mark")!=null,
                "a reviewed observation binds to its labeled action through Studio reordering and publication");
            var invalid = world with { Reality=world.Reality! with { Evidence=new("wall","Later came a revelation.") } };
            Check.That(EditionCompiler.Check(prepared with { Scenes=[scene with { World=invalid },home] },source,["jo"]).Count>0,
                "later evidence cannot justify a current perception");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Planner : IStoryProvider
    {
        public bool Enabled => true;
        public bool Reviewed { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            static Task<JsonElement?> Reply(object result) =>
                Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(result,JsonSerializerOptions.Web));
            if (instruction.Contains("NUMA_WORLD_REVIEW"))
            {
                Reviewed = instruction.Contains("character experience rules");
                return Reply(new { accepted=true,reason="" });
            }
            Check.That(instruction.Contains("world.reality"),"Studio prompts for subjective perception");
            var world = new CitedSceneWorld
            {
                Reality=new(new() { Impressions=[new("spiral","jo","clue","The spiral is scratched into the wood.")
                    { Sense="sight",ActionId="Look again" }],Gates=[new("Trace the mark",new("spiral","observed"))] },
                    "inferred",new("wall",Source))
            };
            return Reply(new { scenes=new[]{ new { scene=0,world,elements=Array.Empty<object>() } } });
        }
    }

    private static void CheckPerspectives()
    {
        var book = Edition();
        var scene = book.Scenes[0];
        var start = StoryEngine.Start(book);
        Reading Act(Reading state,string action) => StoryEngine.Apply(book,state,action);
        bool Can(Reading state,string action) => StoryEngine.Available(book,state).Any(a=>a.Id==action);
        IReadOnlyList<string> Known(Reading state) => CharacterReality.Visible(book,scene.At(state),state);
        string Identity(Reading state) => book.FindScene(state.SceneId)!.At(state).People.Single(p=>p.Id=="keeper").Name;
        Check.That(Identity(start)=="The courier" && Identity(Act(start,"follow"))=="The inspector" &&
            !Known(start).Contains(Confirmed) && Known(start).Contains(Favoured) && Known(start).Contains(Dream) &&
            Known(start).Contains("Mira mistakes the pier for a tower.") && start.Facts.Count==0,
            "each observer has a separate identity and a provisional interpretation without establishing facts");
        var clue = Act(start,"seal");
        var solved = Act(clue,"stitch");
        Check.That(!Can(clue,"know") && Known(clue).Contains("The ink marks a pier.") &&
            Identity(solved)==Name && Identity(Act(solved,"follow"))=="The inspector" && Can(solved,"know") &&
            Known(solved).Contains(Confirmed) && !Can(Act(solved,"record"),"know"),
            "dreams and illusions do not prove a claim, direct observations can confirm it and contrary evidence revises it");
        var afraid = Act(start,"alarm");
        Check.That(!Can(afraid,"climb") && SocialDynamics.Transcript(afraid)?.Detail?.Contains(Cue)==true &&
            afraid.CharacterMemories.Any(m=>m.CharacterId=="tess" && m.SubjectId=="keeper" && m.SubjectName=="The inspector") &&
            !SocialDynamics.Transcript(afraid)!.Detail!.Contains(Private) &&
            CharacterReality.Speech(book,scene,afraid,"keeper").Contains("uneasy") &&
            PassageSafety.Check(book,scene,afraid,Private)==PassageIssue.Disclosure,
            "a concealed purpose shapes a perceptible response and a fear can block a choice");
        var waiting = Act(afraid,"wait");
        var calm = Act(waiting,"wait");
        Check.That(!Can(waiting,"climb") && Can(calm,"climb") && !Known(Act(calm,"wait")).Contains(Dream) &&
            !Known(waiting).Contains("The light seems to split in two.") && Known(start).Contains(Dream),
            "emotion decays with story time and expired impressions leave present knowledge but survive in the earlier reading");
        Check.That(!Can(start,"stay") && Can(Act(start,"rally"),"stay"),"a witnessed choice changes a member's vote and the group's decision");
        var firstHop = Act(start,"ring");
        var secondHop = Act(firstHop,"wait");
        Check.That(!CharacterReality.ActorPresent(scene,start,"orin") && CharacterReality.ActorPresent(scene,firstHop,"orin") &&
            !Can(firstHop,"trace") && Can(secondHop,"trace") && Known(secondHop).Contains(Gossip) &&
            SocialDynamics.Attitude(secondHop,"mira","keeper").Reputation==1 &&
            !secondHop.ExperienceHistory.Any(e=>e.Kind=="report" && e.ActorId=="rex") &&
            CharacterReality.Observations(book,scene,secondHop).Contains("Orin stacks the pages.") &&
            Act(secondHop,"wait").ExperienceHistory.Count(e=>e.Kind=="report")==2,
            "a delayed report follows present, communicating people one link at a time without translation or a rumour loop");
        var split = Act(firstHop,"bell");
        var gone = Act(split,"close");
        Check.That(CharacterReality.Interrupted(split) && !CharacterReality.ActorPresent(scene,gone,"orin") &&
            !Can(Act(gone,"wait"),"trace"),"an interruption and departure prevent a later report from an absent person");
        Check.Throws<InvalidOperationException>(()=>CharacterDialogue.Speak(book,gone,"orin","Hello",null),
            "departed actors are unavailable for private exchanges");
        Check.Throws<BookValidationException>(()=>Edition(11).Validate(),"format 11 rejects observer-specific rules");
        Check.Throws<BookValidationException>(()=>Edition(rules:Rules() with
            { Gates=[new("know",new("missing","confirmed"))] }).Validate(),"unbound investigation gate");
        Check.Throws<BookValidationException>(()=>Edition(rules:Rules() with
            { Reports=[new("dream","tess","mira",0,"A dream is proof.")] }).Validate(),"a dream cannot become a public source");
    }
}
