using System.Text.Json;
using System.Text.Json.Nodes;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class Cross22Checks
{
    private const string Viewer="protagonist", Question="When did the ferry actually leave?";
    private const string Max="cast-9baf3a40312f", MaxOpening="role."+Max+".1";

    internal static async Task RunAsync()
    {
        await Ferry();
        await Wages();
        await Sources();
        Console.WriteLine("Passed linked chapter evidence, revised calculations, original sources and independent proofs.");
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

    // Keep the installed edition intact and exercise the real package loader.
    private static PublishedBook Edition(string id,Dictionary<string,CharacterRealityRules> rules,int? version=null)
    {
        var path=Program.LatestBookPath(id);
        var data=JsonNode.Parse(File.ReadAllBytes(Path.Combine(path,"book.json")))!.AsObject();
        // Adding a calculation must not downgrade an installed edition's other features.
        // The negative compatibility check below explicitly requests the older format.
        data["formatVersion"] = version ?? Math.Max(22, data["formatVersion"]?.GetValue<int>() ?? 1);
        foreach (var (scene,model) in rules)
        {
            var site=data["scenes"]!.AsArray().Single(s=>s!["id"]!.ToString()==scene)!;
            site["world"] ??=new JsonObject();
            site["world"]!["reality"]=JsonSerializer.SerializeToNode(model,JsonSerializerOptions.Web);
            if (scene==MaxOpening)
                site["actions"]!.AsArray().Add(JsonSerializer.SerializeToNode(new StoryAction
                {
                    Id="read-rate",Label="Check the daily rate",Passage="Eleanor had written fifty dollars a day beside Max's name."
                },JsonSerializerOptions.Web));
            if (scene=="landing")
                site["actions"]!.AsArray().Add(JsonSerializer.SerializeToNode(new StoryAction
                {
                    Id="check-erratum",Label="Read the correction",Passage="I unfold the correction slip.",
                    Minutes=1
                },JsonSerializerOptions.Web));
        }
        var package=StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(data),File.ReadAllBytes(Path.Combine(path,"world.json")),
            Directory.GetFiles(Path.Combine(path,"world"),"*.json").Select(f=>(Path.GetFileName(f),File.ReadAllBytes(f))).ToArray());
        return new(package.Book,package.Guide,"check",new Dictionary<string,string>());
    }

    private static async Task Ferry()
    {
        var stamp=new Impression("stamp",Viewer,"clue","The ticket shows 08:12.") { OriginId="till",OriginLabel="the ticket" };
        var offset=new Impression("offset",Viewer,"clue","The clock runs six minutes fast.") { ActionId="ask-about-tin" };
        var ticket=new CharacterRealityRules { Impressions=[stamp] };
        var counter=new CharacterRealityRules
        {
            Impressions=[stamp with { CarryFrom="ticket-window" },offset,
                new("log",Viewer,"clue","By 08:10 the boat had sailed and the landing was empty.")],
            Deductions=[new("clock",Viewer,["stamp","offset"],"Is the till fast?","The original adjustment is six minutes.")],
            Calculations=[new("departure",Viewer,"subtract",new("stamp","clock"),new("offset","minutes"),
                "The crossing began at {value}.") { Queries=[Question] }],
            Claims=[new("record",Viewer,"log",[new("gone","the boat had sailed") { Calculation="departure",Comparison="by" },
                new("empty","the landing was empty")])]
        };
        var landing=new CharacterRealityRules
        {
            Impressions=[new("erratum",Viewer,"clue","The clock was one minute fast.") {
                ActionId="check-erratum",SupersedesKey="offset",RetentionMinutes=2 }]
        };
        PublishedBook Load(CharacterRealityRules desk,int? version=null) => Edition("the-last-beacon",
            new() { ["ticket-window"]=ticket,["counter"]=desk,["landing"]=landing },version);
        Check.Throws<BookValidationException>(()=>Load(counter,21),"Evidence references require format 22.");
        Check.Throws<BookValidationException>(()=>Load(counter with
            { Impressions=[counter.Impressions[0] with { Text="Another fare at 07:12." },offset,counter.Impressions[2]] }),
            "A reference cannot replace its original wording.");
        var book=Load(counter);
        var initial=await Play(book,null,"give-time");
        Check.That(initial.State.ExperienceHistory.Count(e=>e.Key=="stamp")==1 &&
            (await Play(book,initial,Question)).Moments[^1].Text.Contains("not enough"),"A carried clue never supplies the missing operand.");
        var read=await Play(book,Reload(initial),"ask-about-tin","go-to-landing",Question);
        Check.That(read.Moments[^1].Text.Contains("08:06") && read.State.ExperienceHistory.Last(e=>e.Key=="gone").State=="supported",
            "Two encounters combine, and a later location can recall the result.");
        var revised=await Play(book,Reload(read),"check-erratum");
        var scene=book.Scene("counter");
        Check.That(revised.State.ExperienceHistory.Last(e=>e.Key=="departure").Number==491 &&
            revised.State.ExperienceHistory.Last(e=>e.Key=="gone").State=="contradicted" &&
            revised.State.ExperienceHistory.Last(e=>e.Key=="clock").State=="tentative" &&
            CharacterReality.EvidenceKeys(scene,revised.State,Viewer,"departure").ToHashSet().SetEquals(["stamp","erratum"]) &&
            (await Play(book,Reload(revised),Question)).Moments[^1].Text.Contains("08:11"),
            "A correction elsewhere revises the calculation, clause and deduction without returning.");
        Check.That(!CharacterReality.Supported(scene,revised.State,"bea-vale","clock") &&
            (await Play(book,read,Question)).Moments[^1].Text.Contains("08:06") &&
            (await Play(book,revised,"wait 2 minutes",Question)).Moments[^1].Text.Contains("not enough"),
            "The original fork and other actors are isolated. Expiry never restores an obsolete value.");
    }

    private static async Task Wages()
    {
        const string second="role."+Max+".2", third="role."+Max+".3";
        var rate=new Impression("rate-per-day",Max,"clue","Fifty dollars a day.") { ActionId="read-rate" };
        var days=new Impression("paid-days",Max,"clue","Three paid days.");
        const string query="What did the three days earn?";
        var book=Edition("gold-rush",new()
        {
            [MaxOpening]=new() { Impressions=[rate] },
            [second]=new() { Impressions=[days] },
            [third]=new()
            {
                Impressions=[rate with { CarryFrom=MaxOpening,ActionId=null },days with { CarryFrom=second }],
                Calculations=[new("earnings",Max,"multiply",new("rate-per-day","dollars/day"),new("paid-days","days"),
                    "The total for three days was ${value}.") { Queries=[query] }]
            }
        });
        Task<SavedRun> Continue(SavedRun saved) =>
            PreviewNavigation.AdvanceAsync(book,saved,saved.State.SceneId+".choice.1",null,()=>null);
        var opening=PreviewNavigation.Open(book,book.StartReading("as-"+Max));
        var skipped=await Play(book,await Continue(await Continue(opening)),query);
        var work=await Continue(await Play(book,opening,"read-rate"));
        var amount=await Play(book,await Continue(Reload(work)),query);
        Check.That(work.State.SceneId==second && amount.State.SceneId==third &&
            book.Scene(third).Chapter>book.Scene(second).Chapter && book.Scene(second).Chapter>book.Scene(MaxOpening).Chapter &&
            amount.Moments[^1].Text.Contains("$150.00") && skipped.Moments[^1].Text.Contains("not enough") &&
            amount.State.ExperienceHistory.Count(e=>e.Key=="rate-per-day")==1,
            "Max can combine two earlier observations in chapter three only if he checked the rate in chapter one.");
    }

    private static async Task Sources()
    {
        Impression Note(string key,string text,string root,string label) => new(key,Viewer,"clue",text)
            { OriginId=root,OriginLabel=label };
        var copies=new CharacterRealityRules
        {
            Impressions=[Note("copy","The landing was empty.","ledger","the harbour log") with { OriginKey="signature" },
                Note("wire","Nobody stood on the landing.","ledger","the harbour log") with { OriginKey="signature" },
                Note("cutting","The quay was clear.","ledger","the harbour log") with { OriginKey="signature" },
                new("signature",Viewer,"clue","All three carry the same entry number.") { ActionId="ask-about-tin" }],
            Deductions=[new("absence",Viewer,["copy","wire","cutting"],"It might have been empty.","Separate witnesses agree.")]
        };
        var book=Edition("the-last-beacon",new() { ["counter"]=copies });
        var arrived=await Play(book,null,"give-time","Who originally reported the landing was empty?");
        var checkedSource=await Play(book,Reload(arrived),"ask-about-tin","Who originally reported the landing was empty?");
        Check.That(arrived.Moments[^1].Text.Contains("do not know") &&
            checkedSource.Moments[^1].Text.Contains("the harbour log") &&
            checkedSource.State.ExperienceHistory.Last(e=>e.Key=="absence").State=="tentative" &&
            (await Play(book,checkedSource,"Are these independent sources?")).Moments[^1].Text.Contains("one source"),
            "A signature can reveal the original source. Three paraphrases still count once.");
        var accounts=copies with
        {
            Impressions=[Note("copy","The landing was empty.","clerk","the clerk"),
                Note("wire","The landing was empty.","porter","the porter")],
            Deductions=[copies.Deductions[0] with { Clues=["copy","wire"] }]
        };
        var pair=Edition("the-last-beacon",new() { ["counter"]=accounts });
        var evidence=await Play(pair,null,"give-time","Who originally saw it?");
        Check.That(evidence.Moments[^1].Text.Contains("the clerk") && evidence.Moments[^1].Text.Contains("the porter") &&
            CharacterReality.Supported(pair.Scene("counter"),evidence.State,Viewer,"absence") &&
            CharacterReality.EvidenceKeys(pair.Scene("counter"),evidence.State,Viewer,"absence").Count==2,
            "Distinct witnesses can independently use exactly the same words.");

        const string sender="bea-vale";
        var reports=new CharacterRealityRules
        {
            Impressions=[Note("ledger","A lone entry in the ledger.","ledger","the log") with
                { ObserverId=sender,Shareable=true },
                Note("summary","A carbon copy of the entry.","ledger","the log") with
                { ObserverId=sender,Shareable=true },
                Note("print","A separate passenger list.","record","the register") with
                { ObserverId=sender,Shareable=true }],
            Reports=[new("ledger",sender,Viewer,0,"The log lists one passenger.") { AboutId=sender,Reputation=1 },
                new("summary",sender,Viewer,0,"The log has only one name.") { AboutId=sender,Reputation=1 },
                new("print",sender,Viewer,0,"The register records a single traveller.")],
            Deductions=[new("copies",Viewer,["ledger","summary"],"Could it be a copy?","Two sources corroborate the log."),
                new("separate",Viewer,["ledger","print"],"I should compare the accounts.","The two sources agree.")]
        };
        var forwarded=Edition("the-last-beacon",new() { ["counter"]=reports });
        var heard=await Play(forwarded,null,"give-time","ask-about-tin","Who originally reported one passenger?");
        Check.That(heard.Moments[^1].Text.Contains("Bea") && heard.Moments[^1].Text.Contains("the log") &&
            !CharacterReality.Supported(forwarded.Scene("counter"),heard.State,Viewer,"copies") &&
            CharacterReality.Supported(forwarded.Scene("counter"),heard.State,Viewer,"separate") &&
            heard.State.SocialHistory.Count(s=>s.Response=="reputation" && s.ActorId==Viewer)==1,
            "The speaker and credited document remain distinct. Repeating the same document never compounds reputation.");
    }
}
