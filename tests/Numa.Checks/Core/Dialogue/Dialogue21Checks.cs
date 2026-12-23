using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class Dialogue21Checks
{
    internal static async Task RunAsync()
    {
        await Discuss();
        if (Program.IncludeGateChecks()) await Gate();
        await Corrections();
        Console.WriteLine("Passed evidence explanations, private disclosure, delayed corrections, forwarded reports and prior decisions.");
    }

    private const string Viewer="protagonist", Clerk="clerk", Porter="porter", Topic="the sailing",
        First="The ferry left at 08:12.", Correct="The ferry left at 08:06.";

    internal static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    internal static async Task<SavedRun> Play(PublishedBook book,SavedRun prior,params string[] steps)
    {
        var current = prior;
        foreach (var step in steps)
        {
            var choice=current.Moments[^1].Menu?.Any(c=>c.Id==step)==true;
            var text=choice ? null : StoryEngine.Available(book.Book,current.State)
                .FirstOrDefault(a=>a.Id==step)?.Label ?? step;
            current=await PreviewNavigation.AdvanceAsync(book,current,choice ? step : null,text,()=>null);
        }
        return current;
    }

    internal static PublishedBook Edition(string id,string version,Action<Dictionary<string,JsonObject>> edit,int format=21)
    {
        var path = Program.TestEditionPath(Program.FindBooks(), id, version);
        static JsonObject Read(string file) => JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
        var data=Read(Path.Combine(path,"book.json"));
        data["formatVersion"]=format;
        var modules=Directory.GetFiles(Path.Combine(path,"world"), "*.json")
            .Select(file=>(Name:Path.GetFileName(file),Data:Read(file))).ToList();
        var scenes=modules.Select(m=>m.Data).Append(data).SelectMany(m=>m["scenes"]?.AsArray() ?? [])
            .ToDictionary(s=>s!["id"]!.ToString(),s=>s!.AsObject());
        edit(scenes);
        var package=StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),File.ReadAllBytes(Path.Combine(path,"world.json")),
            modules.Select(m=>(m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Data))).ToArray());
        return new(package.Book,package.Guide,"check",new Dictionary<string,string>());
    }
    internal static JsonNode Node(object value)=>JsonSerializer.SerializeToNode(value,JsonSerializerOptions.Web)!;

    private static async Task Discuss()
    {
        var beacon=Edition("the-last-beacon","1.2.1",scenes=>
        {
            var counter=scenes["counter"];
            var bea=counter["people"]![0]!;
            bea["name"]="Bea";
            bea["canConverse"]=true;
            bea["hearsSpeech"]=true;
            var proposal=JsonNode.Parse(File.ReadAllBytes(Path.Combine(Program.FindBooks(),"the-last-beacon",
                "adaptations","1.2.1-format20.json")))!;
            var reasoning=proposal["reasoning"]![0]!;
            var graph=new JsonObject { ["impressions"]=reasoning["impressions"]!.DeepClone(),
                ["deductions"]=reasoning["deductions"]!.DeepClone() };
            var target=graph["deductions"]!.AsArray().Single(d=>d!["key"]!.ToString()=="quay-conflict")!;
            target["discussion"]=Node(new DeductionDiscussion("the harbour log","bea-vale",
                "How do you explain the discrepancy?","The clerk made that entry before the crossing."));
            var triggers=graph["impressions"]!.AsArray().Select(c=>c!["actionId"]!.ToString()).ToHashSet();
            foreach (var item in proposal["choices"]!.AsArray())
                if (triggers.Contains(item!["action"]!["id"]!.ToString()))
                    counter["actions"]!.AsArray().Add(item["action"]!.DeepClone());
            counter["world"]=new JsonObject { ["reality"]=graph };
        });
        var start=PreviewNavigation.Open(beacon,beacon.StartReading(null));
        const string ask="Ask Bea to explain the discrepancy.", show="Show Bea the evidence.";
        bool Offered(SavedRun s,string label) => StoryEngine.ResolveCustom(beacon.Book,s.State,label)!=null;
        var first=await Play(beacon,start,"give-time","ask-about-tin","read-fare-time","check-fare-rule");
        Check.That(!Offered(first,ask),"No challenge before observing the log.");
        var proof=Reload(await Play(beacon,first,"read-quay-entry"));
        Check.That(Offered(proof,"Ask Bea about the discrepancy in the log."),"Short references select the single active log.");
        var response=await Play(beacon,proof,ask);
        var spoken=await Play(beacon,proof,"Ask Bea, How do you explain the discrepancy?");
        Check.That(spoken.Moments[^1].Text.Contains("made that entry") &&
            spoken.State.CharacterMemories.Count(m=>m.Revision==spoken.State.Revision && m.CharacterId=="bea-vale" &&
                m.Item.Contains("discrepancy"))==1,"The same spoken question receives the grounded answer exactly once.");
        Check.That(response.Moments[^1].Text.Contains("made that entry") &&
            response.State.CharacterMemories.Any(m=>m.CharacterId=="bea-vale" && m.Item.Contains("discrepancy")) &&
            response.State.CharacterMemories.All(m=>m.CharacterId!="bea-vale" || !m.Item.Contains("8.12")),
            "An addressed question obtains the response without silently sharing the proof.");
        var privateNote=await Play(beacon,proof,"Withhold the evidence.");
        Check.That(!Offered(privateNote,show) && Offered(await Play(beacon,privateNote,"Reconsider the conclusion."),show),
            "Keeping a deduction private suppresses the disclosure until reconsidered.");
        var correction=Reload(await Play(beacon,proof,"check-clock"));
        var history=await Play(beacon,correction,"Why did I doubt the harbour log?");
        Check.That(!Offered(correction,ask) && history.Moments[^1].Text.Contains("8.12") &&
            history.Moments[^1].Text.Contains("six minutes") && !history.Moments[^1].Text.Contains("camera") &&
            history.State.Minute==correction.State.Minute,"Explain the earlier source and later reversal without hindsight.");
        var alternative=Reload(await Play(beacon,history,"check-landing-print","check-camera-clock"));
        var basis=await Play(beacon,alternative,"Which evidence supports that conclusion?");
        var shown=await Play(beacon,alternative,show);
        Check.That(Offered(alternative,ask) && basis.Moments[^1].Text.Contains("camera") &&
            !basis.Moments[^1].Text.Contains("8.12") &&
            shown.State.CharacterMemories.Any(m=>m.CharacterId=="bea-vale" && m.Item.Contains("camera") &&
                !m.Item.Contains("8.12")) && !alternative.State.CharacterMemories.Any(m=>m.CharacterId=="bea-vale" &&
                m.Item.Contains("camera")),"Only the surviving independent evidence reaches the chosen recipient.");
    }

    private static async Task Gate()
    {
        var gold=Edition("gold-rush",Program.GoldRushEdition,scenes=>
        {
            var gate=scenes["gate-lesson"];
            var sentences=gate["passage"]!.ToString().Split(". ");
            var rule=new CharacterRealityRules
            {
                Impressions=[new("rail",Viewer,"clue",sentences[0]) { Sense="sight" },
                    new("mark",Viewer,"clue",sentences[1]) { Sense="sight", ActionId="try-latch-yourself" }],
                Deductions=[new("wear",Viewer,["rail","mark"],"The gate needs checking.","The rail is rubbing.")
                    { Discussion=new("the gate","graham-pike","Where does it stick?","At the post.") }]
            };
            gate["world"]!["reality"]=Node(rule);
        });
        var run=await Play(gold,PreviewNavigation.Open(gold,gold.StartReading(null)),
            "open-gate","take-room","learn-the-gate","try-latch-yourself");
        var evidence=await Play(gold,Reload(run),"Which evidence supports that conclusion?");
        Check.That(evidence.Moments[^1].Text.Contains("pale curve") &&
            evidence.State.Minute==run.State.Minute,"The gate observation supports private review without spending story time.");
    }

    private static BookEdition Relay()
    {
        static StoryAction Send(string id,string body,string? corrects=null)=>new()
        {
            Id=id,Label="Send "+id,Passage=body,Message=new(id,"send",body)
            { Topic=Topic,Text=body,RecipientId=Clerk,Channel="text",Corrects=corrects }
        };
        static StoryAction Read(string id,bool understand=false)=>new()
        {
            Id=(understand ? "read-" : "open-")+id, Label=(understand ? "Read " : "Open ")+id,
            Passage="I check the line.",Message=new(id,understand ? "understand" : "read","I check the line.")
        };
        static StoryAction Forward(string id,string source,int delay)=>new()
        {
            Id=id,Label="Pass along "+id,Passage="I forward it.",
            Message=new(id,"forward","I forward it.") { RecipientId=Porter,Channel="text",SourceId=source,Delay=delay }
        };
        static StoryAction Move(string id,string to)=>new() { Id=id,Label="Follow "+to,Passage="I turn back.",To=to };
        return new()
        {
            Id="timetable",Edition="1.0",FormatVersion=21,Title="The crossing",Description=First,
            Author="Writer",Cover="cover.png",StartScene="ticket",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Scenes=[
                new() { Id="ticket",Title="Ticket",Location="Landing",ViewpointName="Tay",
                    Passage="I check my watch.",Actions=[Send("first",First),Send("update",Correct,"first"),Move("to-desk","desk")] },
                new() { Id="desk",Title="Desk",Location="Landing",ViewpointId=Clerk,ViewpointName="Ren",
                    Passage="I look down.",People=[new() { Id=Porter, Name="Pat", CanConverse=true,SubjectName="Ren" }],
                    Actions=[Read("first"),Read("first",true),Read("update"),Read("update",true),
                        Forward("relay","first",6),Forward("amend","update",0),Move("to-quay","quay")] },
                new() { Id="quay",Title="Quay",Location="Landing",ViewpointId=Porter,ViewpointName="Pat",
                    Passage="I lift the phone.", Actions=[Read("relay"),Read("relay",true),Read("amend"),Read("amend",true),
                        new() { Id="act-first",Label="Rely on the original",Passage="I mark the form.",
                            BeliefRequires=new(Porter,Topic,First) },
                        new() { Id="act-correct",Label="Use the correction",Passage="I mark the change.",
                            BeliefRequires=new(Porter,Topic,Correct) },
                        Move("return-desk","desk")] }
            ]
        };
    }

    private static async Task Corrections()
    {
        var model=Relay();
        var book=new PublishedBook(model,new WorldGuide(),"check",new Dictionary<string,string>());
        var opening=PreviewNavigation.Open(book,StoryEngine.Start(model));
        var delayed=await Play(book,opening,"first","update","to-desk","open-first","read-first","relay");
        var asked=await Play(book,delayed,"open-update");
        Check.That(KnowledgeHistory.Preferred(asked.State,Clerk,Topic)?.Item==First &&
            KnowledgeHistory.Preferred(asked.State,Porter,Topic)==null,"Opening a correction does not change any belief.");
        var seen=Reload(await Play(book,asked,"read-update"));
        var correction=KnowledgeHistory.Preferred(seen.State,Clerk,Topic)!;
        Check.That(correction.Item==Correct && CorrectionHistory.RecipientsToUpdate(seen.State,Clerk,correction).SequenceEqual([Porter]) &&
            KnowledgeHistory.Preferred(seen.State,Porter,Topic)==null,
            "The intermediary can notify a previous recipient without learning whether they read it.");
        var forward=Reload(await Play(book,seen,"amend","to-quay"));
        var latest=await Play(book,forward,"open-amend","read-amend","wait 6 minutes","open-relay","read-relay");
        var old=await Play(book,forward,"wait 6 minutes","open-relay","read-relay","act-first","open-amend");
        var changed=Reload(await Play(book,old,"read-amend"));
        static string? Known(SavedRun s) => KnowledgeHistory.Preferred(s.State,Porter,Topic)?.Item;
        Check.That(Known(old)==First && Known(changed)==Correct && Known(latest)==Correct &&
            StoryEngine.Available(model,latest.State).All(a=>a.Id!="act-first") &&
            EvidenceLineage.IndependentSources(latest.State,Porter,Topic,First)==0 &&
            CorrectionHistory.Impacts(changed.State,Porter).Single().ActionId=="act-first" &&
            CorrectionHistory.Impacts(old.State,Porter).Count==0 && CorrectionHistory.Impacts(changed.State,Clerk).Count==0 &&
            SocialDynamics.Attitude(latest.State,Porter,Clerk).Suspicion==0,
            "A delayed original cannot overrule the correction or cause double blame. Completed actions persist on their own fork.");
        var spoken=await Play(book,seen,"Pass the correction to Pat");
        Check.That(Known(spoken)==Correct && Known(seen)==null,"Explicit speech can pass on a correction too.");
        var expired=latest.State with { CharacterMemories=latest.State.CharacterMemories.Select(m=>
            m.CharacterId==Porter && m.Item==Correct ? m with { ValidUntil=latest.State.Minute } : m).ToList() };
        Check.That(KnowledgeHistory.Preferred(expired,Porter,Topic)==null &&
            StoryEngine.Available(model,expired).All(a=>a.Id is not ("act-first" or "act-correct")),
            "An expired correction cannot bring an earlier version back to life.");
        Check.That(CharacterRecall.For(book.Scene("quay"),latest.State,Topic).All(line=>!line.Contains("08:12")) &&
            CharacterRecall.For(book.Scene("quay"),changed.State,Topic,beforeRevision:changed.State.Revision)
                .Any(line=>line.Contains("08:12")),
            "A query about the earlier journal uses the evidence then available, including the superseded claim.");
    }
}
