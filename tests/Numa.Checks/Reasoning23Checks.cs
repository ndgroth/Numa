using System.Text.Json;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class Reasoning23Checks
{
    private const string Viewer="protagonist", Departure="When did the ferry leave?";

    internal static async Task RunAsync()
    {
        Arithmetic();
        await Ferry();
        await Explanations();
        Console.WriteLine("Passed bounded estimates, uncertain claims, competing explanations and discriminating checks.");
    }

    internal static async Task CandidateAsync(PublishedBook gold,PublishedBook beacon)
    {
        const string all="What else could explain this?",lead="Which explanation is most likely?",
            counter="What would prove me wrong?",boundary="Did the ferry leave before 08:10?";
        static CharacterExperience Receipt(SavedRun saved,string key) =>
            saved.State.ExperienceHistory.Last(e=>e.ActorId==Viewer && e.Key==key);
        static bool Can(PublishedBook book,SavedRun saved,string id) =>
            StoryEngine.Available(book.Book,saved.State).Any(a=>a.Id==id);

        var hall=await Play(gold,null,"open-gate");
        var wages=await Play(gold,hall,"read-round","budget-first-week","What is the range of pay?");
        Check.That(wages.Moments[^1].Text.Contains("250.00–350.00") &&
            Receipt(wages,"possible-pay") is { State:"estimated",Minimum:250,Maximum:350,Number:null } &&
            hall.State.ExperienceHistory.All(e=>e.Key!="possible-pay"),
            "The five-to-seven day budget gives bounds and leaves the other fork intact.");
        var gate=await Play(gold,hall,"take-room","learn-the-gate","try-latch-yourself");
        var alternatives=await Play(gold,gate,all);
        Check.That(alternatives.Moments[^1].Text.Contains("rubbing against the post") &&
            alternatives.Moments[^1].Text.Contains("weight of the rail") && Receipt(alternatives,"gate-cause").State=="open",
            "The mark can suggest rubbing or resistance from the weight of the rail.");
        var heavy=await Play(gold,Reload(gate),"test-gate-weight",lead);
        var mark=await Play(gold,gate,"gate-ask-wear","How do you know?");
        var test=await Play(gold,Reload(mark),counter);
        Check.That(Can(gold,test,"verify-wear") && test.Moments[^1].Text.Contains("Check the mark against the edge of the catch") &&
            !test.Moments[^1].Text.Contains("traced the curve exactly") && test.State.Minute==mark.State.Minute,
            "Having heard about the mark, the viewpoint can choose an available test without seeing its result.");
        var contact=await Play(gold,test,"verify-wear",lead);
        Check.That(Receipt(heavy,"rail-load-only").State=="leading" && heavy.Moments[^1].Text.Contains("weight of the rail") &&
            Receipt(contact,"post-bind").State=="leading" && Receipt(contact,"rail-load-only").State=="weakened" &&
            contact.Moments[^1].Text.Contains("rubbing against the post"),
            "The two ways of examining the same gate support different explanations.");

        var ticket=await Play(beacon,null,"give-time","ask-about-tin","read-fare-time","check-fare-rule","read-quay-entry");
        var possible=await Play(beacon,ticket,all);
        var suggested=await Play(beacon,Reload(possible),counter);
        Check.That(possible.Moments[^1].Text.Contains("clock might be fast") &&
            possible.Moments[^1].Text.Contains("stamped after the boat left") &&
            possible.Moments[^1].Text.Contains("harbour log may be unreliable") &&
            suggested.Moments[^1].Text.Contains("Compare the clock with the time signal") &&
            !suggested.Moments[^1].Text.Contains("six minutes fast") && suggested.State.Minute==ticket.State.Minute,
            "The log, stamping practice and till are different explanations. The radio check remains an open choice.");
        var estimate=await Play(beacon,suggested,"read-service-note",Departure);
        var undecided=await Play(beacon,Reload(estimate),boundary);
        Check.That(estimate.Moments[^1].Text.Contains("08:06–08:11") &&
            Receipt(estimate,"departure") is { State:"estimated",Number:null,Minimum:486,Maximum:491 } &&
            Receipt(estimate,"sailing-time").State=="refuted" && !Can(beacon,estimate,"send-first-time") &&
            Receipt(estimate,"sailed").State=="unverified" && !Can(beacon,estimate,"thin-copy") &&
            undecided.Moments[^1].Text.Contains("does not settle") && undecided.State.Minute==estimate.State.Minute,
            "The till strip cannot establish sailing by 08:10 or enable an exact message.");
        var fixedClock=await Play(beacon,undecided,"check-clock",boundary);
        var checkedFirst=await Play(beacon,ticket,"check-clock","read-service-note",boundary);
        foreach (var precise in new[] { fixedClock,checkedFirst })
        {
            var answer=await Play(beacon,Reload(precise),lead);
            Check.That(precise.Moments[^1].Text.Contains("Yes.") && precise.Moments[^1].Text.Contains("08:06") &&
                Receipt(precise,"departure") is { State:"confirmed",Number:486,Minimum:null,Maximum:null } &&
                Receipt(precise,"sailed").State=="supported" && Can(beacon,precise,"thin-copy") &&
                Receipt(answer,"fast-till").State=="leading" && answer.Moments[^1].Text.Contains("clock might be fast") &&
                CharacterReality.EvidenceKeys(beacon.Scene("counter"),answer.State,Viewer,"departure").ToHashSet()
                    .SetEquals(["read-fare-time","check-fare-rule","check-clock"]),
                "Only the precise clock check settles the time and the log clause, in either order.");
        }
        Console.WriteLine("Passed staged pay bounds, gate investigations, uncertain ferry departure and both clock-check orders.");
    }

    private static BookEdition Edition(CharacterRealityRules reality,int version=23)
    {
        static StoryAction Choice(string id,string label,int minutes=1) => new()
            { Id=id,Label=label,Passage="I check the record.",Minutes=minutes };
        return new()
        {
            Id="evidence",Title="The crossing",Description="A ferry office.",Edition="1.0",Author="Writer",
            FormatVersion=version,Cover="cover.png",StartScene="room",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Scenes=[new()
            {
                Id="room",Title="Timetable",Location="The quay",ViewpointName="Tay",
                Passage="A clock hangs over the counter.",World=new() { Reality=reality },
                Actions=[Choice("ticket","Read the stamp"),Choice("range","Read the service note"),
                    Choice("clock","Compare the clock with the radio",2),Choice("rule","Check the stamping rule",3),
                    Choice("copy","Check the carbon copy"),Choice("confirm","Report an exact time"),
                    Choice("ask","Ask the clerk",4),Choice("next","Follow the leading explanation")]
            }]
        };
    }

    private static PublishedBook Load(CharacterRealityRules rules)
    {
        var book=StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(Edition(rules),JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray());
        return new(book.Book,book.Guide,"check",new Dictionary<string,string>());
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

    private static void Arithmetic()
    {
        var model=new CharacterRealityRules
        {
            Impressions=[new("rate",Viewer,"clue","The day rate is $45–$55."),
                new("days",Viewer,"clue","Three days."),new("expenses",Viewer,"clue","Costs run from $10 to $15."),
                new("approx",Viewer,"clue","About four boxes."),new("qty",Viewer,"clue","Six boxes."),
                new("margin",Viewer,"clue","5 ± 1 units."),new("pace",Viewer,"clue","3–6 kilometres an hour."),
                new("path",Viewer,"clue","The distance is 3 kilometres.")],
            Calculations=[new("gross",Viewer,"multiply",new("rate","dollars/day") { Range=true },new("days","days"),"Pay {value}."),
                new("net",Viewer,"subtract",new("gross","dollars"),new("expenses","dollars") { Range=true },"Left {value}."),
                new("total",Viewer,"add",new("approx","quantity") { Range=true },new("qty","quantity"),"Total {value}."),
                new("stock",Viewer,"add",new("margin","quantity") { Range=true },new("qty","quantity"),"Stock {value}."),
                new("journey",Viewer,"divide",new("path","kilometres"),new("pace","kilometres/hour") { Range=true },
                    "Travel takes {value} minutes.")]
        };
        var book=Edition(model);
        var reading=StoryEngine.Start(book);
        var results=CharacterReality.ReasoningFindings(book.Scenes[0],reading,Viewer).ToDictionary(f=>f.Key);
        Check.That(results["net"] is { Minimum:120,Maximum:155,Value:null } &&
            results["total"] is { Estimate:10,Minimum:null,Maximum:null,Value:null } &&
            results["stock"] is { Minimum:10,Maximum:12 } && results["journey"] is { Minimum:30,Maximum:60 },
            "Money, rates and chained quantities retain their bounds. A rough count cannot invent a margin.");
        void Invalid(string text) => Check.Throws<BookValidationException>(()=>Edition(model with
        {
            Impressions=model.Impressions.Select(i=>i.Key=="pace" ? i with { Text=text } : i).ToArray()
        }).Validate(),"Invalid range "+text);
        Invalid("0–5 kilometres an hour.");
        Invalid("5–3 kilometres an hour.");
        Invalid("5 metres to 6 kilometres an hour.");
        Invalid("At most 5 kilometres an hour.");
        Check.Throws<BookValidationException>(()=>Edition(model,22).Validate(),"Ranges require format 23.");
    }

    private static async Task Ferry()
    {
        var model=new CharacterRealityRules
        {
            Impressions=[new("stamp",Viewer,"clue","The ticket is stamped 08:12.") { ActionId="ticket" },
                new("drift",Viewer,"clue","The clock runs between one and six minutes fast.") { ActionId="range" },
                new("precise",Viewer,"clue","The clock is six minutes fast.") { ActionId="clock",SupersedesKey="drift" },
                new("log",Viewer,"clue","By 08:10 the boat had sailed and the landing was empty.")],
            Calculations=[new("departure",Viewer,"subtract",new("stamp","clock"),new("drift","minutes") { Range=true },
                "The ferry departed at {value}.") { Queries=[Departure] }],
            Deductions=[new("unadjusted",Viewer,["stamp","log"],"The stamp may give the departure.",
                "The stamp and the log disagree.") { ContraryClue="precise",AlternativeContraryClues=["drift"],
                Refutation="The stamp needs an adjustment." }],
            Claims=[new("entry",Viewer,"log",[new("gone","the boat had sailed") { Calculation="departure",Comparison="by" },
                new("empty","the landing was empty")])],
            Gates=[new("confirm",new("departure","confirmed"))]
        };
        var book=Load(model);
        var ticket=await Play(book,null,"Read the stamp",Departure);
        Check.That(ticket.Moments[^1].Text.Contains("not enough") && !ticket.Moments[^1].Text.Contains("08:06"),
            "The missing clock error cannot be guessed.");
        var interval=await Play(book,ticket,"Read the service note",Departure);
        var scene=book.Scene("room");
        var estimate=interval.State.ExperienceHistory.Last(e=>e.Key=="departure");
        Check.That(estimate is { State:"estimated",Minimum:486,Maximum:491,Number:null } &&
            interval.Moments[^1].Text.Contains("08:06–08:11") &&
            interval.State.ExperienceHistory.Last(e=>e.Key=="unadjusted").State=="refuted" &&
            CharacterReality.EvidenceKeys(scene,interval.State,Viewer,"unadjusted").SequenceEqual(["drift"]) &&
            interval.State.ExperienceHistory.Last(e=>e.Key=="gone").State=="unverified" &&
            StoryEngine.Available(book.Book,interval.State).All(a=>a.Id!="confirm") &&
            CharacterReality.Verifies(scene,interval.State,estimate) &&
            !CharacterReality.Verifies(scene,interval.State,estimate with { Maximum=492 }),
            "An estimate straddling a deadline grants no exact action or verdict.");
        const string question="Did the ferry leave before 08:10?";
        foreach (var (ask,reply) in new[] { (question,"does not settle"),("Did the ferry leave before 08:06?","No."),
            ("Did the ferry leave by 08:11?","Yes."),("Did the ferry leave at 08:09?","does not settle") })
        {
            var answer=await Play(book,Reload(interval),ask);
            Check.That(answer.Moments[^1].Text.Contains(reply) && answer.State.Minute==interval.State.Minute,ask);
        }
        var narrowed=await Play(book,Reload(interval),"Compare the clock with the radio",question);
        var first=await Play(book,null,"Compare the clock with the radio","Read the stamp","Read the service note",question);
        foreach (var current in new[] { narrowed,first })
            Check.That(current.Moments[^1].Text.Contains("Yes.") && current.Moments[^1].Text.Contains("08:06") &&
                current.State.ExperienceHistory.Last(e=>e.Key=="gone").State=="supported" &&
                StoryEngine.Available(book.Book,current.State).Any(a=>a.Id=="confirm") &&
                CharacterReality.EvidenceKeys(scene,current.State,Viewer,"departure").ToHashSet().SetEquals(["stamp","precise"]),
                "Exact evidence wins in either order. The old estimate is no longer a source.");
    }

    private static async Task Explanations()
    {
        const string all="What else could explain this?",lead="Which explanation is most likely?",
            counter="What would prove me wrong?";
        var model=new CharacterRealityRules
        {
            Impressions=[new("stamp",Viewer,"clue","The time on the stamp differs from the ledger.") { ActionId="ticket" },
                new("check",Viewer,"clue","The radio and till agree.") { ActionId="clock" },
                new("instruction",Viewer,"clue","The clerk can stamp a ticket later.") { ActionId="rule",OriginId="rulebook" },
                new("carbon",Viewer,"clue","The duplicate allows late stamping.") { ActionId="copy",OriginId="rulebook" },
                new("witness",Viewer,"clue","The clerk remembers stamping it on time.") { ActionId="ask" }],
            Investigations=[new("timing",Viewer,"the discrepancy","stamp",[
                new("drift","The till might run fast.","check","A match with the radio would count against clock drift.")
                    { Supports=["witness"],Against=["check"] },
                new("late","The ticket might have been stamped late.","instruction","A witness at departure could contradict this.")
                    { Supports=["instruction","carbon","check"],Against=["witness"] }])],
            Gates=[new("next",new("late","leading"))]
        };
        var book=Load(model);
        var unseen=await Play(book,null,all);
        Check.That(!unseen.Moments[^1].Text.Contains("till") && !unseen.Moments[^1].Text.Contains("stamped late"),
            "An unexplored question cannot leak its hypotheses.");
        var open=await Play(book,null,"Read the stamp",all);
        Check.That(open.Moments[^1].Text.Contains("run fast") && open.Moments[^1].Text.Contains("stamped late") &&
            open.State.ExperienceHistory.Last(e=>e.Key=="timing").State=="open","One observation opens competing explanations.");
        var test=await Play(book,Reload(open),counter);
        Check.That(test.Moments[^1].Text.Contains("Compare the clock with the radio") &&
            !test.Moments[^1].Text.Contains("The radio and till agree.") && test.State.Minute==open.State.Minute,
            "The best available check separates two hypotheses and costs less than asking the clerk.");
        var drift=await Play(book,open,"Ask the clerk",lead);
        var updated=await Play(book,Reload(drift),"Compare the clock with the radio","Check the stamping rule","Check the carbon copy",lead);
        Check.That(drift.Moments[^1].Text.Contains("run fast") && updated.Moments[^1].Text.Contains("stamped late") &&
            updated.State.ExperienceHistory.Last(e=>e.Key=="late") is { State:"leading",Level:1 } &&
            StoryEngine.Available(book.Book,updated.State).Any(a=>a.Id=="next") &&
            StoryEngine.Available(book.Book,drift.State).All(a=>a.Id!="next"),
            "A later test changes the lead and its action. A copy adds no corroboration.");
        Check.That(CharacterReality.ReasoningFindings(book.Scene("room"),updated.State,"other").Count==0,
            "Explanations belong to the observer.");
    }
}
