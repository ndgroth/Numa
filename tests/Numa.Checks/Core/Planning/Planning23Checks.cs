using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class Planning23Checks
{
    internal static async Task RunAsync()
    {
        await Agenda();
        await Workers();
        await EventChanges();
        if (Program.IncludeGateChecks()) await Gate();
        Console.WriteLine("Passed combined deadlines, confirmed changes of terms and witnessed disruptions to autonomous jobs.");
    }

    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Play(PublishedBook book,SavedRun? saved,params string[] steps)
    {
        var run=saved ?? PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var step in steps)
            run=await PreviewNavigation.AdvanceAsync(book,run,null,step,()=>null);
        return run;
    }

    private static PublishedBook Edition(StoryPackage package) =>
        new(package.Book,package.Guide,"check",new Dictionary<string,string>());

    private static BookEdition Fixture(bool sees=true,bool accepted=true)
    {
        const string desk="The register is open.";
        const string gate="The yard gate stands open.";
        return new()
        {
            Id="timetable",FormatVersion=23,Edition="1.0",Title="Planner",Description="A small test",Author="Writer",
            StartScene="yard",Cover="cover.png",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Scenes=[new()
            {
                Id="yard",Title="Yard",Location="Station yard",ViewpointName="Tay",Passage=gate,
                People=[new() { Id="guard",Name="Lee",CanConverse=true,HearsSpeech=true,ObservesActions=true }],
                Actions=[
                    new() { Id="promise-gate",Label="Promise to hold the gate",Passage="I promise.",
                        Team=new("yard","gate","offer",gate) { PartnerId="guard",Task="Hold the gate",
                            ValidForMinutes=9,Response="accepted" } },
                    new() { Id="hold-gate",Label="Hold the gate",Passage="I hold the gate.",Minutes=1,
                        Team=new("yard","gate","contribute",gate) },
                    new() { Id="go-desk",Label="Return to the desk",Passage="I go back.",To="desk",Minutes=2 }]
            },new()
            {
                Id="desk",Title="Desk",Location="Station office",ViewpointName="Tay",Passage=desk,
                People=[new() { Id="clerk",Name="Ren",CanConverse=true,HearsSpeech=true,ObservesActions=sees },
                    new() { Id="porter",Name="Joe",CanConverse=true,HearsSpeech=true,ObservesActions=true }],
                Actions=[
                    new() { Id="promise-parcel",Label="Set a collection time",Passage="I agree on a time.",
                        Team=new("mail","parcel","offer",desk) { PartnerId="clerk",Task="Hand over the parcel",
                            AvailableAfterMinutes=6,ValidForMinutes=9,Priority=3,Response="accepted" } },
                    new() { Id="parcel",Label="Hand over the parcel",Passage="I hand it over.",Minutes=3,
                        Team=new("mail","parcel","contribute",desk) },
                    new() { Id="extend-parcel",Label="Ask for more time",Passage=accepted ? "Three more minutes." : "No.",
                        Team=new("mail","parcel","extend",desk) { ValidForMinutes=3,Response=accepted ? "accepted" : "declined" } },
                    new() { Id="delegate-parcel",Label="Ask Joe to handle the parcel",Passage="Joe takes over.",
                        Team=new("mail","parcel","delegate",desk) { DelegateId="porter" } },
                    new() { Id="withdraw-parcel",Label="Cancel the collection",Passage="I withdraw.",
                        Team=new("mail","parcel","withdraw",desk) },
                    new() { Id="write",Label="Write a letter",Passage="I finish the letter.",Minutes=8,
                        Timing=new("I pause.") { Activity="working" } },
                    new() { Id="disturb",Label="Move a page",Passage="I move a page." },
                    new() { Id="check",Label="Check the register",Passage="I count the sheets." },
                    new() { Id="go-yard",Label="Reach the yard",Passage="I go out.",To="yard",Minutes=1 }]
            }]
        };
    }

    private static PublishedBook Publish(BookEdition edition) => Edition(StoryPackage.Load(
        JsonSerializer.SerializeToUtf8Bytes(edition,JsonSerializerOptions.Web),"""{"entries":[]}"""u8.ToArray()));

    private static async Task Agenda()
    {
        foreach (bool accepts in new[] {true,false})
        {
            var book=Publish(Fixture(accepted:accepts));
            var start=Reload(await Play(book,null,"promise-gate","go-desk","promise-parcel"));
            const string question="Can I write a letter and keep all my commitments?";
            var plan=GoalPlanning.Schedule(book.Book,start.State,question);
            Check.That(plan is { WorkNow:2,TravelMinutes:3,Itinerary.Count:2,Conflicts.Count:0 } &&
                plan.Itinerary[0].Task=="Hold the gate" && plan.Itinerary[1].Finish==11,
                "The second stop limits time at the desk even though the gate deadline alone allows five minutes.");
            await Check.ThrowsAsync<ClarificationNeeded>(()=>Play(book,start,question),
                "A schedule offers only a possible first step, with no passage of time.");
            await Check.ThrowsAsync<InvalidOperationException>(()=>Play(book,start,"Hand over the parcel"),
                "A reader cannot fulfil the appointment before the agreed window.");
            var interrupted=Reload(await Play(book,start,
                "Write a letter for 1 minute then Reach the yard then Hold the gate then Return to the desk then Hand over the parcel"));
            Check.That(interrupted.Moments[^1].Sequence?.Next=="Write a letter for 1 minute",
                "A paused sequence reserves time for both tasks.");
            var late=await Play(book,start,"wait 3 minutes");
            var risk=GoalPlanning.Agenda(book.Book,late.State);
            Check.That(risk is { Feasible:false,Conflicts:["Hold the gate"],Itinerary:[{ Task:"Hand over the parcel" }] } &&
                risk.Options.Contains("Ask for more time") && risk.Options.Contains("Ask Joe to handle the parcel") &&
                risk.Options.Contains("Cancel the collection"),"Report the lower-priority risk and retain three distinct remedies.");
            var delegated=await Play(book,late,"Ask Joe to handle the parcel");
            Check.That(GoalPlanning.Agenda(book.Book,delegated.State)?.Itinerary.Count==1 &&
                delegated.State.SocialHistory.Exists(s=>s.Team is { Worker:"porter",Status:"accepted" }),
                "An explicit delegation alone transfers the obligation.");
            var changed=Reload(await Play(book,late,"Ask for more time"));
            var revised=GoalPlanning.Agenda(book.Book,changed.State);
            Check.That(revised?.Feasible==accepts && GoalPlanning.Agenda(book.Book,late.State)?.Feasible==false,
                "The counterpart can refuse an extension, and the untouched branch retains the original terms.");
            if (!accepts) continue;
            var done=await Play(book,changed,"go-yard","hold-gate","go-desk","Hand over the parcel");
            Check.That(done.State.Minute==12 && GoalPlanning.Agenda(book.Book,done.State)==null,
                "The revised order actually fulfils both commitments.");
        }
    }

    private static async Task Workers()
    {
        foreach (bool sees in new[] {true,false})
        {
            var data=Fixture(sees);
            const string clue="The register is open.";
            StoryEventRule Job(string id,int value) => new(id,null,"clerk","desk","Collate the sheets.")
            {
                OnEntry=["desk"],Evidence=clue,PlanId="sheets",
                Forecast=new([new("service",1,value)]) { Schedule=new(10) { Execution=new()
                    { GraceMinutes=10,Rework=[new(2,ActionId:"disturb",InspectActionId:"check",Visible:"The clerk recounts a page.")] } } },
                Discoveries=[new("desk","All sheets are sorted.")]
            };
            data.EventRules.AddRange([Job("sort",10),Job("copy",1),
                new("visitor",null,"clerk","desk","Meet the visitor.") { OnEntry=["desk"],Delay=2,Evidence=clue,Appointment=new(3) },
                new("call",null,"clerk","desk","Make a call.") { OnEntry=["desk"],Delay=7,Evidence=clue,Appointment=new(3) }]);
            var book=Publish(data);
            var arrival=await Play(book,null,"go-desk");
            var busy=Reload(await Play(book,arrival,"wait 14 minutes"));
            CharacterWork? JobAt(SavedRun saved) => CharacterSchedules.Work(book.Book,saved.State,"clerk");
            Check.That(JobAt(busy) is { Worked:4,Start:12,Due:22 } &&
                busy.State.Events.Count(e=>e.Outcome==EventOutcome.Applied)==2,
                "A long job fits only after both booked appointments.");
            var moved=Reload(await Play(book,busy,"Move a page"));
            Check.That(JobAt(moved)?.Worked==(sees ? 2 : 4) &&
                moved.Moments[^1].Text.Contains("recounts")==sees,
                "No reaction or early hint can follow a movement the worker did not see.");
            var inspected=Reload(await Play(book,moved,"Check the register"));
            Check.That(JobAt(inspected) is { Worked:2,Due:24 } && JobAt(busy)?.Worked==4 &&
                StoryEvents.AtRevision(inspected.State,busy.State.Revision).Single(e=>e.RuleId=="sort") is
                    { DueMinute:22,Reviews:null },"Inspection discovers missed rework exactly once. Rewind restores earned progress.");
            var done=await Play(book,inspected,"wait 8 minutes");
            Check.That(done.State.Events.Single(e=>e.RuleId=="sort") is { Outcome:EventOutcome.Applied,ResolvedMinute:24 } &&
                done.Moments[^1].Text.Contains("All sheets are sorted."),"Completion moves by only the affected two minutes.");
        }
    }

    private static async Task Gate()
    {
        var root=Path.Combine(Program.FindBooks(),"gold-rush");
        var source=Program.HistoricalGoldRushPath(Program.FindBooks());
        static JsonObject Read(string path)=>JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
        var data=Read(Path.Combine(source,"book.json"));
        data["formatVersion"]=23;
        var modules=Directory.GetFiles(Path.Combine(source,"world"),"*.json")
            .Select(f=>(Name:Path.GetFileName(f),Doc:Read(f))).ToArray();
        var scenes=modules.Select(m=>m.Doc).Prepend(data).SelectMany(d=>d["scenes"]?.AsArray() ?? [])
            .ToDictionary(s=>s!["id"]!.ToString(),s=>s!.AsObject());
        var proposal=Read(Path.Combine(root,"adaptations","2.5.4-format23.json"));
        foreach (var choice in proposal["choices"]!.AsArray().Where(c=>c!["action"]!["id"]!.ToString()=="ask-gate-measurement" ||
            c["action"]!["team"]?["project"]?.ToString()=="step-drainage"))
            scenes[choice!["scene"]!.ToString()]["actions"]!.AsArray().Add(choice["action"]!.DeepClone());
        foreach (var row in proposal["extensions"]!.AsArray())
        {
            string id=row!["action"]!.ToString();
            if (id is not ("clean-steps" or "offer-gate")) continue;
            var action=scenes[row["scene"]!.ToString()]["actions"]!.AsArray().Single(a=>a!["id"]!.ToString()==id)!;
            if (id=="offer-gate") action["team"]!["validForMinutes"]=row["validForMinutes"]!.DeepClone();
            else action["timing"]!["work"]=new JsonObject { ["resume"]=row["work"]!["resume"]!.DeepClone() };
        }
        foreach (var row in proposal["events"]!.AsArray().Where(e=>e!["planId"]?.ToString()=="measure-gate-drop"))
            (data["eventRules"] ??=new JsonArray()).AsArray().Add(row!.DeepClone());
        var book=Edition(StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),File.ReadAllBytes(Path.Combine(source,"world.json")),
            modules.Select(m=>(m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Doc))).ToArray()));
        await CandidateAsync(book);
    }

    private static async Task EventChanges()
    {
        const string evidence="The register is open.";
        StoryEventRule Job(string id,int value,int duration) => new(id,null,"clerk","desk","Collate the sheets.")
        {
            OnEntry=["desk"],Evidence=evidence,PlanId="shift",
            Forecast=new([new("service",1,value)]) { Schedule=new(duration) { Execution=new()
                { Rework=[new(2,EventId:"wind")] } } }
        };
        var data=Fixture();
        data.EventRules.AddRange([Job("long",8,15),Job("short",2,6),
            new("wind",null,"porter","desk","Open the door.") { OnEntry=["desk"],Delay=3 },
            new("train",null,"clerk","desk","Meet the train.") { OnEntry=["desk"],Delay=8,Evidence=evidence,Appointment=new(2) }]);
        var book=Publish(data);
        var desk=await Play(book,null,"go-desk");
        var waited=Reload(await Play(book,desk,"wait 4 minutes"));
        Check.That(CharacterSchedules.Work(book.Book,waited.State,"clerk") is
            { RuleId:"short",Worked:2,Remaining:4,Due:10 },
            "The clerk chooses a shorter job to keep an appointment and repeats only the disturbed section.");
        var done=await Play(book,waited,"wait 7 minutes");
        Check.That(done.State.Events.Any(e=>e.RuleId=="short" && e.ResolvedMinute==10) &&
            done.State.Events.Any(e=>e.RuleId=="train" && e.ResolvedMinute==12),
            "An event inside a long wait changes the clock without swallowing the next appointment.");
        data.EventRules[0]=Job("long",8,1);
        Check.Throws<BookValidationException>(data.Validate,"Rework cannot exceed the whole job.");
    }

    internal static async Task CandidateAsync(PublishedBook book)
    {
        var gate=await Play(book,null,"open-gate","take-room","learn-the-gate","try-latch-yourself");
        var started=await Play(book,gate,"ask-gate-measurement","wait 6 minutes");
        var moved=Reload(await Play(book,started,"test-gate-weight"));
        var prior=CharacterSchedules.Work(book.Book,started.State,"graham-pike");
        var revised=CharacterSchedules.Work(book.Book,moved.State,"graham-pike");
        Check.That(prior is { Worked:4 } && revised is { Worked:3,Remaining:7 } && revised.Due==prior.Due+2 &&
            moved.Moments[^1].Text.Contains("rubbed out the lower stroke"),
            "One more minute elapses as Max lifts the rail. Graham retains three productive minutes of the five.");
        var oldFinish=await Play(book,moved,"wait 5 minutes");
        var finished=await Play(book,oldFinish,"wait 2 minutes");
        Check.That(CharacterSchedules.Work(book.Book,oldFinish.State,"graham-pike") is { Remaining:2 } &&
            !CharacterSchedules.CanRespond(book.Book,oldFinish.State,"graham-pike",oldFinish.State.Minute) &&
            finished.State.Events.Single(e=>e.RuleId=="measure-gate-drop-full").ResolvedMinute==revised!.Due &&
            finished.Moments[^1].Text.Contains("Two pencil strokes"),"The worker and result stay unavailable until the revised finish.");

        var timed=Reload(await Play(book,gate,"offer-gate","back-to-back-steps","offer-drainage-check"));
        const string question="Can I finish cleaning the steps and keep all my commitments?";
        var plan=GoalPlanning.Schedule(book.Book,timed.State,question);
        Check.That(plan is { WorkNow:9,Itinerary.Count:2,Conflicts.Count:0 },
            "The gate, trip back and three-minute reading together leave nine minutes for the steps.");
        await Check.ThrowsAsync<ClarificationNeeded>(()=>Play(book,timed,question),"The reader sees a proposal before committing time.");
        var late=Reload(await Play(book,timed,"wait 10 minutes"));
        var conflict=GoalPlanning.Agenda(book.Book,late.State);
        Check.That(conflict is { Conflicts:["Hold the gate for the barrow"] } &&
            conflict.Options.Contains("Ask Graham for three more minutes at the steps"),
            "The delayed reader can request more time for the higher-priority water check.");
        var extended=Reload(await Play(book,late,"ask-drainage-extension"));
        Check.That(GoalPlanning.Agenda(book.Book,extended.State) is { Feasible:true,Itinerary.Count:2 },
            "The additional three minutes make both commitments possible.");
        var kept=await Play(book,extended,"learn-the-gate","hold-gate","back-to-back-steps","time-drainage");
        Check.That(kept.State.Minute==timed.State.Minute+15 && GoalPlanning.Agenda(book.Book,kept.State)==null,
            "Both appointments can be honoured on the actual route.");
    }
}
