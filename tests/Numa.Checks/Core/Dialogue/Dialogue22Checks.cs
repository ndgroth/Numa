using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;
using System.Text.Json.Nodes;
using static Numa.Checks.Dialogue21Checks;

namespace Numa.Checks;

internal static class Dialogue22Checks
{
    private const string Viewer="protagonist", Listener="bea-vale", Sailing="the sailing", Landing="the landing";
    private const string Clock="Show Bea the clock evidence", Photo="Show Bea the photograph";
    private const string Correct="The ferry left at 08:06.", Mistaken="The ferry left at 08:16.";

    internal static async Task RunAsync()
    {
        await Persuade();
        if (Program.IncludeGateChecks()) await Conceal();
        await Repair();
        Console.WriteLine("Passed selective proof, partial agreement, concealed acceptance, read-back and repair.");
    }

    internal static PublishedBook Beacon() => Edition("the-last-beacon","1.2.1",scenes=>
    {
        var counter=scenes["counter"];
        var bea=counter["people"]![0]!;
        bea["name"]="Bea";
        bea["canConverse"]=true;
        bea["hearsSpeech"]=true;
        var proposal=JsonNode.Parse(File.ReadAllBytes(Path.Combine(Program.FindBooks(),"the-last-beacon",
            "adaptations","1.2.1-format21.json")))!;
        var reasoning=proposal["reasoning"]![0]!;
        var graph=new JsonObject { ["impressions"]=reasoning["impressions"]!.DeepClone(),
            ["deductions"]=reasoning["deductions"]!.DeepClone(), ["calculations"]=reasoning["calculations"]!.DeepClone() };
        var target=graph["deductions"]!.AsArray().Single(d=>d!["key"]!.ToString()=="quay-conflict")!;
        target["discussion"]!["persuasion"]=Node(new PersuasionPolicy("Show me a second source.","I'll say nothing.",
        [
            new("sailed","the clock evidence",["read-fare-time","check-fare-rule","check-clock"],Sailing,
                "The ferry left at {value}.","The sailing was at {value}.") { FindingKey="departure" },
            new("empty","the photograph",["check-landing-print","check-camera-clock"],Landing,
                "Someone was at the landing.","Someone was still there.")
        ]) { Caution=2,Interest=1,Dispute="I doubt that." });
        var triggers=graph["impressions"]!.AsArray().Select(c=>c!["actionId"]!.ToString()).ToHashSet();
        foreach (var item in proposal["choices"]!.AsArray())
            if (triggers.Contains(item!["action"]!["id"]!.ToString()))
                counter["actions"]!.AsArray().Add(item["action"]!.DeepClone());
        counter["world"]=new JsonObject { ["reality"]=graph };
        var desk=scenes["under-counter"]["actions"]!.AsArray();
        desk.Add(Node(new StoryAction { Id="return-counter",Label="Go back to the counter",Passage="I look up.",To="counter" }));
        void Message(string id,string sender,string text,string? response=null,string? source=null)
        {
            var from=sender==Viewer ? counter["actions"]!.AsArray() : desk;
            var to=sender==Viewer ? desk : counter["actions"]!.AsArray();
            var passage="I write a note. "+text;
            var operation=new MessageOperation(id,source==null ? "send":"answer",passage)
            {
                RecipientId=sender==Viewer ? Listener : Viewer,Text=text,Topic=Sailing,Intent="information",Channel="text",
                SourceId=source,Acknowledgement=response,FindingKey=source==null ? "departure" : null,
                MisunderstoodAs=source==null ? Mistaken : null,ReadReceipt=true
            };
            from.Add(Node(new StoryAction { Id=id,Label="Send "+id,Passage=passage,Message=operation }));
            foreach (string stage in new[] { "read","understand" })
                to.Add(Node(new StoryAction { Id=stage+"-"+id,Label=stage+" "+id,Passage="I check the line.",
                    Message=new(id,stage,"I check the line.") }));
        }
        Message("clock-note",Viewer,"The ferry left at {value}.");
        Message("echo",Listener,"{statement}","repeat","clock-note");
        Message("clarification",Viewer,"{statement}","clarify","echo");
        Message("confirmation",Listener,"{statement}","repeat","clarification");
        Message("acted",Listener,"I used the corrected time.","acted","clarification");
        foreach (var (id,text) in new[] { ("use-early",Correct), ("use-late",Mistaken) })
            desk.Add(Node(new StoryAction { Id=id,Label="Write down "+id,Passage="I fill in the form.",
                BeliefRequires=new(Listener,Sailing,text) }));
        counter["actions"]!.AsArray().Add(Node(new StoryAction
        {
            Id="mark-error",Label="Underline the mistaken time",Passage="I underline the time.",
            MessageRequires=new("clock-note","answered") { Acknowledgement="misunderstood" }
        }));
    },22);

