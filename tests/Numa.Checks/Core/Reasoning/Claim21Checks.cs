using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class Claim21Checks
{
    private const string Viewer="protagonist", TimeQuestion="What time did the ferry actually leave?";
    private const string LogQuestion="Which parts of the harbour log are true?";

    internal static async Task RunAsync()
    {
        Arithmetic();
        Studio();
        await BeaconAsync();
        await WagesAsync();
        Console.WriteLine("Passed grounded calculations, separate assertions, corrections, omissions and clock variants.");
    }

    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Play(PublishedBook book,SavedRun? saved,params string[] steps)
    {
        var current=saved ?? PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var step in steps)
            current=await PreviewNavigation.AdvanceAsync(book,current,null,step,()=>null);
        return current;
    }

    private static BookEdition Fixture(CharacterRealityRules reality,int version=21) => new()
    {
        Id="calculation",Title="The crossing",Description="A ferry office.",Edition="1.0",Author="Writer",
        FormatVersion=version,Cover="cover.png",StartScene="room",IncidentalPolicy=new(),
        NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
        Scenes=[new()
        {
            Id="room",Title="Timetable",Location="The quay",ViewpointName="Tay",
            Passage="A clock hangs over the counter.",World=new() { Reality=reality },
            Actions=[new() { Id="stay",Label="Remain here",Passage="I wait." },
                new() { Id="use",Label="Check the timetable",Passage="I check the numbers." }]
        }]
    };

    private static void Arithmetic()
    {
        static Impression Seen(string key,string text) => new(key,Viewer,"clue",text);
        static Calculation Compute(string key,string operation,string a,string left,string b,string right) =>
            new(key,Viewer,operation,new(a,left),new(b,right),"The result is {value}.");
        var rules=new CharacterRealityRules
        {
            Impressions=[Seen("distance","The harbour is 3 kilometres away."),Seen("pace","Walking at 6 kilometres an hour."),
                Seen("start","The clock shows 07:55."),Seen("rate","The rate is $12.50 an hour."),
                Seen("cost","The ticket costs 125 cents."),Seen("boxes","Seven boxes."),Seen("missing","Three boxes removed."),
                Seen("conflicting","The boat sails at 07:55 or 08:15."),Seen("none","0 units."),
                Seen("night","The clock reads 23:50.") with { RetentionMinutes=1 }],
            Calculations=[
                Compute("travel","divide","distance","kilometres","pace","kilometres/hour"),
                Compute("arrival","add","start","clock","travel","minutes"),
                Compute("pay","multiply","rate","dollars/hour","travel","minutes"),
                Compute("left","subtract","pay","dollars","cost","cents"),
                Compute("stock","subtract","boxes","quantity","missing","quantity"),
                Compute("overnight","add","night","clock","travel","minutes")],
            Gates=[new("use",new("overnight","confirmed"))]
        };
        var book=Fixture(rules);
        var start=StoryEngine.Start(book);
        var scene=book.Scenes[0];
        var findings=CharacterReality.ReasoningFindings(scene,start,Viewer).ToDictionary(f=>f.Key);
        Check.That(findings["travel"] is { Value:30,Unit:"minutes" } &&
            findings["arrival"].Text.Contains("08:25") && findings["overnight"].Text.Contains("00:20 (+1d)") &&
            findings["pay"].Value==6.25m && findings["left"].Value==5m && findings["stock"].Value==4,
            "Compatible measures support travel time, wages, arithmetic, remaining stock and a midnight crossing.");
        Check.That(CharacterReality.ReasoningFindings(scene,start,"other").Count==0 &&
            CharacterReality.EvidenceKeys(scene,start,Viewer,"arrival").ToHashSet().SetEquals(["start","distance","pace"]),
            "Each result is proved by the observer's own distinct evidence.");
        var arrival=start.ExperienceHistory.Single(e=>e.Key=="arrival" && e.Kind=="calculation");
        Check.That(CharacterReality.Verifies(scene,start,arrival) &&
            !CharacterReality.Verifies(scene,start,arrival with { Number=99 }) &&
            !CharacterReality.Verifies(scene,start,arrival with { Detail="It is noon." }),
            "The auditor rejects both numeric and wording changes.");
        var later=PhysicalItems.Wait(book,start,"wait 1 minute")!.Value.State;
        Check.That(StoryEngine.Available(book,start).Any(a=>a.Id=="use") &&
            StoryEngine.Available(book,later).All(a=>a.Id!="use"),"A deadline needs current evidence.");
        Check.Throws<BookValidationException>(()=>Fixture(rules,20).Validate(),"Calculations require format 21.");
        void Reject(Calculation calc) => Check.Throws<BookValidationException>(()=>
            Fixture(rules with { Calculations=[calc], Gates=[] }).Validate(),"Reject invalid arithmetic "+calc.Key);
        Reject(Compute("mixed","add","rate","dollars/hour","distance","kilometres"));
        Reject(Compute("wrong-scale","add","distance","metres","cost","metres"));
        Reject(Compute("bad","divide","boxes","quantity","none","quantity"));
        Reject(Compute("unclear","add","conflicting","clock","missing","minutes"));
        Reject(Compute("invisible","add","unknown","clock","missing","minutes"));
    }

    private static void Studio()
    {
        const string text="The clock shows 08:12 and runs six minutes fast.";
        var source=new ImportedBook("Quay.pdf","quay",1,[new(1,"The quay",[new("pier",1,1,text)])],[]);
        var citation=new StudioEvidence("pier",text);
        var rules=new CharacterRealityRules
        {
            Impressions=[new("clock","jo","clue","The clock shows 08:12."),
                new("shift","jo","clue","Six minutes fast.") { ActionId="Check the clock" }],
            Calculations=[new("adjusted","jo","subtract",new("clock","clock"),new("shift","minutes"),
                "Corrected time {value}.")]
        };
        var scene=new AdaptedScene(1,1,"jo","Desk","Wharf",text,[],[],[citation],[],
            [new("Check the clock","I check the clock.","",null,null,"","") { Local=true,Minutes=1 },
             new("Leave","I leave.","",null,null,"","")])
            { World=new() { Reality=new(rules,"inferred",citation) } };
        var draft=new StudioDraft(new("A summer","Wharf",["Follow the timetable."],[],[citation]),
            [new("jo","Jo",[],"A traveller.","","",[citation])],[scene]);
        var temp=Directory.CreateTempSubdirectory("numa-compute-");
        try
        {
            var directory=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"quay","1.0","The quay","Writer",draft,source,["jo"]);
            var package=StoryPackage.Load(directory);
            var start=package.StartReading("as-jo");
            var action=StoryEngine.Available(package.Book,start).Single(a=>a.Label=="Check the clock");
            var next=StoryEngine.Apply(package.Book,start,action.Id);
            Check.That(package.Book.FormatVersion==21 && next.ExperienceHistory.Any(e=>e.Number==486),
                "Studio compiles a cited calculation and binds its action to the correct format.");
        }
        finally { temp.Delete(true); }
    }

    private static PublishedBook Edition(string path,string scene,Action<JsonObject> revise)
    {
        static JsonObject Read(string file) => JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
        var data=Read(Path.Combine(path,"book.json"));
        // Add calculation support to older fixtures without downgrading an
        // installed edition and losing its newer reachability rules.
        data["formatVersion"]=Math.Max(21, data["formatVersion"]?.GetValue<int>() ?? 1);
        var modules=Directory.GetFiles(Path.Combine(path,"world"),"*.json")
            .Select(f=>(Name:Path.GetFileName(f),Doc:Read(f))).ToArray();
        revise(modules.Select(m=>m.Doc).Prepend(data).SelectMany(m=>m["scenes"]?.AsArray() ?? [])
            .Single(s=>s!["id"]!.ToString()==scene)!.AsObject());
        var package=StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),File.ReadAllBytes(Path.Combine(path,"world.json")),
            modules.Select(m=>(m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Doc))).ToArray());
        return new(package.Book,package.Guide,"check",new Dictionary<string,string>());
    }

    private static async Task WagesAsync()
    {
        const string max="cast-9baf3a40312f", query="How much for three days?";
        var book=Edition(Program.LatestBookPath("gold-rush"),"role."+max+".1",site=>
        {
            // The chapter supplies the rate. Only the test choice supplies a paid duration.
            site["actions"]!.AsArray().Add(JsonSerializer.SerializeToNode(new StoryAction
            {
                Id="count-paid-days",Label="Count the paid days",Passage="Max counted three paid days."
            },JsonSerializerOptions.Web));
            var model=new CharacterRealityRules
            {
                Impressions=[new("pay",max,"clue","Fifty dollars a day."),new("paid",max,"clue","Three paid days.")
                    { ActionId="count-paid-days" }],
                Calculations=[new("total",max,"multiply",new("pay","dollars/day"),new("paid","days"),"Three days amount to ${value}.")
                    { Queries=[query] }]
            };
            site["world"] ??=new JsonObject();
            site["world"]!["reality"]=JsonSerializer.SerializeToNode(model,JsonSerializerOptions.Web);
        });
        Check.That(book.Scene("role.source-narrator.1").Passage.Contains("fifty dollars a day"),
            "The daily rate comes from the first chapter of Gold Rush.");
        var opening=PreviewNavigation.Open(book,book.StartReading("as-"+max));
        var unknown=await Play(book,opening,query);
        var amount=await Play(book,opening,"count-paid-days",query);
        Check.That(amount.Moments[^1].Text.Contains("$150.00") && unknown.Moments[^1].Text.Contains("not enough") &&
            opening.State.ExperienceHistory.All(e=>e.Kind!="calculation"),"A rate becomes a total only after the paid duration is known.");
    }

    private static async Task BeaconAsync()
    {
        var root=Program.LatestBookPath("the-last-beacon");
        PublishedBook Ferry(bool oneMinute) => Edition(root,"counter",scene=>
        {
            var proposal=Path.Combine(Path.GetDirectoryName(root)!,"adaptations",Path.GetFileName(root)+"-format20.json");
            var additions=JsonNode.Parse(File.ReadAllBytes(proposal))!;
            foreach (var extra in additions["choices"]!.AsArray())
                if (extra!["scene"]!.ToString()=="counter" && extra["action"]!["id"]!.ToString() is "read-fare-time"
                    or "check-fare-rule" or "check-clock" or "read-quay-entry" or "check-landing-print" or "check-camera-clock")
                    scene["actions"]!.AsArray().Add(extra["action"]!.DeepClone());
            var evidence=additions["reasoning"]![0]!.AsObject();
            var cues=evidence["impressions"]!.Deserialize<Impression[]>(JsonSerializerOptions.Web)!;
            if (oneMinute)
                for (int i=0;i<cues.Length;i++)
                    if (cues[i].Key=="check-clock") cues[i]=cues[i] with { Text="The till clock runs one minute fast." };
            scene["actions"]!.AsArray().Add(JsonSerializer.SerializeToNode(new StoryAction
                { Id="summary",Label="Read the summary",Passage="A short account." },JsonSerializerOptions.Web));
            const string line="The ferry left at {value}.";
            scene["actions"]!.AsArray().Add(JsonSerializer.SerializeToNode(new StoryAction
            {
                Id="send-calculation",Label="Send the adjusted time",Passage="I write the time. "+line,Minutes=1,
                Message=new("adjustment","send","I write the time.") { FindingKey="departure",RecipientId="bea-vale",
                    Channel="letter", Intent="information", Topic="the sailing",Text=line }
            },JsonSerializerOptions.Web));
            var model=new CharacterRealityRules
            {
                Impressions=[..cues,new("short",Viewer,"clue","By 8.10 the ferry had cast off.") { ActionId="summary" }],
                Deductions=evidence["deductions"]!.Deserialize<Deduction[]>(JsonSerializerOptions.Web)!,
                Calculations=[new("departure",Viewer,"subtract",new("read-fare-time","clock"),new("check-clock","minutes"),
                    "The ferry departed at {value}.") { Requires=["check-fare-rule"],Queries=[TimeQuestion] }],
                Claims=[new("log",Viewer,"read-quay-entry",[
                    new("sailed","the ferry had cast off") { Calculation="departure",Comparison="by" },
                    new("empty","the landing was empty") { ContradictedBy=["camera-time"],OmittedBy="short" }])
                    { Queries=[LogQuestion] }]
            };
            scene["world"] ??=new JsonObject();
            scene["world"]!["reality"]=JsonSerializer.SerializeToNode(model,JsonSerializerOptions.Web);
        });
        var book=Ferry(false);
        var counter=await Play(book,null,"give-time","ask-about-tin","read-fare-time","check-fare-rule","read-quay-entry");
        var unknown=await Play(book,counter,TimeQuestion);
        var checkedTime=Reload(await Play(book,counter,"check-clock"));
        var actual=await Play(book,checkedTime,TimeQuestion);
        var sent=await Play(book,checkedTime,"Send the adjusted time");
        Check.That(!StoryEngine.Available(book.Book,counter.State).Any(a=>a.Id=="send-calculation") &&
            sent.Moments[^1].Text.Contains("The ferry left at 08:06.") &&
            sent.State.SocialHistory.Last(h=>h.Message!=null).Message!.Text=="The ferry left at 08:06.",
            "The personal calculation is sendable only once the speaker has the evidence. The words are fixed at transmission.");
        Check.That(!unknown.Moments[^1].Text.Contains("08:06") && checkedTime.Moments[^1].Text.Contains("08:06") &&
            counter.Moments[^1].Text.Contains("By 8.10 the ferry had cast off and the landing was empty.") &&
            PassageSafety.Check(book.Book,book.Scene("counter"),counter.State,"The ferry departed at 08:06.")==PassageIssue.Disclosure &&
            actual.Moments[^1].Text.Contains("08:06") && actual.State.Minute==checkedTime.State.Minute,
            "No result before the offset was known. The corrected time is available at once and remains queryable after reload.");
        var checkedPhoto=await Play(book,checkedTime,"check-landing-print","check-camera-clock",LogQuestion);
        var result=checkedPhoto.Moments[^1].Text;
        Check.That(result.Contains("Supported · the ferry had cast off") &&
            result.Contains("Contradicted · the landing was empty") &&
            checkedPhoto.State.ExperienceHistory.Last(e=>e.Key=="log").State=="mixed" &&
            CharacterReality.EvidenceKeys(book.Scene("counter"),checkedPhoto.State,Viewer,"empty")
                .ToHashSet().SetEquals(["read-quay-entry","check-landing-print","check-camera-clock"]),
            "A correct departure claim coexists with a disputed landing entry, linked only to the photographic evidence.");
        var summary=await Play(book,checkedPhoto,"Read the summary",LogQuestion);
        Check.That(summary.Moments[^1].Text.Contains("omitted in the retelling") &&
            summary.State.ExperienceHistory.Last(e=>e.Key=="log").State=="selective",
            "A witnessed omission is attributed without rewriting the original clause.");
        var other=await Play(Ferry(true),null,"give-time","ask-about-tin","read-fare-time","check-fare-rule","check-clock","read-quay-entry",
            "Send the adjusted time");
        Check.That(other.State.ExperienceHistory.Any(e=>e.Number==491 && e.Detail!.Contains("08:11")) &&
            other.State.SocialHistory.Last(h=>h.Message!=null).Message!.Text=="The ferry left at 08:11." &&
            other.State.ExperienceHistory.Last(e=>e.Key=="sailed").State=="contradicted",
            "Changing a measured offset to one minute reverses the check against the same deadline.");
    }
}
