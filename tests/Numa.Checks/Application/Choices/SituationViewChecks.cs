using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SituationViewChecks
{
    private const string Private = "Travel fund";
    private const string Shared = "Dock repairs";
    private const string Other = "Dispatch arrears";
    private const string Receipt = "I paid the crossing fee.";

    internal static async Task RunAsync(IReadingStore? database = null)
    {
        var root = Directory.CreateTempSubdirectory("numa-situation-view-");
        var store = database ?? new MemoryStore();
        var owner = "situation-check-" + Guid.NewGuid().ToString("N");
        var created = new List<Guid>();
        try
        {
            var book = Build();
            await File.WriteAllBytesAsync(Path.Combine(root.FullName,"book.json"),
                JsonSerializer.SerializeToUtf8Bytes(book,JsonSerializerOptions.Web));
            await File.WriteAllTextAsync(Path.Combine(root.FullName,"world.json"),"""{"entries":[]}""");
            var assets = Directory.CreateDirectory(Path.Combine(root.FullName,"assets"));
            File.Copy(Program.Fixture("station","assets","cover.png"),Path.Combine(assets.FullName,"cover.png"));
            var catalog = new BookCatalog(root.FullName);
            var published = catalog.Current(book.Id);
            var calls = new Recorder();
            var writer = new StoryWriter(calls);
            ReaderLibrary Reader() => new(catalog,store,new TestIdentity(owner),writer,new MenuComposer(calls));
            var opening = await Reader().StartAsync(book.Id);
            created.Add(opening.Id);
            var before = opening.Situations;
            Check.That(before.Count == 2 && before.Any(s => s.Contains(Private)) && before.Any(s => s.Contains(Shared)) &&
                before.All(s => !s.Contains(Other)) && calls.Requests.Count==0,
                "opening shows the viewpoint's observable situations without a provider request");
            var preview = PreviewNavigation.Open(published,published.StartReading(null));
            var speak = await PreviewNavigation.AdvanceAsync(published,preview,null,"How is the work going?",()=>writer,"keeper");
            Check.That(speak.Moments[^1].Source == "ai" && calls.Requests.TakeLast(2).All(input =>
                input.Contains(Shared) && !input.Contains(Private) && !input.Contains(Other)),
                "both dialogue calls see only the situation shared by the two speakers");
            var local = await PreviewNavigation.AdvanceAsync(published,preview,null,"Study the water",()=>writer);
            Check.That(local.Moments[^1].Source == "ai" && calls.Requests.TakeLast(2).All(input => input.Contains(Private) &&
                input.Contains(Shared) && !input.Contains(Other)), "composition and review receive the same visible labels");
            var count = calls.Requests.Count;
            var paid = await Reader().ChooseAsync(opening.Id,opening.Revision,"pay",opening.SubmissionId);
            Check.That(calls.Requests.Count == count && paid.History[^1].Text == Receipt &&
                paid.Situations.Any(s => s.Contains("0.75 crowns")) && paid.Choices.All(c => c.Id != "pay"),
                "a state-changing choice uses its prepared receipt and the next menu reflects the available balance");
            var studio = await PreviewNavigation.AdvanceAsync(published,preview,null,"pay the fare",()=>writer);
            Check.That(studio.Moments[^1].Text == Receipt &&
                Situations.Visible(published.Book,published.Scene(studio.State.SceneId),studio.State).SequenceEqual(paid.Situations),
                "the typed Studio path and the reader choice share the same outcome and display");
            count = calls.Requests.Count;
            await Check.ThrowsAsync<InvalidOperationException>(() => Reader().CustomAsync(paid.Id,paid.Revision,"pay the fare"),
                "an ineligible situation change cannot become a generated detour");
            var retry = await Reader().ChooseAsync(opening.Id,opening.Revision,"pay",opening.SubmissionId);
            var reload = await Reader().GetAsync(paid.Id);
            var fork = await Reader().ForkAsync(paid.Id,0);
            created.Add(fork.Id);
            Check.That(calls.Requests.Count == count && retry.Situations.SequenceEqual(paid.Situations) &&
                reload.Situations.SequenceEqual(paid.Situations) && fork.Situations.SequenceEqual(before) &&
                fork.Choices.Any(c => c.Id == "pay"), "retry, reload and a fork restore exact situations and eligibility without generation");
            Check.That(calls.Requests.All(s => !s.Contains("fund-id") && !s.Contains("editorial origin") &&
                !s.Contains("Unseen final stage")), "provider inputs omit internal identities, evidence and future levels");
            // Exercise the underlying writer separately. The normal reader
            // hides the departing viewpoint's outcome on a switch.
            count = calls.Requests.Count;
            var follow = StoryEngine.Available(published.Book,studio.State).Single(a=>a.Id=="follow");
            var departure = await writer.NarrateAsync(published,studio.State,follow,"Follow Ellis",Receipt);
            Check.That(departure!=null && calls.Requests.Count==count+2 && calls.Requests.Skip(count).All(input =>
                input.Contains("approvedOutcome") && input.Contains(Private) && input.Contains(Shared) &&
                !input.Contains(Other) && !input.Contains("Counter tally") && !input.Contains("Ellis waited.")),
                "composition and review of the departure use only the departing viewpoint's situation and passage");
            count = calls.Requests.Count;
            var keeper = await Reader().CustomAsync(paid.Id,paid.Revision,"Follow Ellis");
            Check.That(keeper.Situations.Any(s => s.Contains(Other)) && keeper.Situations.Any(s => s.Contains("Counter tally")) &&
                keeper.Situations.All(s => !s.Contains(Private)) && calls.Requests.Count == count &&
                keeper.Passage.Any(p=>p.Text.Contains("Ellis waited.")) && keeper.Passage.All(p=>!p.Text.Contains(follow.Passage)),
                "changing viewpoint shows only the new viewer's passage and labels without sending either viewpoint to the provider");
            var completed = await Reader().ChooseAsync(keeper.Id,keeper.Revision,"certify");
            Check.That(completed.Situations.Any(s => s.Contains("Unseen final stage")), "the observer can see a private update");
            var back = await Reader().ChooseAsync(completed.Id,completed.Revision,"return");
            Check.That(back.Situations.SequenceEqual(paid.Situations), "returning to a viewpoint restores its last report");
            count = calls.Requests.Count;
            await Reader().SpeakAsync(back.Id,back.Revision,"keeper","How is the work going?");
            Check.That(calls.Requests.Count >= count + 2 && calls.Requests.Skip(count).Take(2).All(input =>
                !input.Contains(Shared) && !input.Contains("Unseen final stage")),
                "speakers who know different versions of the same situation cannot use either as shared evidence");
            var source = PreviewNavigation.Open(published,published.StartReading("section"));
            count = calls.Requests.Count;
            await writer.ImagineDetourAsync(published,source,"Listen for the ferry");
            Check.That(calls.Requests.Count == count + 1 && !calls.Requests[^1].Contains("Crossing receipts"),
                "an unread section cannot expose a later situation to a provider at a source stop");
            Console.WriteLine($"Passed situation display, dialogue privacy, menu eligibility, retries and fork isolation using {store.GetType().Name}.");
        }
        finally
        {
            root.Delete(true);
            foreach (var id in created) await store.DeleteAsync(owner,id);
        }
    }

    private static BookEdition Build() => new()
    {
        Id="ferry",Edition="1.0",Title="The crossing",Description="A trip across the river.",Author="Writer",
        StartScene="wharf",Cover="cover.png",FormatVersion=4,
        NarrativeStyle=new() { Perspective="First person",Tense="Past",Tone="Quiet" },IncidentalPolicy=new(),
        Characters=[new() { Id="protagonist",Name="Ren" },new() { Id="keeper",Name="Ellis" }],
        Situations=[
            new("fund-id","protagonist",Private) { InitialValue=2m,Minimum=0m,Unit="crowns",Evidence="editorial origin" },
            new("work","keeper",Shared) { InitialValue=1m,Minimum=0m,Maximum=2m,ShowValue=false,KnownTo=["protagonist","keeper"],
                Levels=[new(0m,"In progress"),new(2m,"Unseen final stage")] },
            new("account","keeper",Other) { InitialValue=9m,Unit="crowns" },
            new("tally","keeper","Counter tally") { Unit="tickets" },
            new("receipts","keeper","Crossing receipts") { KnownTo=["source-narrator"],InitialValue=15m }
        ],
        Scenarios=[new() { Id="section",Title="The book",Scene="section" }],
        Scenes=[
            new() { Id="wharf",Title="The wharf",Location="Landing",ViewpointName="Ren",Passage="The ferry waited.",
                People=[new() { Id="keeper",Name="Ellis",CanConverse=true,SubjectName="Ren" }],
                Actions=[
                    new() { Id="pay",Label="Pay for the crossing",Aliases=["pay the fare"],Passage=Receipt,
                        SituationRequires=[new("fund-id") { AtLeast=1.25m }],SituationChanges=[new("fund-id") { Delta=-1.25m }] },
                    new() { Id="study",Label="Study the water",Passage="I watched the river." },
                    new() { Id="follow",Label="Follow Ellis",Passage="I stepped back.",To="counter" }
                ] },
            new() { Id="counter",Title="At the counter",Location="Landing",Passage="Ellis waited.",ViewpointId="keeper",
                ViewpointName="Ellis",SituationChanges=[new("tally") { Initialize=6m }],Actions=[
                    new() { Id="certify",Label="Sign the register",Passage="I signed.",
                        SituationChanges=[new("work") { Set=2m,KnownTo=["keeper"] }] },
                    new() { Id="return",Label="Return to Ren",Passage="I put the pen away.",To="wharf" }
                ] },
            new() { Id="section",Title="The bank",Location="Landing",ViewpointId="source-narrator",ViewpointName="The book",
                Passage="A bell rang.\n\nCrossing receipts were counted.",
                Interventions=[new("opening","A bell rang.".Length,"pause")],
                Actions=[new() { Id="pause",Label="Pause",Passage="A boat passed." }] }
        ]
    };

    private sealed class Recorder : IStoryProvider
    {
        public bool Enabled => true;
        public List<string> Requests { get; } = [];
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Requests.Add(data.GetRawText());
            object answer = data.TryGetProperty("proposedReply",out _) ? new { approved=true } :
                data.TryGetProperty("words",out _) ? new { reply="Slowly." } :
                data.TryGetProperty("candidatePassage",out _) ? WritingQualityChecks.Approval :
                data.TryGetProperty("approvedOutcome",out _) ? new { passage="I watched a ripple." } : new { };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer));
        }
    }
}