    private static async Task<SavedRun> Start(PublishedBook book) =>
        await Play(book,PreviewNavigation.Open(book,book.StartReading(null)),
            "give-time","ask-about-tin","read-fare-time","check-fare-rule","read-quay-entry");

    private static async Task Persuade()
    {
        var book=Beacon();
        var proof=await Start(book);
        var partial=await Play(book,proof,Clock);
        Check.That(DeductionDialogue.Response(partial.State,Viewer,Listener,Sailing)=="requested" &&
            !partial.Moments[^1].Text.Contains("six minutes") && partial.Moments[^1].Text.Contains("second source") &&
            KnowledgeHistory.Preferred(partial.State,Listener,Sailing)==null,"Incomplete evidence earns a request.");
        var sent=Reload(await Play(book,partial,"check-clock",Clock));
        Check.That(KnowledgeHistory.Preferred(sent.State,Listener,Sailing)?.Item==Correct &&
            DeductionDialogue.Response(sent.State,Viewer,Listener,Sailing)=="accepted" &&
            sent.Moments[^1].Text.Contains("08:06") && !sent.Moments[^1].Text.Contains("{value}") &&
            sent.State.CharacterMemories.All(m=>m.CharacterId!=Listener || !m.Item.Contains("camera")),
            "Only the selected proof reaches the listener, with the live calculation.");
        var half=await Play(book,sent,"check-landing-print",Photo);
        var repeat=await Play(book,half,Photo);
        Check.That(DeductionDialogue.Response(repeat.State,Viewer,Listener,Sailing)=="accepted" &&
            DeductionDialogue.Response(repeat.State,Viewer,Listener,Landing)=="requested",
            "Repeating a single photograph does not establish a second, independent conclusion.");
        var all=await Play(book,half,"check-camera-clock",Photo,"follow-bea");
        Check.That(KnowledgeHistory.Preferred(all.State,Listener,Landing)?.Item=="Someone was at the landing." &&
            StoryEngine.Available(book.Book,all.State).Any(a=>a.Id=="use-early"),
            "Accepted proof changes what the listener can do.");
        var wary=proof with { State=proof.State with { SocialHistory=[..proof.State.SocialHistory,
            new(proof.State.Revision,"counter",Sailing,Listener,Viewer,"reaction") { Attitude=new(Suspicion:2) }] } };
        var contested=await Play(book,wary,"check-clock",Clock);
        Check.That(DeductionDialogue.Response(contested.State,Viewer,Listener,Sailing)=="disputed" &&
            KnowledgeHistory.Preferred(contested.State,Listener,Sailing)==null,"Suspicion can defeat the same proof.");
    }

