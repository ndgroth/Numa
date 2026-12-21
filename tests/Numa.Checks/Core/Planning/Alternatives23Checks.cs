using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace Numa.Checks;

internal static class Alternatives23Checks
{
    internal static void Run()
    {
        const string goal="reach the island", cue="The boat and the causeway both serve the island.";
        GoalMethod Method(string outcome)=>new(outcome,cue,"The tide might turn.","Someone may see the crossing.");
        BookEdition Fixture(decimal cash)=>new()
        {
            FormatVersion=23,Id="crossing",Edition="1.0",Title="The crossing",Description="A journey",Author="Writer",
            StartScene="pier",Cover="cover.png",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Facts=[new() { Id="ticket",Kind="item",Label="A return ticket",ReaderVisible=true }],
            Situations=[new("purse","protagonist","Purse") { Unit="dollars",InitialValue=cash,Minimum=0 }],
            Scenes=[new()
            {
                Id="pier",Title="The pier",ViewpointName="Tay",Passage=cue,Location="Pier",
                Actions=[
                    new() { Id="ticket-desk",Label="Pay the clerk",Minutes=2,Passage="I pay.",
                        Method=Method("buy a ticket") with { Expense="purse" },
                        SituationChanges=[new("purse"){ Delta=-4 }],Add=["ticket"],Forbids=["ticket"] },
                    new() { Id="board",Label="Go aboard",Minutes=3,Passage="I take a seat.",
                        Method=Method(goal),Requires=["ticket"] },
                    new() { Id="walk",Label="Take the causeway",Minutes=9,Passage="I set out.",
                        Method=Method(goal) with { Resources=["Walking shoes"] } },
                    new() { Id="ask",Label="Ask about the island",Minutes=1,Passage="I ask." }
                ]
            }]
        };
        var book=Fixture(4);
        var state=StoryEngine.Start(book);
        var initial=JsonSerializer.SerializeToUtf8Bytes(state);
        var routes=GoalPlanning.Alternatives(book,state,"How else can I reach the island?");
        Check.That(routes is [{ FirstId:"ticket-desk",Steps:2,Minutes:5,Costs:["4 dollars"],Dependencies:["buy a ticket"] },
            { FirstId:"walk",Steps:1,Minutes:9,Resources:["Walking shoes"] }] &&
            initial.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(state)),
            "The crossing should offer two affordable routes and exclude a word match. Received "+JsonSerializer.Serialize(routes));
        var paid=StoryEngine.Apply(book,state,"ticket-desk");
        Check.That(GoalPlanning.Alternatives(book,paid,goal)[0] is { FirstId:"board",Steps:1,Minutes:3,Costs:[] },
            "Replanning does not charge for the ticket again.");
        var poor=Fixture(3);
        Check.That(GoalPlanning.Alternatives(poor,StoryEngine.Start(poor),goal) is [{ FirstId:"walk" }],
            "A known expense exceeding the balance cannot yield a route.");
        Console.WriteLine("Passed backward goal search with affordability, dependencies, travel and no speculative changes.");
    }

    private static async Task<SavedRun> Move(PublishedBook book,SavedRun run,string step) =>
        run.Moments[^1].Menu?.Any(a=>a.Id==step)==true
            ? await PreviewNavigation.AdvanceAsync(book,run,step,null,()=>null)
            : await PreviewNavigation.AdvanceAsync(book,run,null,step,()=>null);

    internal static async Task CandidatesAsync(PublishedBook gold,PublishedBook beacon)
    {
        var run=PreviewNavigation.Open(gold,gold.StartReading(null));
        foreach (var step in new[]{"open-gate","take-room","reach-thursday","read-letter"})
            run=await Move(gold,run,step);
        var answer=await Move(gold,run,"How else can I save the clue?");
        var plans=GoalPlanning.Alternatives(gold.Book,run.State,"keep a record of the letter");
        Check.That(plans is [{FirstId:"photograph-letter",Steps:1,Minutes:1},{FirstId:"write-clue",Steps:2,Minutes:4}] &&
            plans.All(p=>answer.Moments[^1].Text.Contains(p.First)) &&
            !answer.Moments[^1].Text.Contains("full stop") && run.State.Minute==answer.State.Minute,
            "The library should offer a picture or a checked transcription. Received "+JsonSerializer.Serialize(plans));
        var copied=await Move(gold,run,"write-clue");
        Check.That(GoalPlanning.Alternatives(gold.Book,copied.State,"save the clue")
            .Any(p=>p.FirstId=="verify-transcription" && p.Steps==1 && p.Minutes==1),
            "The notebook changes the route to a checked record.");
        var first=PreviewNavigation.Open(beacon,beacon.StartReading(null));
        var counter=await Move(beacon,first,"give-time");
        var behind=await Move(beacon,counter,"follow-bea");
        string? reply=null;
        foreach (var fork in new[]{"leave-letter","keep-letter"})
        {
            var returned=await Move(beacon,await Move(beacon,behind,fork),"go-back-for-tin");
            var inquiry=await Move(beacon,returned,"Is there another way to check beneath the lunch tin?");
            var line=inquiry.Moments[^1].Text;
            Check.That((reply==null || line==reply) && line.Contains("Glance underneath") &&
                line.Contains("Inspect the whole space") && !line.Contains("envelope"),
                "Plans are identical on opposite sides of a hidden result.");
            reply=line;
        }
        Console.WriteLine("Passed staged record-keeping and search alternatives through offline preview.");
    }

    internal static async Task<HashSet<string>> ReplayAsync(string folder,PublishedBook book)
    {
        using var report=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(folder,"authoring","reanalysis.json")));
        var summary=report.RootElement.GetProperty("historyReview");
        var proposals=summary.GetProperty("proposals").EnumerateArray().ToArray();
        static string Hash(string s)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
        var categories=new HashSet<string>();
        var paths=proposals.SelectMany((p,i)=>new[] { (Index:i,Plan:p.GetProperty("control"),Trial:false),
            (Index:i,Plan:p.GetProperty("alternative"),Trial:true) }).ToArray();
        async Task Visit(SavedRun saved,IEnumerable<(int Index,JsonElement Plan,bool Trial)> list,int step)
        {
            foreach (var x in list.Where(x=>x.Plan.GetProperty("commands").GetArrayLength()==step))
            {
                var proposal=proposals[x.Index];
                Check.That(saved.State.SceneId==proposal.GetProperty("scene").GetString(),
                    "Both histories must arrive at the recorded decision.");
                if (!x.Trial) continue;
                var source=proposal.GetProperty("source");
                var sentence=book.Scene(source.GetProperty("scene").GetString()!).Passage.Substring(
                    source.GetProperty("start").GetInt32(),source.GetProperty("length").GetInt32());
                Check.That(Hash(sentence)==source.GetProperty("textSha256").GetString() &&
                    proposal.GetProperty("differences").GetArrayLength()>0,"The proposal has an exact anchor and an observed difference.");
                var result=await Move(book,saved,proposal.GetProperty("followUp").GetString()!);
                Check.That(Hash(result.Moments[^1].Text)==proposal.GetProperty("resultSha256").GetString(),
                    "The suggested follow-up produces the same result on replay.");
                categories.Add(proposal.GetProperty("kind").GetString()!);
            }
            foreach (var branch in list.Where(x=>x.Plan.GetProperty("commands").GetArrayLength()>step)
                .GroupBy(x=>x.Plan.GetProperty("commands")[step].GetString()!))
                await Visit(await Move(book,saved,branch.Key),branch,step+1);
        }
        foreach (var start in paths.GroupBy(p=>p.Plan.GetProperty("scenario").GetString()))
            await Visit(PreviewNavigation.Open(book,book.StartReading(start.Key)),start,0);
        Check.That(categories.Count>0 && summary.GetProperty("revisited").GetInt32()>0,
            "Studio compared different histories in at least one scene.");
        Console.WriteLine($"Passed {proposals.Length} paired history proposals for {book.Book.Title}.");
        return categories;
    }
}
