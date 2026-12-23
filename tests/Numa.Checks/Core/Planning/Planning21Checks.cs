using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class Planning21Checks
{
    internal static async Task RunAsync()
    {
        if (Program.IncludeGateChecks()) await GoldRushAsync();
        await BeaconAsync();
        await FutureAsync();
        ActorPlans();
        Console.WriteLine("Passed prospective intentions, confirmation, changing travel budgets and private schedule decisions.");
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

    private static IntentionCard Only(PublishedBook book,SavedRun run) =>
        ReaderIntentions.Visible(book.Book,book.Scene(run.State.SceneId).At(run.State),run.State).Single();

    private static PublishedBook Edition(StoryPackage package) =>
        new(package.Book,package.Guide,"check",new Dictionary<string,string>());

    private static async Task GoldRushAsync()
    {
        var root=Path.Combine(Program.FindBooks(),"gold-rush");
        var source=Program.HistoricalGoldRushPath(Program.FindBooks());
        static JsonObject Read(string path)=>JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
        var data=Read(Path.Combine(source,"book.json"));
        data["formatVersion"]=21;
        var modules=Directory.GetFiles(Path.Combine(source,"world"),"*.json")
            .Select(f=>(Name:Path.GetFileName(f),Doc:Read(f))).ToArray();
        var scenes=modules.Select(m=>m.Doc).Prepend(data).SelectMany(d=>d["scenes"]?.AsArray() ?? [])
            .ToDictionary(s=>s!["id"]!.ToString(),s=>s!.AsObject());
        var proposal=Read(Path.Combine(root,"adaptations","1.17.17-format20.json"));
        foreach (var row in proposal["choices"]!.AsArray())
        {
            var action=row!["action"]!;
            if (action["id"]!.ToString() is not ("clean-steps" or "offer-gate")) continue;
            var target=scenes[row["scene"]!.ToString()]["actions"]!.AsArray()
                .Single(c=>c!["id"]!.ToString()==action["id"]!.ToString())!;
            if (action["team"] != null) target["team"]=action["team"]!.DeepClone();
            else target["timing"]!["work"]=new JsonObject { ["resume"]=action["timing"]!["work"]!["resume"]!.DeepClone() };
        }
        var book=Edition(StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),File.ReadAllBytes(Path.Combine(source,"world.json")),
            modules.Select(m=>(m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Doc))).ToArray()));
        var gate=await Play(book,null,"open-gate","take-room","learn-the-gate","try-latch-yourself");
        var sent=await Play(book,gate,"back-to-back-steps","prepare-gate-text","send-gate-text");
        foreach (var order in new[] {"When Graham replies, open his message.","If Graham replies, open Graham’s reply.",
            "If Graham replies then open his message."})
        {
            var planned=Reload(await Play(book,sent,order));
            var card=Only(book,planned);
            Check.That(card.ReadyAction==null && planned.State.Minute==sent.State.Minute,
                "The actor can remember the future goal without confirming the reply exists.");
            await Check.ThrowsAsync<InvalidOperationException>(()=>Play(book,planned,"carry out "+card.Id),
                "A stored goal cannot open a future message.");
            var reply=Reload(await Play(book,planned,"wait 10 minutes"));
            Check.That(reply.State.Minute==sent.State.Minute+6 && Only(book,reply).ReadyAction=="open-gate-reply" &&
                Correspondence.Status(reply.State,"gate-reply","protagonist")=="delivered" &&
                !reply.Moments[^1].Text.Contains("room for the wheel"),"The signal wakes the reader before disclosure.");
            var opened=await Play(book,reply,"carry out "+card.Id);
            Check.That(Correspondence.Status(opened.State,"gate-reply","protagonist")=="read" &&
                ReaderIntentions.Visible(book.Book,book.Scene("service-path"),opened.State).Count==0,
                "Explicit confirmation opens just the matching reply.");
            var cancelled=await Play(book,planned,"cancel intention "+card.Id,"wait 8 minutes");
            Check.That(cancelled.State.Minute==sent.State.Minute+8 && Only(book,reply).ReadyAction=="open-gate-reply",
                "A cancelled intention cannot stop another branch.");
        }

        const string question="Can I finish cleaning the steps and still get back in time to hold the gate?";
        var accepted=Reload(await Play(book,gate,"offer-gate","back-to-back-steps"));
        var soon=GoalPlanning.Schedule(book.Book,accepted.State,question);
        Check.That(GoalPlanning.Schedule(book.Book,accepted.State,"Can I finish cleaning the steps within ten minutes?")
            is { Feasible:false,Slack:-2 } && GoalPlanning.Schedule(book.Book,accepted.State,"Can I finish cleaning the steps by noon?")
            is { Feasible:true },"A personal time limit or clock deadline can constrain a job without a promise.");
        Check.That(soon is { Feasible:true,WorkMinutes:12,TravelMinutes:1,DutyMinutes:1,Slack:1 },
            "There are 15 minutes left and 14 minutes of effort including the walk.");
        await Check.ThrowsAsync<ClarificationNeeded>(()=>Play(book,accepted,question),
            "Asking for advice leaves the current scene untouched.");
        var onTime=await Play(book,accepted,soon!.Options[0],"learn-the-gate","hold-gate");
        Check.That(onTime.State.Minute==accepted.State.Minute+14,"The forecast can be played through the normal reader.");
        var late=await Play(book,accepted,"wait 3 minutes");
        var tooLate=GoalPlanning.Schedule(book.Book,late.State,question);
        Check.That(tooLate is { Feasible:false,Slack:-2 } && tooLate.Options.Count>1,
            "The same plan cannot fit after a three-minute pause.");
        var revised=await Play(book,late,tooLate!.Options[0],"learn-the-gate","hold-gate");
        Check.That(revised.State.Minute==tooLate.DeadlineMinute &&
            ActivityProgress.Latest(revised.State,"protagonist","service-path","clean-steps")?.Remaining==2,
            "The partial-work suggestion leaves time to reach and fulfil the obligation.");
    }

    private static async Task BeaconAsync()
    {
        var root=Path.Combine(Program.FindBooks(),"the-last-beacon");
        var temp=Directory.CreateTempSubdirectory("numa-schedule-");
        try
        {
            var result=await EditionUpgrade.CreateAsync(Path.Combine(root,"1.2.1"),temp.FullName,"2.6.0",
                reanalyse:true,proposalsFile:Path.Combine(root,"adaptations","1.2.1-format20.json"));
            var data=JsonNode.Parse(File.ReadAllBytes(Path.Combine(result.Directory,"book.json")))!.AsObject();
            data["formatVersion"]=21;
            var modules=Directory.GetFiles(Path.Combine(result.Directory,"world"),"*.json")
                .Select(f=>(Path.GetFileName(f),File.ReadAllBytes(f))).ToArray();
            var book=Edition(StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),
                File.ReadAllBytes(Path.Combine(result.Directory,"world.json")),modules));
            var away=Reload(await Play(book,null,"give-time","go-to-landing"));
            const string question="Can I inspect the lunch tin and get back to the landing within 2 minutes?";
            var plan=GoalPlanning.Schedule(book.Book,away.State,question);
            const string both="Can I inspect both inside and underneath the lunch tin and still get back to the landing within two minutes?";
            Check.That(GoalPlanning.Schedule(book.Book,away.State,both) is { Feasible:false,WorkMinutes:2,TravelMinutes:1,Slack:-1 } &&
                GoalPlanning.Schedule(book.Book,away.State,both.Replace("two","three")) is { Feasible:true,Slack:0 },
                "Both inspections require a separate minute even before the optional underneath action has appeared.");
            Check.That(plan is { Feasible:true,WorkMinutes:1,TravelMinutes:1,Slack:0 } &&
                GoalPlanning.Schedule(book.Book,away.State,question.Replace("2 minutes","1 minute")) is { Feasible:false },
                "The return journey includes both known legs and the inspection.");
            var returned=await Play(book,away,plan!.Options[0],"inspect-tin","go-to-landing");
            Check.That(returned.State.Minute-away.State.Minute==2 && returned.State.SceneId==away.State.SceneId,
                "The known crossing fits without assuming there is a ticket.");
        }
        finally { temp.Delete(true); }
    }

    private static BookEdition Fixture(int format=21,bool busy=false) => new()
    {
        Id="planning",FormatVersion=format,Edition="1.0",Title="Planner",Description="A small test",Author="Writer",
        StartScene="desk",Cover="cover.png",IncidentalPolicy=new(),
        NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
        Calendar=busy ? new() { Schedules=[new("clerk",[new(5,5,"desk","work","The register is open.")])] } : null,
        Situations=[new("cash","protagonist","Balance") { InitialValue=2,Unit="dollars",Minimum=0 }],
        Facts=[new() { Id="parcel",Label="The package arrived.",Kind="event",ReaderVisible=true }],
        Scenes=[new()
        {
            Id="desk",Title="Desk",Location="Station",ViewpointName="Tay",
            Passage="The register is open. The letter is on the desk.",
            People=[new() { Id="clerk",Name="Ren",CanConverse=true,HearsSpeech=true,ObservesActions=true }],
            World=new() { Social=new() { Conversations=[
                new("letter","the letter",[new("clerk","protagonist","say","I found the letter.")])
                    { WhenAddressed=true,Reply=new("answered") { Form="what" } }] } },
            Actions=[
                new() { Id="waiter",Label="Check the platform",Passage="I check the platform." },
                new() { Id="inspect",Label="Inspect the package",Passage="I check it.",Requires=["parcel"] },
                new() { Id="deposit",Label="Collect the payment",Passage="I take the money.",
                    SituationChanges=[new("cash") { Delta=8 }] },
                new() { Id="fee",Label="Pay a service fee",Passage="I pay a fee.",
                    SituationChanges=[new("cash") { Delta=-1 }] },
                new() { Id="pay",Label="Pay the outstanding bill",Passage="The bill is paid.",
                    SituationRequires=[new("cash") { AtLeast=10 }],SituationChanges=[new("cash") { Delta=-10 }] }
            ]
        }],
        EventRules=[new("arrival",new("desk","waiter"),"clerk","desk","Deliver the package.")
            { Delay=3,Add=["parcel"],Discoveries=[new("desk","The package arrives.")] }]
    };

    private static async Task FutureAsync()
    {
        var book=Edition(StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(Fixture(),JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()));
        var order=await Play(book,null,"When the delivery arrives, inspect the package.","Check the platform");
        var delivered=Reload(await Play(book,order,"wait 12 minutes"));
        Check.That(delivered.State.Minute==3 && Only(book,delivered).ReadyAction=="inspect",
            "A witnessed arrival offers an inspection.");
        var undisclosed=Fixture();
        undisclosed.Facts[0]=new() { Id="parcel",Label="The package arrived.",Kind="event",KnownTo=["clerk"] };
        undisclosed.EventRules[0]=undisclosed.EventRules[0] with { Discoveries=[] };
        var hidden=Edition(StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(undisclosed,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()));
        var quiet=await Play(hidden,null,"When the delivery arrives, inspect the package.","Check the platform","wait 12 minutes");
        Check.That(quiet.State.Minute==12 && Only(hidden,quiet).ReadyAction==null,
            "Private changes cannot stop a wait or confirm a delivery by themselves.");
        var saved=Reload(await Play(book,null,"When I have enough money, pay the outstanding bill."));
        Check.That(Only(book,saved).ReadyAction==null,"The debit cannot happen before funds arrive.");
        var paid=Reload(await Play(book,saved,"Collect the payment"));
        var ready=Only(book,paid);
        Check.That(ready.ReadyAction=="pay" && paid.State.SituationHistory.Last().Value==10 &&
            (await Play(book,paid,"carry out "+ready.Id)).State.SituationHistory.Last().Value==0,
            "A known balance triggers only an offer, and confirmation spends exactly the known amount.");
        var lost=await Play(book,paid,"Pay the outstanding bill");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(book,lost,"carry out "+ready.Id),
            "The original expense cannot be confirmed after the funds are gone.");
        var fee=await Play(book,paid,"Pay a service fee");
        Check.That(Only(book,fee).ReadyAction==null,"An expense can make a pending intention temporarily unaffordable.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(book,fee,"carry out "+ready.Id),
            "A depleted balance must be checked before confirmation.");
        var listen=await Play(book,null,"If she mentions the letter again, ask where she found it.");
        var heard=Reload(await Play(book,listen,"Ask Ren, What about the letter?"));
        Check.That(Only(book,heard).ReadyAction=="reader:confirm-speech" &&
            !heard.Moments[^1].Text.Contains("Where did you find") &&
            (await Play(book,heard,"carry out "+Only(book,heard).Id)).Moments[^1].Text.Contains("Where did you find the letter?"),
            "A received line can prepare a grounded follow-up without speaking on the reader's behalf.");
    }

    private static void ActorPlans()
    {
        BookEdition Scenario(bool busy,int format=21,int minutes=6)
        {
            var book=Fixture(format,busy);
            StoryEventRule Task(string id,int value,int work,int preparation,int priority) =>
                new(id,null,"clerk","desk","Decide what to do next.")
                {
                    OnEntry=["desk"],Delay=1,PlanId="shift",Evidence="The register is open.",
                    Forecast=new([new("service",1,value)]) { Schedule=new(work)
                        { PreparationMinutes=preparation,ReserveMinutes=1,TravelMinutes=1,WithinMinutes=10,Priority=priority } }
                };
            book.EventRules.AddRange([Task("long",4,minutes,1,3),Task("short",7,1,0,1)]);
            return book;
        }
        Check.Throws<BookValidationException>(Scenario(false,20).Validate,"Schedule estimates require format 21.");
        Check.Throws<BookValidationException>(Scenario(false,21,-1).Validate,"Negative work is invalid.");
        string Choice(BookEdition book) => PhysicalItems.Wait(book,StoryEngine.Start(book),"wait one minute")!
            .Value.State.Events.Single().RuleId;
        Check.That(Choice(Scenario(false))=="long" && Choice(Scenario(true))=="short" &&
            Choice(Scenario(false,21,8))=="short","A private priority selects a longer task only when the whole job fits.");
    }
}