    private static async Task Conceal()
    {
        var gold=Edition("gold-rush",Program.GoldRushEdition,scenes=>
        {
            var gate=scenes["gate-lesson"];
            var lines=gate["passage"]!.ToString().Split(". ");
            var policy=new PersuasionPolicy("Where does it stick?","At the post.",
                [new("wear","the rail",["rail","mark"],"the rubbing","The rail is rubbing.","The gate needs checking.")])
                { Caution=2,Interest=4 };
            gate["world"]!["reality"]=Node(new CharacterRealityRules
            {
                Impressions=[new("rail",Viewer,"clue",lines[0]) { Sense="sight" },
                    new("mark",Viewer,"clue",lines[1]) { Sense="sight", ActionId="try-latch-yourself" }],
                Deductions=[new("wear",Viewer,["rail","mark"],"The gate needs checking.","The rail is rubbing.")
                    { Discussion=new("the gate","graham-pike","Where does it stick?","At the post.") { Persuasion=policy } }]
            });
        },22);
        var run=await Play(gold,PreviewNavigation.Open(gold,gold.StartReading(null)),
            "open-gate","take-room","learn-the-gate","try-latch-yourself","Show him the evidence");
        Check.That(DeductionDialogue.Response(run.State,Viewer,"graham-pike","the rubbing")=="refused" &&
            DeductionDialogue.Response(run.State,"graham-pike",Viewer,"the rubbing")=="concealed" &&
            KnowledgeHistory.Preferred(run.State,"graham-pike","the rubbing")?.Item=="The rail is rubbing." &&
            !run.Moments[^1].Text.Contains("The gate needs checking."),"Private acceptance need not be conceded aloud.");
    }

    private static async Task Repair()
    {
        var book=Beacon();
        bool Has(SavedRun s,string id)=>StoryEngine.Available(book.Book,s.State).Any(a=>a.Id==id);
        static string? Known(SavedRun s)=>Correspondence.Acknowledgement(s.State,"clock-note",Viewer);
        var opened=await Play(book,await Start(book),"check-clock","clock-note","follow-bea","read-clock-note");
        var wrong=Reload(await Play(book,opened,"understand-clock-note"));
        Check.That(KnowledgeHistory.Preferred(opened.State,Listener,Sailing)==null &&
            KnowledgeHistory.Preferred(wrong.State,Listener,Sailing)?.Item==Mistaken &&
            Known(wrong)=="pending" && Correspondence.Acknowledgement(wrong.State,"clock-note","stranger")==null &&
            Has(wrong,"use-late") && !Has(wrong,"use-early"),"Silence gives no assurance of comprehension.");
        foreach (bool late in new[] { false,true })
        {
            var acted=late ? await Play(book,wrong,"use-late") : wrong;
            var arrived=await Play(book,acted,"echo","return-counter","read-echo");
            var learned=Reload(await Play(book,arrived,"understand-echo"));
            Check.That(Known(arrived)=="pending" && !Has(arrived,"clarification") &&
                Known(learned)=="misunderstood" && Has(learned,"mark-error") && Has(learned,"clarification") &&
                KnowledgeHistory.Preferred(learned.State,Viewer,Sailing)==null,
                "Only reading the returned interpretation exposes the mistake, without installing it as evidence.");
            var fixedTime=Reload(await Play(book,learned,"clarification","follow-bea","read-clarification","understand-clarification"));
            Check.That(KnowledgeHistory.Preferred(fixedTime.State,Listener,Sailing)?.Item==Correct &&
                Has(fixedTime,"use-early") && !Has(fixedTime,"use-late") && !Has(fixedTime,"acted") &&
                Known(fixedTime)=="misunderstood" && CorrectionHistory.Impacts(fixedTime.State,Listener).Count==(late ? 1 : 0),
                "A clarification can prevent a wrong decision, but cannot undo one already made.");
            var reply=await Play(book,fixedTime,"confirmation","return-counter","read-confirmation","understand-confirmation");
            Check.That(Known(reply)=="clarified" && !Has(reply,"mark-error") &&
                Correspondence.Acknowledgement(reply.State,"clarification",Viewer)=="accurate",
                "A returned reading confirms repair without implying agreement or action.");
            var used=await Play(book,fixedTime,"use-early","acted","return-counter","read-acted","understand-acted");
            Check.That(Correspondence.Acknowledgement(used.State,"clarification",Viewer)=="acted",
                "An action acknowledgement requires a recorded decision on that version.");
        }
    }
}
