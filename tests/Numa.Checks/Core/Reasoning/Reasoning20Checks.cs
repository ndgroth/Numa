using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class Reasoning20Checks
{
    private const string Viewer="protagonist", Source="ren", Rival="pat", Investigator="sam";
    private const string Late="The ferry is late.", Early="The ferry is early.", Topic="crossing";

    internal static async Task RunAsync()
    {
        Deductions();
        Reliability();
        Studio();
        await Published(Program.LatestBookPath(Program.NikaId));
        Console.WriteLine("Passed dependent deductions, independent evidence, retractions and verified source reliability by subject and setting.");
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static BookEdition Fixture(CharacterRealityRules? rules=null,int format=20)
    {
        static ScenePerson Person(string id,string name) =>
            new() { Id=id, Name=name, CanConverse=true, HearsSpeech=true, ObservesActions=true };
        return new()
        {
            Id="reasoning",Title="The crossing",Description="A ferry office.",Edition="1.0",Author="Writer",
            FormatVersion=format,Cover="cover.png",StartScene="room",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Scenes=[new()
            {
                Id="room",Title="Timetable",Location="The quay",ViewpointName="Tay",
                Passage="A clock hangs over the counter. Three people stand by the window.",
                People=[Person(Source,"Ren"),Person(Rival,"Pat"),Person(Investigator,"Sam")],
                World=rules==null ? null : new() { Reality=rules },
                Actions=[new() { Id="stay", Label="Remain here", Passage="I wait." }]
            }]
        };
    }

    private static void Deductions()
    {
        const string conclusion="The passenger could have reached the meeting.";
        var rules=new CharacterRealityRules
        {
            Impressions=[
                new("clock",Viewer,"clue","The office clock is fast.") { RetentionMinutes=8 },
                new("duplicate-clock",Viewer,"clue","The office clock is fast.") { RetentionMinutes=8 },
                new("fare",Viewer,"clue","The fare was paid at five."),
                new("stamp",Viewer,"clue","The ticket bears a stamp.") { ActionId="inspect" },
                new("roster",Viewer,"clue","The passenger appears on the list."),
                new("correction",Viewer,"clue","A second clock agrees with the first.") { ActionId="correct" },
                new("route",Viewer,"clue","The footpath crosses the square.") { ActionId="map" },
                new("witness",Viewer,"clue","There is a photograph of the passenger.") { ActionId="photo" }
            ],
            Deductions=[
                new("meeting",Viewer,["journey","roster"],"The passenger may have been there.",conclusion),
                new("journey",Viewer,["departure","stamp"],"The passenger may have sailed.","The passenger could have sailed.")
                    { AlternativeClues=[["route","witness"]] },
                new("echo",Viewer,["departure","duplicate-clock"],"I should check again.","The time is verified twice."),
                new("departure",Viewer,["clock","fare"],"The fare may have been early.","The departure was early.")
                    { ContraryClue="correction",Refutation="The clock cannot establish the departure." }
            ],
            Gates=[new("meet",new("meeting","confirmed"))]
        };
        BookEdition Make(CharacterRealityRules reality,int version=20)
        {
            var book=Fixture(reality,version);
            foreach (var id in new[] {"inspect","correct","photo","map","meet"})
                book.Scenes[0].Actions.Add(new() { Id=id,Label="Choose "+id,Passage="I check the file." });
            return book;
        }
        Check.Throws<BookValidationException>(()=>Make(rules,19).Validate(),"Linked deductions require format 20.");
        var cycle=rules with { Deductions=[..rules.Deductions.SkipLast(1),
            rules.Deductions[^1] with { AlternativeClues=[["meeting","clock"]] }] };
        Check.Throws<BookValidationException>(()=>Make(cycle).Validate(),"Cycles through an alternative are invalid.");
        var book=Make(rules);
        var scene=book.Scenes[0];
        var start=StoryEngine.Start(book);
        bool Met(Reading state) => CharacterReality.Supported(scene,state,Viewer,"meeting") &&
            StoryEngine.Available(book,state).Any(a=>a.Id=="meet") &&
            CharacterReality.Visible(book,scene,state).Contains(conclusion);
        var solved=Reload(StoryEngine.Apply(book,start,"inspect"));
        Check.That(!Met(start) && Met(solved) && !CharacterReality.Supported(scene,solved,Viewer,"echo") &&
            !CharacterReality.Supported(scene,solved,Source,"meeting"),
            "An ordered three-step inference uses independent underlying clues known to this observer.");
        var corrected=StoryEngine.Apply(book,solved,"correct");
        var expired=PhysicalItems.Wait(book,solved,"wait 8 minutes")!.Value.State;
        Check.That(!Met(corrected) && !Met(expired) && Met(solved) &&
            StoryEngine.Available(book,corrected).All(a=>a.Id!="meet") &&
            !CharacterReality.Visible(book,scene,corrected).Contains(conclusion) &&
            corrected.ExperienceHistory.Any(e=>e.Key=="departure" && e.State=="refuted") &&
            corrected.ExperienceHistory.Any(e=>e.Key=="meeting" && e.State=="confirmed") &&
            PassageSafety.Check(book,scene,corrected,conclusion)==PassageIssue.Disclosure,
            "Refutation or expiry invalidates dependent gates and wording without erasing the original journal.");
        var revision=CharacterReality.Observations(book,scene,corrected).ToArray();
        Check.That(CharacterReality.Observations(book,scene,solved).Contains(conclusion) &&
            revision.Contains("The clock cannot establish the departure.") &&
            revision.Contains("The passenger may have been there.") && !revision.Contains(conclusion) &&
            !CharacterReality.Observations(book,scene,ActAgain()).Any(),
            "Readers see the new deduction and its revision only once, without the discredited conclusion.");
        Reading ActAgain() => StoryEngine.Apply(book,corrected,"correct");
        var alternative=StoryEngine.Apply(book,StoryEngine.Apply(book,solved,"photo"),"map");
        var independent=StoryEngine.Apply(book,Reload(alternative),"correct");
        Check.That(Met(independent) && !CharacterReality.Supported(scene,independent,Viewer,"departure") &&
            Met(PhysicalItems.Wait(book,alternative,"wait 10 minutes")!.Value.State) &&
            Met(StoryEngine.Apply(book,StoryEngine.Apply(book,corrected,"map"),"photo")),
            "An independent source keeps the later conclusion or restores it after retraction.");
    }

    private static void Reliability()
    {
        var book=Fixture();
        void Add(string id,string speaker,string topic,string claim,string[] audience) =>
            book.Scenes[0].Actions.Add(new()
            {
                Id=id,Label="Choose "+id,Passage=claim,
                Account=new(speaker,topic,claim,"observed") { HeardBy=[..audience],ValidForMinutes=2 }
            });
        Add("fare",Source,Topic,Late,[Viewer,Investigator]);
        Add("check",Investigator,Topic,Late,[]);
        Add("weather",Source,"weather","The weather is fine.",[Investigator]);
        Add("rain",Investigator,"weather","The weather is wet.",[]);
        Add("new-fare",Source,Topic,Early,[Investigator]);
        Add("rumour",Rival,Topic,Late,[Investigator]);
        book.Scenes[0].Actions.Add(new() { Id="inside",Label="Go to the booth",Passage="I step into the booth.",To="booth" });
        book.Scenes.Add(new()
        {
            Id="booth",Title="Booth",Location="The booth",ViewpointName="Tay",
            Passage="The timetable hangs behind the glass.",People=[book.Scenes[0].People[0]],
            Actions=[
                new() { Id="ask-alone",Label="Ask privately",Passage=Late,
                    Account=new(Source,Topic,Late,"observed") { HeardBy=[Viewer] } },
                new() { Id="see-alone",Label="Read the schedule",Passage=Early,
                    Account=new(Viewer,Topic,Early,"observed") }
            ]
        });
        var start=StoryEngine.Start(book);
        Reading Act(Reading state,string action) => StoryEngine.Apply(book,state,action);
        int Score(Reading state,string topic,string actor=Investigator,bool company=true) =>
            KnowledgeHistory.Reliability(state,actor,Source,topic,company);
        var unverified=Act(start,"fare");
        var verified=Reload(Act(unverified,"check"));
        var repeated=Act(Act(verified,"fare"),"check");
        var record=Act(Act(repeated,"weather"),"rain");
        Check.That(Score(unverified,Topic)==0 && Score(verified,Topic)==1 && Score(repeated,Topic)==1 &&
            Score(record,"weather")==-1 && Score(record,Topic)==1 && Score(record,"weather",company:false)==0 &&
            Score(record,Topic,Viewer)==0 && Score(record,"weather",Viewer)==0 &&
            Score(Act(PhysicalItems.Wait(book,unverified,"wait 2 minutes")!.Value.State,"check"),Topic)==0,
            "Only verified, independent and timely claims teach the observing listener about the source's subject and context.");
        var later=PhysicalItems.Wait(book,record,"wait 3 minutes")!.Value.State;
        var conflicting=Act(Act(later,"new-fare"),"rumour");
        Check.That(KnowledgeHistory.Preferred(conflicting,Investigator,Topic)?.Item==Early &&
            KnowledgeHistory.Preferred(Act(Act(start,"new-fare"),"rumour"),Investigator,Topic)==null,
            "A record of verified reliability breaks a tie between equivalent sources.");
        var privateHistory=Act(Act(Act(record,"inside"),"ask-alone"),"see-alone");
        Check.That(Score(privateHistory,Topic,Viewer)==0 && Score(privateHistory,Topic,Viewer,false)==-1 &&
            Score(privateHistory,Topic,Investigator,false)==0,
            "The listener's private verification never establishes another observer's estimate.");
        foreach (var topic in new[] { Topic,"weather" })
        {
            var consult=Fixture();
            foreach (var source in new[] { Rival,Source })
                consult.EventRules.Add(new("ask-"+source,null,Investigator,"room","Choose whom to ask.")
                {
                    OnEntry=["room"], Delay=2, PlanId="ask", Evidence="Three people stand by the window.",
                    Initiative=new(4) { Inquiry=new(topic,"Has anything changed?") { SourceId=source } }
                });
            var opening=StoryEngine.Start(consult);
            var prior=later with { Events=opening.Events.Select(e=>e with { DueMinute=later.Minute+2 }).ToList() };
            var result=PhysicalItems.Wait(consult,prior,"wait 2 minutes")!.Value.State;
            Check.That(result.Events.Single().RuleId=="ask-"+(topic==Topic ? Source : Rival),
                "A character consults a reliable source on one topic and asks someone else on another.");
        }
    }

    private static void Studio()
    {
        const string text="The clock is fast. The stamp reads noon. A fresh entry shows another time.";
        var source=new ImportedBook("Quay.pdf","quay",1,[new(1,"The quay",[new("pier",1,1,text)])],[]);
        var citation=new StudioEvidence("pier",text);
        var reality=new CharacterRealityRules
        {
            Impressions=[new("clock","jo","clue","The clock is fast."),new("stamp","jo","clue","The stamp reads noon."),
                new("time","jo","clue","A fresh entry shows another time.") { ActionId="Check the entry" }],
            Deductions=[new("delay","jo",["clock","stamp"],"Perhaps the stamp is wrong.","The stamp needs correcting."),
                new("record","jo",["delay","time"],"The times may agree.","The times need comparing.")]
        };
        var scene=new AdaptedScene(1,1,"jo","Desk","Wharf",text,[],[],[citation],[],
            [new("Check the entry","I read the entry.","",null,null,"","") { Local=true,Minutes=1 },
             new("Leave","I leave.","",null,null,"","")])
            { World=new() { Reality=new(reality,"inferred",citation) } };
        var draft=new StudioDraft(new("A summer","Wharf",["Follow the timetable."],[],[citation]),
            [new("jo","Jo",[],"A traveller.","","",[citation])],[scene]);
        var temp=Directory.CreateTempSubdirectory("numa-deductions-");
        try
        {
            var directory=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"quay","1.0","The quay","Writer",draft,source,["jo"]);
            var package=StoryPackage.Load(directory);
            var start=package.StartReading("as-jo");
            var action=StoryEngine.Available(package.Book,start).Single(a=>a.Label=="Check the entry");
            var next=StoryEngine.Apply(package.Book,start,action.Id);
            Check.That(package.Book.FormatVersion==20 &&
                CharacterReality.Supported(package.Book.FindScene(next.SceneId)!,next,"jo","record"),
                "Studio compiles a cited chain with the correct format and local action bindings.");
        }
        finally { temp.Delete(true); }
    }

    // Find a witnessed action that leaves both speakers in place. Chapter
    // numbers can skip ahead on a viewpoint's route and IDs are opaque.
    private static (Reading Before,string Action,string Witness) Encounter(StoryPackage package)
    {
        static bool Usable(string text) => text.Length is >=4 and <240 &&
            text.Trim()==text && !text.Any(char.IsControl) && text.Any(char.IsLetter);
        static bool Stays(StoryAction action) => action.To==null && action.Account==null &&
            !RecordedTurn.IsControl(action) && action.Passage.Split(". ",2) is [var first,_] && Usable(first);
        var book=package.Book;
        var sites=book.Scenes.Where(s=>!s.Ending && s.World?.Reality==null && s.Interventions.Count==0 &&
            s.People.Exists(p=>!p.Masked && p.HearsSpeech && p.Id!=s.ViewpointId) && s.Actions.Exists(Stays) &&
            s.Passage.Split(". ",3) is [var first,var second,_] && Usable(first) && Usable(second) && first!=second)
            .ToDictionary(s=>s.Id);
        var views=sites.Values.Select(s=>s.ViewpointId).ToHashSet();
        foreach (var scenario in book.Scenarios.Where(s=>book.FindScene(s.Scene) is {} start &&
                     views.Contains(start.ViewpointId)).Take(16))
        {
            var state=package.StartReading(scenario.Id);
            var visited=new HashSet<string>();
            while (visited.Count<128 && visited.Add(state.SceneId) && book.FindScene(state.SceneId) is { Ending:false } scene)
            {
                var available=StoryEngine.Available(book,state);
                if (sites.ContainsKey(scene.Id) &&
                    scene.At(state).People.FirstOrDefault(p=>!p.Masked && p.HearsSpeech && p.Id!=scene.ViewpointId) is {} witness &&
                    scene.Actions.Find(a=>Stays(a) && available.Any(option=>option.Id==a.Id)) is {} choice)
                    return (state,choice.Id,witness.Id);
                var move=scene.Actions.Find(a=>a.To is {} next && !visited.Contains(next) &&
                    book.FindScene(next)?.ViewpointId==scene.ViewpointId && available.Any(option=>option.Id==a.Id));
                if (move==null) break;
                state=StoryEngine.Apply(book,state,move.Id);
            }
        }
        throw new InvalidOperationException("No reachable published encounter supplied two clues and a witnessed in-place action.");
    }

    // Attribute source text and evidence to the already authored choices
    // on an isolated copy. The published edition is never modified.
    private static async Task Published(string root)
    {
        var (before,action,person)=Encounter(StoryPackage.Load(root));
        var sceneId=before.SceneId;
        var data=JsonNode.Parse(File.ReadAllBytes(Path.Combine(root,"book.json")))!.AsObject();
        data["formatVersion"]=Math.Max(20,data["formatVersion"]!.GetValue<int>());
        var modules=Directory.GetFiles(Path.Combine(root,"world"),"*.json").Select(file=>
            (Name:Path.GetFileName(file),Data:JsonNode.Parse(File.ReadAllBytes(file))!.AsObject())).ToArray();
        var site=modules.Select(m=>m.Data).Prepend(data).SelectMany(m=>m["scenes"]?.AsArray() ?? [])
            .Single(s=>s!["id"]!.ToString()==sceneId)!;
        var choice=site["actions"]!.AsArray().Single(a=>a!["id"]!.ToString()==action)!;
        var viewer=site["viewpointId"]?.ToString() ?? Viewer;
        var words=site["passage"]!.ToString().Split(". ");
        var claim=words[0]+".";
        var value=choice["passage"]!.ToString().Split(". ")[0]+".";
        var evidence=new CharacterRealityRules
        {
            Impressions=[
                new("opening",viewer,"clue",claim),
                new("location",viewer,"clue",words[1]),
                new("action",viewer,"clue",value) { ActionId=action }
            ],
            Deductions=[
                new("first",viewer,["opening","location"],"Initial impression.","Provisional finding."),
                new("second",viewer,["first","action"],"Second impression.","Verified finding.")
            ]
        };
        site["world"] ??= new JsonObject();
        site["world"]!["reality"]=JsonSerializer.SerializeToNode(evidence,JsonSerializerOptions.Web);
        site["actions"]!.AsArray().Add(JsonSerializer.SerializeToNode(new StoryAction
        {
            Id="check-observation",Label="Verify the observation",Passage=claim,Account=new(viewer,"record",claim,"observed")
        },JsonSerializerOptions.Web));
        choice["account"]=JsonSerializer.SerializeToNode(new CharacterAccount(person,"record",claim,"observed")
            { HeardBy=[viewer] },JsonSerializerOptions.Web);
        var package=StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),File.ReadAllBytes(Path.Combine(root,"world.json")),
            modules.Select(m=>(m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Data))).ToArray());
        var edition=new PublishedBook(package.Book,package.Guide,"check",new Dictionary<string,string>());
        var opening=package.StartReading(before.ScenarioId);
        foreach (var turn in before.Turns) opening=StoryEngine.Apply(package.Book,opening,turn.ActionId);
        Check.That(opening.SceneId==sceneId && StoryEngine.Available(package.Book,opening).Any(a=>a.Id==action),
            "The isolated edition must still reach the selected encounter with the witnessed choice available.");
        var current=PreviewNavigation.Open(edition,opening);
        current=await PreviewNavigation.AdvanceAsync(edition,current,null,action,()=>null);
        var run=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(current))!;
        var after=await PreviewNavigation.AdvanceAsync(edition,run,null,"check-observation",()=>null);
        Check.That(CharacterReality.Supported(edition.Scene(sceneId),after.State,viewer,"second") &&
            run.Moments[^1].Text.Contains("Verified finding.") &&
            !after.Moments[^1].Text.Contains("Verified finding.") &&
            KnowledgeHistory.Reliability(after.State,viewer,person,"record")==1 &&
            KnowledgeHistory.Reliability(run.State,viewer,person,"record")==0,
            "The original scene resolves the chain and learns from a verified witness only after the check.");
    }
}
