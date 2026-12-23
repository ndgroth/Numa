using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class Mail20Checks
{
    private const string Viewer = "protagonist", Gardener = "graham-pike";

    internal static async Task RunAsync()
    {
        if (Program.IncludeGateChecks()) await GateAsync();
        await LetterAsync();
        Responsibility();
        TeamReleases();
        Console.WriteLine("Passed intent-aware mail, witnessed obligations, alternate methods, timed roles and accountability.");
    }

    private static SavedRun Reload(SavedRun run) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;

    private static async Task<SavedRun> Play(PublishedBook book,SavedRun? start,params string[] steps)
    {
        var current=start ?? PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var command in steps)
        {
            bool choice=current.Moments[^1].Menu?.Any(c=>c.Id==command)==true;
            var words=choice ? null : StoryEngine.Available(book.Book,current.State)
                .FirstOrDefault(a=>a.Id==command)?.Label ?? command;
            current=await PreviewNavigation.AdvanceAsync(book,current,choice ? command : null,words,()=>null);
        }
        return current;
    }

    private static PublishedBook Edition(string id,string version,Action<JsonObject,Dictionary<string,JsonObject>> edit)
    {
        var root=Path.Combine(Program.FindBooks(),id);
        var path=Program.TestEditionPath(Program.FindBooks(), id, version);
        static JsonObject Read(string path)=>JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
        var data=Read(Path.Combine(path,"book.json"));
        data["formatVersion"]=20;
        var modules=Directory.GetFiles(Path.Combine(path,"world"),"*.json")
            .Select(f=>(Name:Path.GetFileName(f),Doc:Read(f))).ToArray();
        var scenes=modules.Select(m=>m.Doc).Prepend(data).SelectMany(doc=>doc["scenes"]?.AsArray() ?? [])
            .ToDictionary(s=>s!["id"]!.ToString(),s=>s!.AsObject());
        void AddOrReplace(JsonArray rows, JsonNode row)
        {
            var existing = rows.SingleOrDefault(item => item!["id"]!.ToString() == row["id"]!.ToString());
            if (existing is null) rows.Add(row.DeepClone());
            else rows[rows.IndexOf(existing)] = row.DeepClone();
        }
        var proposal=Read(Path.Combine(root,"adaptations",(id=="gold-rush" ? "1.17.17" : version)+"-format20.json"));
        foreach (var choice in proposal["choices"]!.AsArray())
        {
            var action=choice!["action"]!;
            if (action["message"]!=null || action["team"]!=null)
                AddOrReplace(scenes[choice["scene"]!.ToString()]["actions"]!.AsArray(), action);
        }
        foreach (var rule in proposal["events"]!.AsArray().Where(e=>e!["initiative"]?["messageId"]!=null))
            AddOrReplace((data["eventRules"] ??= new JsonArray()).AsArray(), rule!);
        edit(data,scenes);
        var package=StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),
            File.ReadAllBytes(Path.Combine(path,"world.json")),
            modules.Select(m=>(m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Doc))).ToArray());
        return new(package.Book,package.Guide,"check",new Dictionary<string,string>());
    }

    private static MessageRecord Mail(SavedRun run,string id) =>
        run.State.SocialHistory.Last(c=>c.Message?.Id==id).Message!;

    private static async Task GateAsync()
    {
        var book=Edition("gold-rush",Program.GoldRushEdition,(_,_)=>{});
        var gate=await Play(book,null,"open-gate","take-room","learn-the-gate","try-latch-yourself");
        var draft=await Play(book,gate,"back-to-back-steps","prepare-gate-text");
        var revised=Reload(await Play(book,draft,"change-gate-text"));
        var width=await Play(book,draft,"send-gate-text","wait 6 minutes");
        var permission=await Play(book,revised,"send-gate-text","wait 3 minutes","wait 3 minutes");
        Check.That(Mail(width,"gate-question").Intent=="width" && Mail(permission,"gate-question").Intent=="permission" &&
            Mail(width,"gate-reply").Text!=Mail(permission,"gate-reply").Text &&
            Negotiations.Known(permission.State,Viewer).Count==0 &&
            Negotiations.Known(permission.State,Gardener).Single().Status=="accepted",
            "The revised question changes the private reply without disclosing an unread undertaking.");
        var manual=await Play(book,revised,"send-gate-text","learn-the-gate","follow-graham-on-drive",
            "open-gate-text","consider-gate-text","send-gate-reply");
        Check.That(Mail(manual,"gate-reply").Text==Mail(permission,"gate-reply").Text &&
            manual.Moments[^1].Text.Contains(Mail(permission,"gate-reply").Text),
            "The authored sender and autonomous response select the same wording.");
        var read=await Play(book,Reload(permission),"open-gate-reply");
        var understood=await Play(book,read,"consider-gate-reply");
        Check.That(Negotiations.Known(read.State,Viewer).Count==0 &&
            Negotiations.Known(understood.State,Viewer).Single().Terms==Mail(permission,"gate-reply").Commitment?.Terms &&
            !understood.State.SocialHistory.Any(c=>c.Claim!=null && c.Key==Mail(permission,"gate-reply").Topic),
            "A reader learns the terms on understanding and cannot treat a future commitment as testimony.");
        var assigned=Reload(await Play(book,gate,"offer-gate"));
        var expired=await Play(book,assigned,"wait 24 hours");
        Check.That(Cooperation.Meets(expired.State,Viewer,new("barrow","gate","expired")) &&
            StoryEngine.Available(book.Book,expired.State).All(a=>a.Id is not ("hold-gate" or "withdraw-gate")) &&
            Cooperation.Meets(assigned.State,Viewer,new("barrow","gate","accepted")),
            "An old job cannot be silently resumed or withdrawn overnight.");
        var blocked=await Play(book,assigned,"gate-blocked","gate-renew");
        var refused=await Play(book,assigned,"gate-refuse","gate-renew");
        Check.That(Cooperation.Meets(blocked.State,Viewer,new("barrow","gate","accepted")) &&
            Cooperation.Meets(refused.State,Viewer,new("barrow","gate","declined")) &&
            SocialDynamics.Attitude(refused.State,Gardener,Viewer).Resentment >
            SocialDynamics.Attitude(blocked.State,Gardener,Viewer).Resentment,
            "Visible inability and refusal influence the next negotiation differently.");
    }

    private static async Task LetterAsync()
    {
        static JsonNode Node(object value)=>JsonSerializer.SerializeToNode(value,JsonSerializerOptions.Web)!;
        var book=Edition("the-last-beacon","1.2.1",(_,scenes)=>
        {
            var outgoing=scenes["under-counter"]["actions"]!.AsArray().Single(a=>a!["id"]!.ToString()=="return-ferry-note")!;
            outgoing["message"]!.AsObject().Remove("carrierId");
            outgoing["message"]!["replies"]=Node(new[] { new MessageReply("request","I will check now."),
                new MessageReply("instruction","Ask at the counter.") });
            var choices=scenes["counter"]["actions"]!.AsArray();
            foreach (var (id,text) in new[] { ("request","Could you check the ticket?"), ("instruction","Check the ticket.") })
                choices.Add(Node(new StoryAction { Id=id,Label="Change the message into " + (id=="request" ? "a request" : "an instruction"), Passage=text,
                    Message=new("ferry-note","revise",text) { Text=text } }));
            var inbox=scenes["under-counter"]["actions"]!.AsArray();
            inbox.Add(Node(new StoryAction { Id="act-on-request", Label="Check the request", Passage="I read the number.",
                MessageRequires=new("ferry-note","understood") { Intent="request" } }));
        });
        var draft=await Play(book,null,"give-time","start-ferry-note");
        foreach (var intent in new[]{"request","instruction"})
        {
            var read=await Play(book,draft,intent,"leave-ferry-note","follow-bea","wait 1 minute","open-ferry-note");
            var known=await Play(book,Reload(read),"read-ferry-note");
            bool Has(SavedRun run)=>StoryEngine.Available(book.Book,run.State).Any(a=>a.Id=="act-on-request");
            var reply=await Play(book,known,"return-ferry-note");
            Check.That(!Has(read) && !Correspondence.Visible(book.Book,book.Scene("under-counter"),read.State)
                    .Any(label=>label.Contains(intent,StringComparison.Ordinal)) &&
                Has(known)==(intent=="request") && Mail(known,"ferry-note").Intent==intent &&
                Mail(reply,"ferry-reply").Text==(intent=="request" ? "I will check now." : "Ask at the counter."),
                "A written request and an instruction diverge after understanding.");
        }
    }

    private static BookEdition Fixture(int format=20,bool witness=true,bool sees=true,SceneWorld? world=null)
    {
        static ScenePerson Person(string id,string name,bool watches=true)=>new()
            { Id=id, Name=name, CanConverse=true, HearsSpeech=true, ObservesActions=watches };
        static StoryAction Job(string id,string kind,string text,string? delegated=null)=>new()
            { Id=id, Label=text, Passage=text, Team=new("dock","check",kind,text) { DelegateId=delegated } };
        return new()
        {
            Id="dock",Title="Dock",Description="A crossing",Edition="1.0",Author="Writer",Cover="cover.png",
            FormatVersion=format, StartScene="desk", IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Facts=[
                new() { Id="finished",Label="The gate is latched.",Kind="event" },
                new() { Id="sailed",Label="The ferry left.",Kind="event",ReaderVisible=true,KnownTo=[Viewer,"ren"] }],
            Scenes=[
                new() { Id="desk",Title="Desk",Location="Dock",ViewpointName="Del",Passage="The gate is open.",
                    World=world, People=[Person("ren","Ren",sees),Person("sam","Sam")],
                    Actions=[
                        new() { Id="assign",Label="Record the task",Passage="I write down my part.",
                            Team=new("dock","check","offer","I write down my part.") { Task="Close the gate",
                                PartnerId="ren",FromAgreement=true,ResultFact="finished",UntilFact="sailed",ValidForMinutes=10 } },
                        Job("block","prevented","The latch is jammed."),
                        Job("forget","forgot","I admit I forgot."),
                        Job("refuse","refuse","I decline the job."),
                        Job("delegate","delegate","Sam agrees to cover the gate.","sam"),
                        Job("cancel","withdraw","I withdraw from the job."),
                        Job("jam","sabotage","I wedge the latch open."),
                        Job("claim","claim","I take the credit."),
                        new() { Id="close",Label="Close the gate",Passage="I close it.",Add=["finished"] },
                        new() { Id="latch",Label="Turn the catch",Passage="It clicks home.",Add=["finished"] },
                        new() { Id="departure",Label="Watch the ferry sail",Passage="The ferry left.",Add=["sailed"] },
                        new() { Id="to-ren",Label="Follow Ren",Passage="Ren looks over.",To="other" },
                        new() { Id="to-sam",Label="Follow Sam",Passage="Sam walks over.",To="crew" }
                    ] },
                new() { Id="other",Title="Quay",Location="Dock",ViewpointName="Ren",ViewpointId="ren",
                    Passage="The line is empty.",People=[Person(Viewer,"Del"),Person("sam","Sam")],
                    Actions=[Job("release","withdraw","I call off the job."),
                        new() { Id="back",Label="Return to Del",Passage="I turn back.",To="desk" }] },
                new() { Id="crew",Title="Boat",Location="Dock",ViewpointName="Sam",ViewpointId="sam",
                    Passage="The bridge is wet.",People=[Person("ren","Ren")],
                    Actions=[new() { Id="assist",Label="Secure the post",Passage="I set the catch.",
                            Team=new("dock","check","contribute","I set the catch."),Add=["finished"] },
                        new() { Id="return",Label="Walk back",Passage="The bell sounds.",To="desk" }] }
            ],
            EventRules=[new("finish",new("desk","to-ren"),Viewer,"desk","Check the gate.")
                { Delay=3, Add=["finished"], Witnesses=witness ? ["ren"] : [],
                    Discoveries=[new("desk","The catch drops.")] }]
        };
    }

    private static Reading Assign(BookEdition book)
    {
        var start=StoryEngine.Start(book);
        var word=CharacterDialogue.Speak(book,start,"ren","I promise to close the gate.",null).State;
        var other=StoryEngine.Apply(book,word,"to-ren");
        var accepted=CharacterDialogue.Speak(book,other,Viewer,"I accept.",null).State;
        return StoryEngine.Apply(book,StoryEngine.Apply(book,accepted,"back"),"assign");
    }

    private static bool Status(Reading reading,string actor,string outcome) =>
        Cooperation.Meets(reading,actor,new("dock","check",outcome));

    private static void Responsibility()
    {
        Check.Throws<BookValidationException>(()=>Fixture(19).Validate(),"Accountability roles require format 20.");
        var book=Fixture();
        var assigned=Assign(book);
        static SocialAttitude Opinion(Reading reading,string actor=Viewer)=>SocialDynamics.Attitude(reading,"ren",actor);
        var anotherMethod=StoryEngine.Apply(book,assigned,"latch");
        Check.That(Status(anotherMethod,"ren","completed") && Opinion(anotherMethod).Trust==1 &&
            Negotiations.Known(anotherMethod,"ren").Single().Status=="fulfilled",
            "The same tangible outcome through a different method earns credit once.");
        var unable=StoryEngine.Apply(book,assigned,"block");
        var forgot=StoryEngine.Apply(book,assigned,"forget");
        var refused=StoryEngine.Apply(book,assigned,"refuse");
        var falseClaim=StoryEngine.Apply(book,forgot,"claim");
        Check.That(Status(unable,"ren","prevented") && Opinion(unable).Trust==0 &&
            Opinion(forgot).Trust==-1 && Opinion(forgot).Resentment==1 &&
            Opinion(refused).Trust==-2 && Opinion(refused).Resentment==2 &&
            Status(falseClaim,"ren","disputed") && Opinion(falseClaim).Suspicion==2,
            "Observable prevention, admission, refusal and contradicted credit produce distinct judgments.");
        var transferred=StoryEngine.Apply(book,assigned,"delegate");
        var carriedOut=StoryEngine.Apply(book,StoryEngine.Apply(book,transferred,"to-sam"),"assist");
        Check.That(Status(transferred,Viewer,"delegated") && Status(carriedOut,"ren","completed") &&
            Opinion(carriedOut,"sam").Trust==1 && Opinion(carriedOut).Trust==0 &&
            Negotiations.Known(carriedOut,"ren").Any(p=>p.Debtor=="sam" && p.Status=="fulfilled"),
            "Delegation transfers the obligation and does not award the delegator the worker's credit.");
        var left=StoryEngine.Apply(book,assigned,"departure");
        Check.That(Status(left,"ren","expired") && Negotiations.Known(left,"ren").Single().Status=="expired" &&
            !StoryEngine.Available(book,left).Any(a=>a.Id=="refuse"),
            "An agreed purpose ends when its public condition ceases.");
        var observed=PhysicalItems.Wait(book,assigned,"wait 12 minutes")!.Value.State;
        var unseenBook=Fixture(witness:false);
        var unseen=PhysicalItems.Wait(unseenBook,Assign(unseenBook),"wait 12 minutes")!.Value.State;
        Check.That(Negotiations.Known(observed,"ren").Single().Status=="fulfilled" &&
            Negotiations.Known(unseen,Viewer).Single().Status=="fulfilled" &&
            Status(observed,"ren","completed") && Opinion(observed).Trust==1 && !Status(unseen,"ren","completed") &&
            Negotiations.Known(unseen,"ren").Single().Status!="fulfilled",
            "Events resolve at their actual minute without disclosing unseen success.");
    }

    private static void TeamReleases()
    {
        static Reading Restore(Reading state) =>
            JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        static bool Offered(BookEdition book,Reading state,string id) =>
            StoryEngine.Available(book,state).Any(a=>a.Id==id);
        var book=Fixture();
        book.EventRules.Clear();
        var assigned=Assign(book);
        var mistaken=assigned with { ExperienceHistory=[new(assigned.Revision,assigned.Minute,"desk","ren",
            Viewer,"identity","mistaken","The visitor") { SubjectId=Viewer }] };
        Check.That(!Offered(book,mistaken,"cancel") && !Offered(book,mistaken,"delegate") &&
            Offered(book,mistaken,"block") && Offered(book,assigned,"delegate"),
            "A partner who mistakes the worker for another person cannot negotiate this role.");

        foreach (var (observer,other) in new[] { ("sam",Viewer), ("ren",Viewer), ("ren","sam"), ("sam","ren") })
        {
            var change=new SocialChange(assigned.Revision,"desk","prior",observer,other,"reaction")
                { Minute=assigned.Minute,Attitude=new() { Resentment=3 } };
            var reluctant=assigned with { SocialHistory=[..assigned.SocialHistory,change] };
            Check.That(!Offered(book,reluctant,"delegate") && Offered(book,reluctant,"cancel"),
                "Both participants must be willing to take the handoff and can still end the job.");
        }
        var divided=Fixture(world:new() { Social=new() { Attention=[
            new("sam","The gate is open.") { SpeakerId="ren", Barrier="wall" }] } });
        var separate=Assign(divided);
        Check.That(!Offered(divided,separate,"delegate") && Offered(divided,separate,"cancel"),
            "A worker who can reach both people cannot make two separated parties agree.");

        var ren=StoryEngine.Apply(book,assigned,"to-ren");
        foreach (var released in new[] { StoryEngine.Apply(book,assigned,"cancel"), StoryEngine.Apply(book,ren,"release"),
            CharacterDialogue.Speak(book,ren,Viewer,"I release you.",null).State })
        {
            var restored=Restore(released);
            var worker=restored.SceneId=="desk" ? restored : StoryEngine.Apply(book,restored,"back");
            Check.That(Status(worker,Viewer,"withdrawn") && Status(worker,"ren","withdrawn") &&
                Negotiations.Known(worker,Viewer).Single().Status=="released" &&
                Negotiations.Known(worker,"ren").Single().Status=="released" &&
                worker.SocialHistory.Count(c=>c.Promise?.Status=="released")==1 &&
                !Offered(book,worker,"refuse") && !Offered(book,worker,"delegate"),
                "Withdrawal from either viewpoint and spoken release all end the role and promise once after reload.");
        }
        var handed=StoryEngine.Apply(book,StoryEngine.Apply(book,assigned,"delegate"),"to-ren");
        var dismissed=CharacterDialogue.Speak(book,handed,"sam","I release you.",null).State;
        Check.That(Status(dismissed,Viewer,"delegated") && Status(dismissed,"sam","withdrawn") &&
            Status(dismissed,"ren","withdrawn") && Negotiations.Known(dismissed,Viewer).Single().Status=="delegated",
            "Releasing a substitute leaves the original worker's handoff intact.");

        var privateBook=Fixture(sees:false);
        privateBook.EventRules.Clear();
        var start=Assign(privateBook);
        foreach (var (id,result) in new[] { ("latch","completed"), ("jam","sabotaged") })
        {
            var work=StoryEngine.Apply(privateBook,start,id);
            var partner=StoryEngine.Apply(privateBook,work,"to-ren");
            var ended=Restore(StoryEngine.Apply(privateBook,partner,"release"));
            Check.That(Status(ended,Viewer,result) && Status(ended,"ren","withdrawn") &&
                Negotiations.Known(ended,"ren").Single().Status=="released" &&
                (id!="latch" || Negotiations.Known(ended,Viewer).Single().Status=="fulfilled") &&
                SocialDynamics.Attitude(ended,"ren",Viewer)==new SocialAttitude(),
                "A partner calling off unseen work neither learns nor erases the worker's result.");
        }
    }
}
