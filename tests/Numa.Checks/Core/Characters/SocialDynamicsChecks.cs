using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SocialDynamicsChecks
{
    private const string Skill = "Ori can interpret the high register.";
    private const string Motive = "Vela privately wants the council seat.";
    private const string Familiar = "Ori remembers how steady Vela sounded.";
    internal const string Secret = "Tam remembers Vela's earlier hesitation.";
    private const string White = "The white flag means open.";
    private const string Red = "Only the red flag means open.";
    private const string Misread = "Ori expects a vote this evening.";

    internal static async Task RunAsync()
    {
        CheckResponses();
        RelationshipMemory();
        ReputationEvidence();
        ConversationFocus();
        await CheckReader();
        await CheckImport();
        Console.WriteLine("Passed changing communication, initiative, conflicting accounts, social history and multi-party dialogue.");
    }

    internal static BookEdition Edition(int version=11,SocialRules? supplied=null)
    {
        ScenePerson Person(string id,string name) => new()
        {
            Id=id,Name=name,CanConverse=true,SubjectName="Ori",HearsSpeech=true,ObservesActions=true
        };
        var high = new CommunicationProfile { Speaks=["High"],Understands=["High"] };
        var silent = new CommunicationProfile { Speaks=[],Understands=["Low"],Signal="nods" };
        var social = supplied ?? new SocialRules
        {
            Profiles=[
                new("ori","language",Skill) { Communication=high },
                new("ori","hands","Ori can carry a page.") { Capabilities=new() { CanCarry=true,Abilities=["carry paper"] } }
            ],
            Requirements=[new("entrust",new("vela","trust",1))],
            Experiences=[
                new("defend","tam","Tam remembers who spoke up.") { Trust=1 },
                new("defend","rex","Rex appreciates the defence.") { Trust=1 }
            ],
            Conversations=[
                new("invitation","council",[new("tam","ori","say","Please join us.")])
                    { Goal="Find another delegate.",Requires=new("ori","trust",1) },
                new("vote","election",[new("vela","ori","indirect","We still need the papers.")
                    { Intent="inform",MisunderstoodAs=Misread }])
                { Goal=Motive,Delay=2,Believes=new("vela","arrival","The council has arrived.") },
                new("support","help",[new("vela","ori","say","You can count on me.") { Intent="support",Association=Familiar }])
                { ActionId="help" },
                new("urge","endorsement",[
                    new("tam","ori","say","Trust my account of Vela.") { Intent="persuade",AboutId="vela" },
                    new("tam","ori","gesture","Tam lowers the page.") { IfResponse="conflicted" },
                    new("tam","ori","say","I knew you would agree.") { IfResponse="accepted" }
                ]) { ActionId="listen" },
                new("push","pressure",[new("tam","ori","say","Just do it.") { Intent="manipulate",Resistance=3 }])
                    { ActionId="push" },
                new("vouch","recommendation",[new("vela","ori","say","Tam checked every page.") { Intent="vouch",AboutId="tam" }])
                    { ActionId="recommend" },
                new("offer","alliance",[new("tam","vela","say","I will back you.") { Intent="support" }])
                    { ActionId="offer" },
                new("flags","the flag",[
                    new("vela","ori","say",White) { Intent="deceive" },
                    new("tam","ori","interrupt",Red) { Intent="correct" },
                    new("vela","tam","overlap","What about the light?") { Association=Secret },
                    new("tam","ori","silence","Tam does not answer."),
                    new("vela","ori","gesture","Vela turns the flag over.")
                ]) { WhenAddressed=true,Priority=9 }
            ]
        };
        return new()
        {
            Id="register",Edition="1.0",FormatVersion=version,Title="The Register",Author="Writer",Cover="cover.png",
            Description="At the council chamber",StartScene="chamber",
            NarrativeStyle=new() { Perspective="Third person",Tense="Present",Tone="Quiet" }, IncidentalPolicy=new(),
            Situations=[new("mobility","ori","Movement") { InitialValue=0,Minimum=0,Maximum=1 }],
            Scenes=[
                new() {
                    Id="chamber",ViewpointId="ori",ViewpointName="Ori",Title="The chamber",Location="The chamber",
                    Passage="The flag is folded.",People=[Person("vela","Vela"),Person("tam","Tam"),Person("rex","Rex")],
                    Communication=new() { ["ori"]=silent,["vela"]=high,["tam"]=high,["rex"]=new() { Speaks=["Low"] } },
                    Capabilities=new() { CanCarry=false,Abilities=["nods"] },
                    AllowIncidentalItems=true,Surfaces=["table"],InitialPlacements=[new("page","page","table")],
                    World=new() {
                        Development=[
                            new("language","ability","The register is unfamiliar.","The register sounds familiar.")
                                { Experiences=[new("study",1),new("lose",-1)] },
                            new("hands","ability","Ori cannot hold the paper.","Ori can hold the paper.")
                                { Condition=new("mobility") { AtLeast=1 } }
                        ],
                        Social=social
                    },
                    Actions=[
                        new() { Id="study",Label="Study the register",Passage="The sounds fall into place." },
                        new() { Id="lose",Label="Lose the register",Passage="The sounds recede." },
                        new() { Id="recover",Label="Recover",Passage="The hand moves.",
                            SituationChanges=[new("mobility") { Set=1 }] },
                        new() { Id="report",Label="Report the arrival",Passage="The council has arrived.",
                            Account=new("ori","arrival","The council has arrived.","observed") { HeardBy=["vela"],Language="High" } },
                        new() { Id="help",Label="Seek help",Passage="Ori looks up." },
                        new() { Id="listen",Label="Listen to Tam",Passage="Ori listens." },
                        new() { Id="push",Label="Hear the offer",Passage="Tam leans closer." },
                        new() { Id="entrust",Label="Trust Vela",Passage="Ori relaxes." },
                        new() { Id="recommend",Label="Seek a reference",Passage="Vela considers." },
                        new() { Id="offer",Label="Consider an ally",Passage="Tam turns to Vela." },
                        new() { Id="defend",Label="Defend Tam",Passage="Ori speaks up.",Audible=true,
                            WitnessSummary="Ori defends Tam.",Account=new("ori","conduct","Tam followed the rules.","observed")
                            { Language="High",HeardBy=["tam","rex"] } },
                        new() { Id="follow",Label="Follow Tam",Passage="Tam looks away.",To="tam" },
                        new() { Id="time",Label="Count one minute",Passage="The minute passes.",Minutes=1 },
                        new() { Id="exit",Label="Leave",Passage="Ori leaves.",To="home" }
                    ]
                },
                new() { Id="home",ViewpointId="ori",ViewpointName="Ori",Title="Home",Location="Home",Passage="Ori is home.",Ending=true },
                new() { Id="tam",ViewpointId="tam",ViewpointName="Tam",Title="Council",Location="The chamber",Passage="Tam looks up.",Ending=true }
            ]
        };
    }

    internal static async Task<BookCatalog> CouncilCatalogAsync(string directory, BookEdition book)
    {
        var assets = Directory.CreateDirectory(Path.Combine(directory,"assets"));
        File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,book.Cover));
        await File.WriteAllBytesAsync(Path.Combine(directory,"book.json"),JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
        await File.WriteAllTextAsync(Path.Combine(directory,"world.json"),"""{"entries":[]}""");
        return new BookCatalog(directory);
    }

    private static async Task CheckReader()
    {
        var temp = Directory.CreateTempSubdirectory("numa-social-");
        try
        {
            var book = Edition();
            var catalog = await CouncilCatalogAsync(temp.FullName,book);
            var published = catalog.Current(book.Id);
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menu) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,store,new TestIdentity("social"),writer,menu);
            var start = await reader.StartAsync(book.Id);
            Check.That(start.DialoguePartners.Count==0,"the reader starts without a shared spoken mode");
            var rain = await reader.ChangeEnvironmentAsync(start.Id,start.Revision,"It starts raining");
            var studied = await reader.CustomAsync(start.Id,rain.Revision,"Study the register");
            Check.That(studied.DialoguePartners.Any(p=>p.Id=="vela") && studied.KnownFacts.Contains(Skill),
                "the ordinary conversation menu reflects the new role and language");
            var token = Guid.NewGuid();
            var exchange = await reader.SpeakAsync(start.Id,studied.Revision,"vela","Which flag?",token,"speech:High");
            var repeated = await reader.SpeakAsync(start.Id,studied.Revision,"vela","Which flag?",token,"speech:High");
            var saved = (await store.GetAsync("social",start.Id)).Save;
            var last = saved.Moments[^1];
            var history = saved.State.SocialHistory;
            Check.That(repeated.Revision==exchange.Revision && history.Count(c=>c.Kind=="exchange")==1 &&
                last.Text.Contains(White) && last.Text.Contains(Red) && !last.Text.Contains(Secret) &&
                last.GeneratedSpeech is { Count:4 } spans && spans[2].Delivery=="interrupt" && spans[3].Delivery=="overlap" &&
                spans.All(s=>last.Text.Substring(s.Start,s.Length).StartsWith('“')) &&
                PassageLayout.Current(published.Book,saved).Any(b=>b.Speaker=="Tam"),
                "multiple voices, interruptions and gestures use stable offsets and exact replay");
            Check.That(SocialDynamics.Attitude(saved.State,"ori","vela").Suspicion==1,
                "a conflicting account changes suspicion privately");
            Check.That(!saved.State.CharacterMemories.Any(m=>m.CharacterId=="rex" && m.Item is White or Red or "Which flag?") &&
                saved.State.CharacterMemories.Any(m=>m.CharacterId=="rex" && m.Kind=="unfamiliar-speech") &&
                saved.State.CharacterMemories.Any(m=>m.CharacterId=="rex" && m.Kind=="observed-signal" && m.Item.Contains("flag")),
                "an observer can see the folded flag without understanding the speech");
            Check.That(!published.ContextFor(published.Scene(saved.State.SceneId),saved.State).Any(s=>s.Contains(Secret)),
                "private associations stay out of the wrong viewpoint's context");
            var chamber = published.Scene(saved.State.SceneId);
            Check.That(CharacterRecall.For(chamber,saved.State,conversationWith:"tam").Any(m=>m.Contains(White)) &&
                !CharacterRecall.For(chamber,saved.State,conversationWith:"rex").Any(m=>m.Contains(White)) &&
                PassageSafety.Check(published.Book,chamber,saved.State,Secret)==PassageIssue.Disclosure &&
                PassageSafety.Check(published.Book,chamber,saved.State,Motive)==PassageIssue.Disclosure,
                "jointly heard claims are available to both witnesses but private motives and associations remain withheld");
            var tam = StoryEngine.Apply(published.Book,saved.State,"follow");
            Check.That(SocialDynamics.Visible(published.Book,published.Scene(tam.SceneId),tam).Contains(Secret),
                "a later viewpoint carries only its own emotional associations");
            var lost = await reader.CustomAsync(start.Id,exchange.Revision,"Lose the register");
            var retained = await reader.ForkAsync(start.Id,exchange.Revision);
            var kept = (await store.GetAsync("social",retained.Id)).Save;
            Check.That(lost.DialoguePartners.Count==0 && retained.DialoguePartners.Any(p=>p.Id=="vela") &&
                retained.Environment?.Kind=="rain" && kept.Moments[^1].GeneratedSpeech?.Count==4 &&
                SocialDynamics.Attitude(kept.State,"ori","vela").Suspicion==1,
                "a later fork restores the active language, ambient conditions, overlapping lines and directed history");
            var fork = await reader.ForkAsync(start.Id,start.Revision);
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.SpeakAsync(fork.Id,fork.Revision,"vela","Which flag?",mode:"speech:High"),
                "a fork before learning cannot replay the new language");
            Check.That(!(await store.GetAsync("social",fork.Id)).Save.State.SocialHistory.Any() && fork.Environment==null && provider.Calls==0,
                "no later exchange survives the fork and all requests work offline");
        }
        finally { temp.Delete(true); }
    }

    private const string Source = "Lin watched the stairs. After one minute she would ask Jo to return the register.";
    private static async Task CheckImport()
    {
        var temp = Directory.CreateTempSubdirectory("numa-initiative-");
        try
        {
            var anchor = new StudioEvidence("stairs",Source);
            var source = new ImportedBook("Stairs.pdf","stairs",2,[
                new(1,"Stairs",[new("stairs",1,1,Source + " Later came a revelation.")]),
                new(2,"Return",[new("return",2,2,"Jo came back.")])],[]);
            SceneChoice Choice(string label,bool here=false) =>
                new(label,"Time passes.","",null,null,"","") { Local=here, Minutes=1 };
            var stairs = new AdaptedScene(1,1,"jo","Stairs","Hall",Source,["lin"],[],[anchor],[],
                [Choice("Count the steps",true),Choice("Go upstairs")]);
            var home = new AdaptedScene(2,2,"jo","Return","Home","Jo came back.",[],[],
                [new("return","Jo came back.")],[],[Choice("Stay")]) {WorldPrepared=true,SituationEvidence=[]};
            var draft = new StudioDraft(new("A summer","Hall",["Follow the source."],[],[anchor]),
                [new("jo","Jo",[],"A visitor.","","",[anchor]),new("lin","Lin",[],"A host.","","",[anchor])],[stairs,home]);
            var planner = new Planner();
            var prepared = await WorldPreparation.EnrichAsync(draft,source,planner,Path.Combine(temp.FullName,"cache"));
            var scene = prepared.Scenes[0];
            var world = scene.World!;
            var edition = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(edition,"stairs","1.0","Stairs","Writer",prepared,source,["jo"]);
            var published = new BookCatalog(edition).Current("stairs");
            var preview = PreviewNavigation.Open(published,published.StartReading("as-jo"));
            var next = await PreviewNavigation.AdvanceAsync(published,preview,null,"Count the steps",()=>null);
            Check.That(planner.Reviewed && published.Book.FormatVersion==11 && world.ReviewDetails(scene).Count()==2 &&
                next.Moments[^1].Text.Contains("return the register") && SocialDynamics.Transcript(next.State)!=null,
                "an imported objective reaches independent review and the ordinary Studio preview");
            var invalid = world with { Social=world.Social! with
                { Conversations=[world.Social!.Conversations[0] with { Evidence=new("stairs","Later came a revelation.") }] } };
            Check.That(EditionCompiler.Check(prepared with { Scenes=[scene with { World=invalid },home] },source,["jo"]).Count>0,
                "a later citation cannot justify an earlier initiative");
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
                Reviewed = instruction.Contains("social citation");
                return Reply(new { accepted=true,reason="" });
            }
            Check.That(instruction.Contains("world.social"),"the world pass asks for sourced initiatives");
            var world = new CitedSceneWorld
            {
                Social=new() { Conversations=[new(new("return","register",[new("lin","jo","say","Please return the register.")])
                    { Goal="Recover the register.",Delay=1 },"inferred",new("stairs",Source))] }
            };
            return Reply(new { scenes=new[]{ new { scene=0,world,elements=Array.Empty<object>() } } });
        }
    }

    private static void ConversationFocus()
    {
        var book = Edition(23, new SocialRules
        {
            Profiles = [new("ori","language",Skill)
                { Communication = new() { Speaks = ["High"], Understands = ["High"] } }],
            Conversations = [
                new("agenda", "council", [new("tam","ori","say","Please join the council.")])
                    { Goal = "Recruit a delegate.", Delay = 1, Priority = 100 },
                new("register", "register", [new("vela","ori","say","It is on the table.")])
                    { WhenAddressed = true, Priority = 90 },
                new("general", "flag", [new("vela","ori","say","It is white.")])
                    { WhenAddressed = true, Priority = 70 },
                new("place", "flag", [new("vela","ori","say","It hangs by the gate.")])
                    { WhenAddressed = true, Reply = new() { Form = "where" } }
            ]
        });
        var scene = book.Scenes[0];
        var learned = StoryEngine.Apply(book, StoryEngine.Start(book), "study") with { Minute = 1 };
        Reading Ask(string words) => CharacterDialogue.Speak(book, learned, "vela", words, null, "speech:High").State;
        var reply = Ask("Where is the flag and where is the register?");
        Check.That(SocialDynamics.Transcript(reply)?.Key == "place" &&
            reply.SocialHistory.Any(h => h is { Kind:"question", Key:"flag", Response:"answered" }) &&
            reply.SocialHistory.Any(h => h is { Kind:"question", Key:"register", Response:"pending" }),
            "a precise answer to the first question beats a generic line, a later topic and an unrelated goal");
        var reload = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(reply))!;
        var resumed = StoryEngine.Apply(book, reload, "time");
        Check.That(SocialDynamics.Transcript(resumed)?.Key == "agenda" &&
            SocialDynamics.Transcript(StoryEngine.Apply(book, resumed, "time")) == null &&
            SocialDynamics.Transcript(Ask("Where is the register?"))?.Key == "register",
            "a displaced goal resumes once after reload and the other topic works independently");
        var receipt = new SocialChange(reply.Revision,scene.Id,"note","ori","vela","reaction") { Detail = Familiar };
        var annotated = reply with { SocialHistory = [..reply.SocialHistory, receipt] };
        Check.That(SocialDynamics.Transcript(annotated)?.Speech?.Count == 1 &&
            SocialDynamics.Transcript(annotated with { SceneId = "elsewhere" }) == null &&
            SocialDynamics.Transcript(annotated with { Revision = reply.Revision + 1 }) == null,
            "later records preserve speech spans without replaying another scene or an old turn");
        var crowded = annotated with { SocialHistory = [..annotated.SocialHistory,
            ..Enumerable.Range(1,110).Select(i => receipt with { SubjectId = "visitor-" + i, Detail = $"Visitor {i} left." }),
            receipt with { ActorId = "tam", Detail = Secret }] };
        var memories = SocialDynamics.Visible(book, scene, crowded);
        var masked = crowded with { ExperienceHistory = [
            new(crowded.Revision,crowded.Minute,scene.Id,"ori","visitor","identity","unknown","A visitor") { SubjectId = "vela" }
        ] };
        Check.That(memories.Contains(Familiar), "a present companion's impression survives unrelated history");
        Check.That(!memories.Contains(Secret), "someone else's private reaction is withheld");
        Check.That(!SocialDynamics.Visible(book, scene, masked).Contains(Familiar), "a masked identity stays private");
    }

    private static void RelationshipMemory()
    {
        var book = Edition(23, new SocialRules
        {
            Profiles = [new("ori","language",Skill)
                { Communication = new() { Speaks = ["High"], Understands = ["High"] } }],
            Experiences = [new("defend","tam","Tam remembers the intervention.") { Trust = 1 }],
            Conversations = [
                new("pledge","ally",[new("vela","ori","say","I will stand by you.")
                    { Intent="support", Association=Familiar }]) { ActionId="help", Repeat=true },
                new("break","ally",[new("vela","ori","say","I gave them your name.")
                    { Intent="betray" }]) { ActionId="recommend", Repeat=true },
                new("mistake","ally",[new("vela","ori","say","I will help.")
                    { Intent="support", MisunderstoodAs=Misread }]) { ActionId="entrust" },
                new("rival","council",[new("tam","ori","say","I will speak for you.")
                    { Intent="support" }]) { ActionId="offer" },
                new("appeal","vote",[new("vela","ori","say","Vote against Tam.")
                    { Intent="persuade", Resistance=2, AboutId="tam" }]) { ActionId="listen" },
                new("pressure","vote",[new("vela","ori","say","I know you will agree.")
                    { Intent="manipulate", Resistance=2 }]) { ActionId="push" },
                new("deny","arrival",[new("vela","ori","say","The council has not arrived.")
                    { Intent="persuade" }]) { ActionId="recover" }
            ]
        });
        var scene = book.Scenes[0];
        Reading Do(Reading state,string action) => StoryEngine.Apply(book,state,action);
        static SocialAttitude TowardVela(Reading state) => SocialDynamics.Attitude(state,"ori","vela");
        string? Reaction(Reading state,string action) => Do(state,action).SocialHistory.Last(c =>
            c.Kind=="reaction" && c.ActorId=="ori" && c.SubjectId=="vela").Response;
        var start = Do(Do(StoryEngine.Start(book),"study"),"time");
        var ally = Do(start,"help");
        var pledge = ally.SocialHistory.Single(c=>c.Kind=="reaction" && c.ActorId=="ori");
        var grudge = ally with { SocialHistory = [..ally.SocialHistory,
            pledge with { Attitude=TowardVela(ally) with { Resentment=1 } }] };
        foreach (var request in new[] { "listen", "push" })
            Check.That(Reaction(start,request)=="refused" && Reaction(ally,request)=="accepted" &&
                Reaction(grudge,request)=="refused",
                "loyalty can carry a personal appeal and resentment can outweigh that advantage");
        Check.That(Reaction(Do(ally,"offer"),"listen")=="conflicted" &&
            Reaction(Do(ally,"report"),"recover")=="doubted",
            "a competing loyalty still counts and direct observation takes precedence over a trusted speaker");

        var betrayed = Do(ally,"recommend");
        var reload = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(betrayed))!;
        var mistaken = Do(reload,"entrust");
        var repaired = Do(reload,"help");
        Check.That(TowardVela(reload).Resentment==1 && TowardVela(mistaken).Resentment==1 &&
            TowardVela(repaired).Resentment==0 && Reaction(repaired,"listen")=="accepted" &&
            TowardVela(ally).Resentment==0 && SocialDynamics.Attitude(reload,"tam","vela")==new SocialAttitude(),
            "only understood support repairs a betrayal after reload and bystanders keep independent histories");
        var repeated = Enumerable.Range(0,12).Aggregate(reload,(state,_)=>Do(state,"recommend"));
        Check.That(TowardVela(repeated).Resentment==10 && TowardVela(Do(repeated,"help")).Resentment==9,
            "resentment is bounded and each reconciliation repairs one point");
        var outcome = new ProjectedOutcome("support",1,100,50) { Reaction=new("vela","Joins the vote.",10) };
        Check.That(outcome.Chance(ally,"ori")==70 && outcome.Chance(grudge,"ori")==60 &&
            outcome.Chance(reload,"ori")==30 && outcome.Chance(repaired,"ori")==70 &&
            outcome.Chance(reload,"tam")==50 && outcome.Chance(repeated,"ori")==0,
            "personal forecasts use the planner's own current willingness and stay within bounds");

        var observed = Do(start,"defend");
        Check.That(pledge.Minute==ally.Minute && ally.Minute>0 &&
            mistaken.SocialHistory.Single(c=>c.Kind=="interpretation").Minute==mistaken.Minute &&
            observed.SocialHistory.Single(c=>c.ActorId=="tam" && c.Kind=="reaction").Minute==observed.Minute,
            "local speech, misunderstandings and witnessed choices carry the actual story minute");
        var future = ally with { SocialHistory = [..ally.SocialHistory,
            pledge with { Minute=ally.Minute+1, Detail="Vela will arrive tomorrow." },
            pledge with { Revision=ally.Revision+1, Detail="Vela will arrive later." }] };
        Check.That(SocialDynamics.Visible(book,scene,future).SequenceEqual(SocialDynamics.Visible(book,scene,ally)) &&
            SocialDynamics.Visible(book,scene,ally).Contains(Familiar),
            "future reactions cannot hide the latest impression available to the current viewpoint");
    }

    private static void ReputationEvidence()
    {
        var praise = new ConversationBeat("vela","ori","say","Rex was present.") { Intent="vouch",AboutId="rex" };
        var charge = praise with { Intent="accuse",Text="Rex was not present." };
        var correction = praise with { Intent="correct",Form="whisper",AboutId=null };
        var book = Edition(23,new SocialRules
        {
            Profiles = [new("ori","language",Skill)
                { Communication = new() { Speaks = ["High"], Understands = ["High"] } }],
            Requirements = [new("entrust",new("rex","reputation",2))],
            Conversations = [
                new("public","attendance",[praise,praise,praise with { SpeakerId="tam" }])
                    { ActionId="recommend",Repeat=true },
                new("private","attendance",[praise with { Form="whisper" }]) { ActionId="help" },
                new("second","attendance",[praise with { SpeakerId="tam",Form="whisper" }]) { ActionId="time" },
                new("allegation","attendance",[charge]) { ActionId="listen",Repeat=true },
                new("withdraw","attendance",[correction]) { ActionId="push" },
                new("challenge","attendance",[correction with { SpeakerId="tam" }]) { ActionId="offer" }
            ]
        });
        Reading Do(Reading state,string action) => StoryEngine.Apply(book,state,action);
        static int Standing(Reading state,string observer="ori") => SocialDynamics.Attitude(state,observer,"rex").Reputation;
        static Reading Reload(Reading state) => JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(state))!;
        bool Trusted(Reading state) => StoryEngine.Available(book,state).Any(a=>a.Id=="entrust");
        var start = Do(StoryEngine.Start(book),"study");
        Reading WithOpinion(SocialAttitude attitude) => start with { SocialHistory = [..start.SocialHistory,
            new(start.Revision,start.SceneId,"prior","ori","rex","reaction") { Attitude=attitude }] };
        var loyal = WithOpinion(new(Loyalty:1));
        Check.That(Standing(Do(loyal,"help"))==1 && Do(loyal,"listen").SocialHistory.Any(s=>
            s is { ActorId:"ori", SubjectId:"vela", Response:"conflicted" }),
            "loyalty to a subject can resist an accusation without blocking a recommendation");

        var endorsed = Do(start,"recommend");
        var repeated = Do(Reload(endorsed),"recommend");
        Check.That(Standing(repeated)==1 && Standing(repeated,"vela")==0 && !Trusted(repeated) &&
            repeated.SocialHistory.Count(s=>
            s is { ActorId:"ori", SubjectId:"rex", Response:"reputation" })==1 &&
            repeated.CharacterMemories.Any(m=>m is { CharacterId:"ori", ReportedBy:"tam", EvidenceSource:"speaker/vela" }),
            "a repeated endorsement counts once across a reload and cannot influence its own source through a relay");
        var first = Do(start,"help");
        var confirmed = Do(first,"time");
        Check.That(Standing(first,"tam")==0 && Standing(confirmed)==2 && Trusted(confirmed) &&
            Standing(Do(confirmed,"listen"))==0,
            "independent endorsements unlock a decision and reversing one replaces only that source's vote");

        var accused = Do(start,"listen");
        var restored = Do(Reload(accused),"push");
        var disputed = Do(accused,"offer");
        Check.That(Standing(accused)==-1 && Standing(restored)==0 && Standing(restored,"tam")==-1 &&
            Standing(disputed)==0 && SocialDynamics.Attitude(disputed,"ori","vela").Reputation==-1,
            "a private retraction or a challenge repairs the subject only for listeners who received the correction");
        var credited = accused.SocialHistory.Single(s=>s.ActorId=="ori" && s.Reputation!=null);
        var future = start with { SocialHistory = [..start.SocialHistory,
            credited with { Revision=start.Revision+2 },credited with { Minute=start.Minute+1 }] };
        Check.That(Standing(Do(future,"listen"))==-1 && Standing(Do(Reload(accused),"listen"))==-1,
            "a later claim cannot suppress an earlier accusation and a repeat does not compound its penalty");
        var bounded = Do(WithOpinion(new(Reputation:-10)),"listen");
        var legacy = accused with { SocialHistory = accused.SocialHistory.Select(s=>s with { Reputation=null }).ToList() };
        Check.That(Standing(Do(bounded,"push"))==-10 && Standing(Do(legacy,"push"))==-1 &&
            Standing(Do(Do(WithOpinion(new(Reputation:10)),"help"),"listen"))==9,
            "a reversal never invents credit for a clipped change or for an older receipt with no attribution");
    }

    private static void CheckResponses()
    {
        var book = Edition();
        var opening = StoryEngine.Start(book);
        var scene = book.Scenes[0];
        Reading Do(Reading r,string action) => StoryEngine.Apply(book,r,action);
        bool Can(Reading r,string action) => StoryEngine.Available(book,r).Any(a=>a.Id==action);
        Check.Throws<InvalidOperationException>(()=>CharacterDialogue.Speak(book,opening,"vela","Hello",null,"speech:High"),
            "an unknown language cannot be selected by ID");
        Check.Throws<InvalidOperationException>(()=>IncidentalActions.PickUp(book,opening,new("page",null)),
            "a restricted hand cannot lift paper");
        var recovered = Do(opening,"recover");
        var carrying = IncidentalActions.PickUp(book,recovered,new("page",null)).State;
        var learned = Do(carrying,"study");
        Check.That(!Can(opening,"report") && Can(learned,"report") && !Can(Do(learned,"lose"),"report") &&
            scene.At(learned).Capabilities?.CanCarry==true && scene.At(learned).At(opening).Capabilities?.CanCarry==false &&
            SocialDynamics.Visible(book,scene,learned).Contains(Skill),
            "condition and learning update independent profiles without mutating earlier projections");
        var supported = Do(learned,"help");
        var defended = Do(learned,"defend");
        Check.That(SocialDynamics.Attitude(defended,"tam","ori").Trust==1 &&
            SocialDynamics.Attitude(defended,"rex","ori").Trust==0 && SocialDynamics.Transcript(defended)?.Key=="invitation",
            "a reader's choice creates a new objective only for someone who understood the intervention");
        var conflict = Do(supported,"listen");
        Check.That(!Can(learned,"entrust") && Can(supported,"entrust") &&
            SocialDynamics.Attitude(supported,"ori","vela").Loyalty==1 &&
            SocialDynamics.Visible(book,scene,supported).Contains(Familiar) &&
            SocialDynamics.Transcript(conflict)?.Detail?.Contains("lowers the page")==true &&
            SocialDynamics.Transcript(Do(learned,"listen"))?.Detail?.Contains("would agree")==true,
            "a shared experience changes trust, a later decision, loyalties and a conditional response");
        var pressured = Do(learned,"push");
        var recommended = Do(learned,"recommend");
        Check.That(SocialDynamics.Attitude(pressured,"ori","tam") is { Suspicion:1,Trust:-1 } &&
            SocialDynamics.Attitude(recommended,"ori","tam").Reputation==1 &&
            SocialDynamics.Attitude(recommended,"rex","tam").Reputation==0,
            "pressure and a third-party recommendation affect only understanding observers");
        var partnership = Edition();
        StoryEventRule Plan(string id,string intention) => new(id,null,"vela","chamber",intention)
            { PlanId="ally",OnEntry=["chamber"],Delay=1 };
        partnership.EventRules.Add(Plan("join","Join the ally.") with { RelationshipRequires=new("tam","loyalty",1) });
        partnership.EventRules.Add(Plan("alone","Stand alone."));
        var ready = StoryEngine.Apply(partnership,StoryEngine.Start(partnership),"study");
        var allied = StoryEngine.Apply(partnership,ready,"offer");
        Check.That(StoryEngine.Apply(partnership,allied,"time").Events.Single().RuleId=="join" &&
            StoryEngine.Apply(partnership,ready,"time").Events.Single().RuleId=="alone" &&
            SocialDynamics.Attitude(allied,"ori","tam").Loyalty==0,
            "a directed pledge changes its recipient's independent plan without assigning personal loyalty to bystanders");
        var informed = Do(learned,"report");
        var waiting = Do(informed,"time");
        var initiated = Do(waiting,"time");
        Check.That(!learned.SocialHistory.Any() && informed.SocialHistory.Single() is { Kind:"goal",Detail:Motive } &&
            SocialDynamics.Transcript(waiting)==null && SocialDynamics.Transcript(initiated)?.Key=="vote" &&
            SocialDynamics.Visible(book,scene,initiated).Contains(Misread) &&
            !SocialDynamics.Visible(book,scene,initiated).Contains(Motive) &&
            !initiated.CharacterMemories.Any(m=>m.CharacterId=="rex" && m.Item.Contains("papers")) &&
            SocialDynamics.Transcript(Do(initiated,"time"))==null,
            "private knowledge activates an independent objective, delayed action, and a private misunderstanding once");
        Check.Throws<BookValidationException>(()=>Edition(10).Validate(),"v10 rejects social rules");
        Check.Throws<BookValidationException>(()=>Edition(supplied:new() { Conversations=[
            new("test","claim",[new("ori","vela","say","Words")]) { WhenAddressed=true }] }).Validate(),
            "a prepared group cannot supply the reader's own words");
        Check.Throws<BookValidationException>(()=>Edition(supplied:new() { Conversations=[
            new("test","claim",[new("vela","ori","gesture","Vela nods.") { Intent="persuade" }]) { WhenAddressed=true }] }).Validate(),
            "a gesture cannot replace a claim");
    }
}
