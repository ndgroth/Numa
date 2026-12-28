using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class DevelopmentChecks
{
    private const string Taught = "Ira can keep the pulse through the rest.";
    private const string Habit = "Ira counts without a cue.";
    private const string Expectation = "Pell now expects a steady count.";
    private const string Message = "The singers are here.";

    internal static async Task RunAsync()
    {
        CheckDevelopment();
        await CheckImportAndFork();
        await DistinctPracticeAsync();
        Console.WriteLine("Passed development, independent plans, changing responses and a Studio import with a reader fork.");
    }

    private static BookEdition Concert(int version=10,bool hears=true)
    {
        StoryEventRule Option(string id,string reason,string observation) =>
            new(id,null,"pell","stage",reason)
            {
                PlanId="concert",OnEntry=["stage"],Delay=3,Discoveries=[new("stage",observation)]
            };
        return new()
        {
            Id="ensemble",Edition="1.0",FormatVersion=version,Title="Rehearsal",Author="Writer",
            Description="An outdoor concert",Cover="cover.png",StartScene="stage",
            NarrativeStyle=new() { Perspective="Third person", Tense="Present", Tone="Quiet" },IncidentalPolicy=new(),
            Facts=[new() { Id="closed",Kind="event",Label="The stalls are closed.",ReaderVisible=true }],
            Situations=[new("breath","ira","Breath") { InitialValue=1,Minimum=0,Maximum=1 }],
            EventRules=[
                Option("sing","Conduct the singers.","A chorus begins.") with
                {
                    ActorBelieves=new("pell","voices",Message),Forbids=["closed"]
                },
                Option("duet","Rely on the familiar count.","A duet begins.") with { AfterDevelopment="entrances" },
                Option("solo","Keep time alone.","A solo begins.")
            ],
            Scenes=[
                new() {
                    Id="stage",Title="Rehearsal",Location="Square",PlaceId="square",ViewpointId="ira",ViewpointName="Ira",
                    Passage="The audience gathers.",AllowIncidentalItems=true,Surfaces=["bench"],
                    InitialPlacements=[new("flute","flute","bench")],
                    People=[new() { Id="pell",Name="Pell",ObservesActions=true,HearsSpeech=true,CanConverse=true }],
                    World=new() {
                        WitnessSenses=new Dictionary<string,IReadOnlyList<string>> { ["pell"]=hears ? ["sight","hearing"] : [] },
                        Development=[
                            new("pulse","ability","Ira needs a lead.",Taught)
                            {
                                Threshold=2, Experiences=[new("rehearse",1),new("lesson",2),new("setback",-2)],
                                Before=["ask"],After=["lead"]
                            },
                            new("entry","confidence","Ira hesitates.","Ira is ready to start.")
                            { Threshold=2,Experiences=[new("rehearse",1)],After=["start"] },
                            new("routine","habit","Ira waits for a cue.",Habit)
                            { Threshold=3,Experiences=[new("rehearse",1)],After=["count"] },
                            new("entrances","expectation","Pell is unsure of the timing.",Expectation)
                            { ActorId="pell",Threshold=2,Experiences=[new("rehearse",1)] },
                            new("melody","ability","Ira needs an instrument.","Ira can play the tune.")
                            { EquipmentId="flute",After=["play"] },
                            new("sustain","ability","Ira is out of breath.","Ira can hold the note.")
                            { Condition=new("breath") { AtLeast=1 },After=["sustain"] }
                        ]
                    },
                    Actions=[
                        new() { Id="rehearse",Label="Rehearse",Passage="Ira counts.",WitnessSummary="Ira keeps time.",Minutes=1 },
                        new() { Id="lesson",Label="Take a lesson",Passage="The pattern becomes clear." },
                        new() { Id="setback",Label="Lose the beat",Passage="The pulse slips." },
                        new() { Id="ask",Label="Ask for a cue",Passage="Ira looks up." },
                        new() { Id="lead",Label="Lead the band",Passage="Ira gives the downbeat." },
                        new() { Id="start",Label="Start the piece",Passage="Ira begins." },
                        new() { Id="count",Label="Count automatically",Passage="Ira counts automatically." },
                        new() { Id="play",Label="Play the tune",Passage="A tune sounds." },
                        new() { Id="sustain",Label="Hold the note",Passage="The note rings out.",
                            SituationChanges=[new("breath") { Set=0 }] },
                        new() { Id="report",Label="Tell Pell",Passage=Message,Minutes=1,
                            Account=new("ira","voices",Message,"observed") { HeardBy=["pell"] } },
                        new() { Id="close",Label="Close the stalls",Passage="The stalls close.",Minutes=1,Add=["closed"] },
                        new() { Id="switch",Label="Follow Pell",Passage="Pell looks up.",To="pell" },
                        new() { Id="leave",Label="Go home",Passage="The last bus calls.",To="home" }
                    ]
                },
                new() { Id="pell",Title="Listen",Location="Square",PlaceId="square",ViewpointId="pell",ViewpointName="Pell",
                    Passage="Pell listens.",Actions=[new() { Id="return",Label="Return",Passage="Ira waits.",To="stage" }] },
                new() { Id="home",Title="Home",Location="Home",ViewpointId="ira",ViewpointName="Ira",Passage="Home.",Ending=true }
            ]
        };
    }

    private const string Source = "Pell watched Ira. Ira needed two practice runs to lead. In three minutes Pell would lay out the covers if it rained and the stands otherwise.";
    private static readonly StudioEvidence Anchor = new("stage",Source);

    private static async Task CheckImportAndFork()
    {
        var temp = Directory.CreateTempSubdirectory("numa-development-");
        try
        {
            var source = new ImportedBook("Concert.pdf","concert",2,[
                new(1,"Concert",[new("stage",1,1,Source + " A secret was revealed.")]),
                new(2,"Home",[new("home",2,2,"Ira returned home.")])],[]);
            SceneChoice Choice(string label,bool here=false) =>
                new(label,"Time passes.","",null,null,"","") { Local=here, Minutes=1 };
            var stage = new AdaptedScene(1,1,"ira","Concert","Square",Source,["pell"],[],[Anchor],[],
                [Choice("Rehearse",true),Choice("Lead the band",true),Choice("Go home")]);
            var home = new AdaptedScene(2,2,"ira","Home","Home","Ira returned home.",[],[],
                [new("home","Ira returned home.")],[],[Choice("Stay")]) {WorldPrepared=true,SituationEvidence=[]};
            var draft = new StudioDraft(new("A summer","Square",["Follow the source."],[],[Anchor]),
                [new("ira","Ira",[],"A conductor.","","",[Anchor]),new("pell","Pell",[],"A player.","","",[Anchor])],[stage,home]);
            var planner = new Planner();
            var prepared = await WorldPreparation.EnrichAsync(draft,source,planner,Path.Combine(temp.FullName,"cache"));
            var scene = prepared.Scenes[0];
            var world = scene.World!;
            var edition = Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(edition,"concert","1.0","Concert","Writer",prepared with
                { Scenes=[scene with { Choices=[..scene.Choices.AsEnumerable().Reverse()] },home] },source,["ira"]);
            var catalog = new BookCatalog(edition);
            var published = catalog.Current("concert");
            var book = published.Book;
            Check.That(planner.Reviewed && book.FormatVersion==10 && book.EventRules.Count==2 &&
                world.ReviewDetails(scene).Count()==3 && !File.ReadAllText(Path.Combine(edition,"book.json")).Contains("paragraphId"),
                "Studio reviews sourced growth and alternatives, retaining private citations in the draft");
            var invalid = world with { Plans=[world.Plans![0] with { Evidence=new("stage","A secret was revealed.") }] };
            Check.That(EditionCompiler.Check(prepared with { Scenes=[scene with { World=invalid },home] },source,["ira"]).Count>0,
                "Studio rejects a plan grounded in an unrevealed passage");
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menu) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,store,new TestIdentity("concert"),writer,menu);
            var start = await reader.StartAsync(book.Id,"as-ira");
            var once = await reader.CustomAsync(start.Id,start.Revision,"Rehearse");
            var twice = await reader.CustomAsync(start.Id,once.Revision,"Rehearse");
            var fork = await reader.ForkAsync(start.Id,once.Revision);
            await Check.ThrowsAsync<InvalidOperationException>(()=>reader.CustomAsync(fork.Id,fork.Revision,"Lead the band"),
                "a fork before mastery cannot use an action from the original's later state");
            var lead = await reader.CustomAsync(start.Id,twice.Revision,"Lead the band");
            var rain = await reader.ChangeEnvironmentAsync(fork.Id,fork.Revision,"It starts raining");
            var practice = await reader.CustomAsync(fork.Id,rain.Revision,"Rehearse");
            await reader.CustomAsync(fork.Id,practice.Revision,"Lead the band");
            var original = (await store.GetAsync("concert",start.Id)).Save.State;
            var alternative = (await store.GetAsync("concert",fork.Id)).Save.State;
            Check.That(lead.KnownFacts.Contains(Taught) && !fork.KnownFacts.Contains(Taught) &&
                original.CharacterMemories.Any(m=>m.Item=="The stands are out.") &&
                alternative.CharacterMemories.Any(m=>m.Item=="The covers are out.") &&
                alternative.Events.Single().Decisions?.Count==2 && provider.Calls==0,
                "after reordering, practice gates both paths and each branch retains only its own feasible actor choice offline");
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
                Reviewed = instruction.Contains("independent plan");
                return Reply(new { accepted=true,reason="" });
            }
            Check.That(instruction.Contains("development") && instruction.Contains("plans"),"the normal import asks about development");
            var world = new CitedSceneWorld
            {
                Development=[new(new("pulse","ability","Ira needs a lead.",Taught)
                    { Threshold=2, Experiences=[new("Rehearse",1)], After=["Lead the band"] },"inferred",Anchor)],
                Plans=[new(new("pell",3,[new("Protect the paper.","The covers are out.","rain"),
                    new("Prepare the stage.","The stands are out.")]),"source",Anchor)]
            };
            return Reply(new { scenes=new[]{ new { scene=0,world,elements=Array.Empty<object>() } } });
        }
    }

    private static void CheckDevelopment()
    {
        var book = Concert();
        var opening = StoryEngine.Start(book);
        var scene = book.Scenes[0];
        Reading Do(Reading state,string action) => StoryEngine.Apply(book,state,action);
        bool Can(Reading state,string id) => StoryEngine.Available(book,state).Any(a=>a.Id == id);
        var once = Do(opening,"rehearse");
        var twice = Do(once,"rehearse");
        var repeated = Do(twice,"rehearse");
        Check.That(!Can(once,"lead") && !Can(once,"start") && Can(once,"ask") &&
            Can(twice,"lead") && Can(twice,"start") && !Can(twice,"ask") &&
            !Can(twice,"count") && Can(repeated,"count") &&
            CharacterGrowth.Visible(book,scene,repeated).Contains(Habit) &&
            CharacterGrowth.Visible(book,scene,repeated).Contains(Taught),
            "different thresholds separate isolated attempts, confidence and a settled habit");
        var observer = Do(twice,"switch");
        Check.That(!CharacterGrowth.Visible(book,scene,twice).Contains(Expectation) &&
            CharacterGrowth.Visible(book,book.Scenes[1],observer).SequenceEqual([Expectation]),
            "the observer learns privately and carries their expectation into their own scene");
        Check.That(PassageSafety.Check(book,scene,twice,Expectation)==PassageIssue.Disclosure &&
            PassageSafety.Check(book,scene,once,Taught)==PassageIssue.Condition,
            "a composed passage cannot assert a private reaction or a skill still out of reach");
        var taught = Do(opening,"lesson");
        var lost = Do(taught,"setback");
        Check.That(Can(taught,"lead") && !Can(lost,"lead") && StoryEngine.ResolveCustom(book,lost,"Lead the band")==null,
            "instruction can confer an ability immediately, and a loss revokes it on the next attempt");
        Check.Throws<InvalidOperationException>(()=>Do(lost,"lead"),"a stale choice cannot exercise a revoked ability");
        var held = IncidentalActions.PickUp(book,opening,new("flute",null)).State;
        var placed = IncidentalActions.TryPlace(book,scene,held,"put the flute on the bench")!.Value.State;
        Check.That(!Can(opening,"play") && Can(held,"play") && !Can(placed,"play") &&
            placed.DevelopmentHistory.Where(d=>d.Key=="melody").Select(d=>d.Level).SequenceEqual([1,0]) &&
            Can(opening,"sustain") && !Can(Do(opening,"sustain"),"sustain"),
            "equipment in custody and current condition are rechecked and recorded");

        var news = Do(opening,"report");
        var closed = Do(news,"close");
        var finished = Do(closed,"rehearse");
        var occurrence = finished.Events.Single();
        Check.That(occurrence.Outcome == EventOutcome.Applied && occurrence.RuleId=="solo" &&
            occurrence.Decisions!.Select(d=>d.RuleId).SequenceEqual(["solo","sing","solo"]) &&
            occurrence.Decisions!.All(d=>!string.IsNullOrWhiteSpace(d.Reason)) &&
            StoryEvents.AtRevision(finished,1).Single() is { Outcome:EventOutcome.Pending,RuleId:"sing",Decisions.Count:2 } &&
            repeated.Events.Single() is { Outcome:EventOutcome.Applied,RuleId:"duet" } &&
            finished.CharacterMemories.Any(m=>m.CharacterId=="ira" && m.Item=="A solo begins.") &&
            !finished.CharacterMemories.Any(m=>m.Item=="A chorus begins."),
            "one plan revises on a heard account, blocked premise or repeated evidence, applying and revealing only the final outcome");
        var blocked = Concert(hears:false);
        var silent = StoryEngine.Apply(blocked,StoryEngine.Start(blocked),"report");
        for (var i=0;i<2;i++) silent = StoryEngine.Apply(blocked,silent,"rehearse");
        Check.That(silent.Events.Single() is { RuleId:"solo",Decisions.Count:1 } &&
            !silent.DevelopmentHistory.Any(d=>d.ActorId=="pell"),"an unwitnessed action or unheard report cannot influence the plan");
        var exhausted = Concert();
        exhausted.EventRules.RemoveAt(2);
        var halted = StoryEngine.Start(exhausted);
        for (var i=0;i<3;i++) halted = StoryEngine.Apply(exhausted,halted,"close");
        Check.That(halted.Events.Single() is { Outcome:EventOutcome.Cancelled,Decisions.Count:1 } &&
            halted.Events.Single().Decisions![0].Feasible==false && !halted.CharacterMemories.Any(m=>m.EventId!=null),
            "a plan without a feasible option expires without fabricating a consequence");
        Check.Throws<BookValidationException>(()=>Concert(9).Validate(),"old editions cannot silently opt into development");
        var invalid = Concert();
        invalid.EventRules[0] = invalid.EventRules[0] with { ActorBelieves=new("ira","voices",Message) };
        Check.Throws<BookValidationException>(()=>invalid.Validate(),"one actor cannot plan using another actor's private account");
    }
}
