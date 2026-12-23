using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Numa.Checks;

internal static class Belief19Checks
{
    private const string Viewer = "protagonist", Topic = "the window", Open = "The window is open.",
        Closed = "The window is closed.";

    internal static async Task RunAsync()
    {
        Reconcile();
        await DeliveryOrder();
        Challenge();
        if (Program.IncludeGateChecks())
            await Published(Path.Combine("gold-rush", Program.GoldRushEdition),"gate-lesson","try-latch-yourself","the catch had rubbed a pale curve in the paint",
                ["open-gate","take-room","learn-the-gate"]);
        await Published("the-last-beacon/1.2.1","counter","ask-about-tin","He took his breakfast with him.",["give-time"]);
        Console.WriteLine("Passed chronological evidence, corroboration, source credibility, attribution and private challenges.");
    }

    private static async Task DeliveryOrder()
    {
        var book=Fixture();
        book.Scenes.Add(new()
        {
            Id="office", Title="Office", Location="Wharf", ViewpointId="clerk", ViewpointName="Ren", Passage=Open,
            Actions=[
                new() { Id="send",Label="Send the notice",Passage=Open,To="desk",
                    Message=new("notice","send",Open) { RecipientId=Viewer,Channel="text",Topic=Topic,Text=Open,Delay=4 } },
                new() { Id="stay",Label="Stay here", Passage="I wait." }]
        });
        book.Scenarios.Add(new() { Id="office",Title="Office", Scene="office" });
        book.Scenes[0].Actions.AddRange([
            new() { Id="inspect", Label="Check the window", Passage=Closed,Minutes=1,
                Account=new(Viewer,Topic,Closed,"observed") { ValidForMinutes=10 } },
            new() { Id="open-text", Label="Open the notice", Passage="I open it.",
                Message=new("notice","read","I open it.") },
            new() { Id="read-text", Label="Read the notice", Passage="I read it.",
                Message=new("notice","understand","I read it.") }
        ]);
        book.Validate();
        var edition=new PublishedBook(book,new WorldGuide(),"check",new Dictionary<string,string>());
        var start=PreviewNavigation.Open(edition,StoryEngine.Start(book,"office"));
        foreach (var route in new[]
        {
            new[] { "send","inspect","wait 3 minutes","open-text","read-text","wait 1 minute" },
            new[] { "send","wait 4 minutes","open-text","read-text","inspect" }
        })
        {
            var run=start;
            foreach (var step in route)
            {
                var choice=run.Moments[^1].Menu?.Any(c => c.Id==step)==true;
                var text=choice ? null : StoryEngine.Available(book,run.State).FirstOrDefault(a => a.Id==step)?.Label ?? step;
                run=await PreviewNavigation.AdvanceAsync(edition,run,choice ? step : null,text,()=>null);
            }
            Check.That(run.State.Minute==5 && KnowledgeHistory.Preferred(run.State,Viewer,Topic)?.Item==Closed &&
                run.State.CharacterMemories.Any(m => m.Item==Open && m.ObservedAt==0 && m.ReceivedAt==4) &&
                SocialDynamics.Attitude(run.State,Viewer,"clerk").Suspicion==0,
                "The sender's old notice is historical, whichever side of delivery the reader inspects the window.");
        }
    }

    private static BookEdition Fixture()
    {
        StoryAction Say(string id,string text,string basis,string speaker) => new()
        {
            Id=id,Label="Hear "+id,Passage=text,Account=new(speaker,Topic,text,basis) { HeardBy=[Viewer] }
        };
        var book = new BookEdition
        {
            Id="teller", Edition="1.0", FormatVersion=19, Title="Closing time", Author="Writer",
            Description=Open, Cover="cover.png", StartScene="desk", IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
            Scenes=[new()
            {
                Id="desk", Location="Wharf", Title="Windows", Passage=Open, ViewpointName="Tay",
                People=[new() { Id="clerk",Name="Ren",CanConverse=true,SubjectName="Tay" },
                    new() { Id="porter",Name="Pat",CanConverse=true,SubjectName="Tay" }],
                Actions=[new() { Id="pause",Label="Pause",Passage="Time passes." },
                    new() { Id="open", Label="Approach the opening", Passage="I take a step.",
                        BeliefRequires=new(Viewer,Topic,Open) },
                    new() { Id="closed", Label="Stand aside", Passage="I move aside.",
                        KnowledgeRequires=new(Topic,"current",Closed) },
                    Say("first",Open,"observed","clerk"), Say("change",Closed,"correction","clerk"),
                    Say("guess",Open,"inferred","clerk")]
            }]
        };
        book.Validate();
        return book;
    }

    private static CharacterMemory Report(string source,string text,int minute=1,int received=1) =>
        new(Viewer,source,"account-heard",text,"desk",0,source == "clerk" ? "Ren" : "Pat")
        {
            ReportedBy=source,Topic=Topic,ObservedAt=minute,ReceivedAt=received,EvidenceSource="speaker/"+source
        };

    private static void Reconcile()
    {
        var book=Fixture();
        var start=StoryEngine.Start(book) with { Minute=25 };
        var inspected=new CharacterMemory(Viewer,Viewer,"account-observed",Closed,"desk",0)
            { Topic=Topic,ObservedAt=15,ValidUntil=30 };
        var old=Report("clerk",Open,3,20);
        foreach (var order in new[] { new[] { old,inspected }, new[] { inspected,old } })
        {
            var state=start with { CharacterMemories=[..order] };
            var offered=StoryEngine.Available(book,state);
            Check.That(Knowledge(state)==Closed && offered.Any(a => a.Id=="closed") &&
                EvidenceLineage.IndependentSources(state,Viewer,Topic,Open)==0 &&
                Knowledge(state with { CharacterMemories=[inspected,old with { Kind="account-correction" }] })==Closed &&
                offered.All(a => a.Id!="open") && CharacterRecall.Assess(book,state,Topic).Kind==RecollectionKind.Direct &&
                SemanticWorld.For(book,state).Relations.All(r => r.Relation!="account" || r.Object!=Open) &&
                Knowledge(state with { Minute=30 }) == null,
                "A late report cannot overrule a newer inspection, even after expiry or reversed delivery.");
        }
        static string? Knowledge(Reading state) => KnowledgeHistory.Preferred(state,Viewer,Topic)?.Item;
        var left=Report("clerk",Open);
        var right=Report("porter",Closed);
        var repeated=start with { CharacterMemories=[left,right,left,left] };
        var ally=left with { SubjectId="mate",ReportedBy="mate" };
        Check.That(Knowledge(repeated)==null &&
            CharacterRecall.Assess(book,repeated,Topic).Kind==RecollectionKind.Disputed &&
            Knowledge(repeated with { CharacterMemories=[left,right,ally] })==null &&
            Knowledge(repeated with { CharacterMemories=[left,right,ally with { EvidenceSource="clock" }] })==Open,
            "Repeated hearsay leaves a tie. A genuinely independent observation breaks it.");
        var relationship=new SocialChange(0,"desk","familiar",Viewer,"porter","reaction")
            { Attitude=new(Trust:1) };
        var possibleMotive=new SocialChange(0,"desk",Topic,Viewer,"porter","estimate")
            { Estimate=new("porter",Topic,Closed) { Aspect="desire" } };
        Check.That(Knowledge(repeated with { SocialHistory=[relationship] })==Closed &&
            Knowledge(repeated with { SocialHistory=[relationship,possibleMotive] })==Open &&
            Knowledge(repeated with { SocialHistory=[relationship,possibleMotive with { ActorId="mate" }] })==Closed,
            "Credibility and perceived self-interest affect only the observer who has that evidence.");
    }

    private static void Challenge()
    {
        var book=Fixture();
        var start=StoryEngine.Start(book);
        string? Ask(Reading state,string words) =>
            SocialDynamics.Transcript(CharacterDialogue.Speak(book,state,"clerk",words,null).State)?.Detail;
        var direct=StoryEngine.Apply(book,start,"first");
        var guessed=StoryEngine.Apply(book,start,"guess");
        Check.That(Ask(direct,"Did you see it yourself?")?.Contains("observed it myself")==true &&
            Ask(guessed,"How do you know?")?.Contains("inference")==true,
            "A first-hand observation and an inference have different explanations.");
        var after=PhysicalItems.Wait(book,guessed,"wait 1 minute")!.Value.State;
        var check=new CharacterMemory("clerk","clerk","account-observed",Closed,"desk",after.Revision)
            { Topic=Topic,ObservedAt=after.Minute };
        var privateCheck=after with { CharacterMemories=[..after.CharacterMemories,check] };
        var sharedCheck=after with { CharacterMemories=[..privateCheck.CharacterMemories,
            check with { CharacterId=Viewer, SubjectId=Viewer }] };
        Check.That(Ask(privateCheck,"How do you know?")==Ask(guessed,"How do you know?") &&
            Ask(sharedCheck,"How do you know?")?.Contains("I was wrong")==true &&
            KnowledgeHistory.Preferred(sharedCheck,"clerk",Topic)?.Item==Closed,
            "A shared contrary inspection can dislodge a guess without exposing a private check.");
        var nextDay=PhysicalItems.Wait(book,direct,"wait 24 hours")!.Value.State;
        var corrected=StoryEngine.Apply(book,nextDay,"change");
        Check.That(Ask(corrected,"Didn't you say something different yesterday?")?.Contains("corrected")==true &&
            Ask(nextDay,"Didn't you say something different yesterday?")?.Contains("Which words")==true,
            "Only the listener who heard both versions can challenge a changed account.");
        var report=Report("clerk",Open,0,0) with { EvidenceSource="speaker/porter" };
        var source=Report("porter",Open,0,0) with { CharacterId="clerk" };
        var relay=start with { CharacterMemories=[source,report] };
        var both=relay with { CharacterMemories=[Report("porter",Open,0,0),source,report] };
        Check.That(Ask(relay,"How do you know?")?.Contains("someone else")==true &&
            Ask(relay,"Who told you?")?.Contains("won’t give a name")==true &&
            Ask(both,"Who told you?")?.Contains("Pat told me")==true,
            "A private source stays anonymous. A speaker can identify a shared public witness.");
        var recorded=direct with { CharacterMemories=direct.CharacterMemories
            .Select(m => m with { EvidenceSource="document/private-record" }).ToList() };
        Check.That(Ask(recorded,"How do you know?")=="“I read it in the document.”" &&
            Ask(recorded with { SocialHistory=[new(recorded.Revision,"desk","wary","clerk",Viewer,"reaction")
                { Attitude=new(Suspicion:5) }] },"How do you know?")?.Contains("not discussing")==true,
            "A document can be cited without its private name. A guarded speaker can decline.");
    }

    // Attribute an existing local observation in a test package. The public
    // edition itself remains unchanged, and the ordinary reader resolves it.
    private static async Task Published(string relative,string scene,string action,string claim,string[] route)
    {
        var root=Program.TestEditionPath(Program.FindBooks(), relative);
        var book=JsonNode.Parse(File.ReadAllBytes(Path.Combine(root,"book.json")))!.AsObject();
        book["formatVersion"]=19;
        var modules=Directory.GetFiles(Path.Combine(root,"world"),"*.json").Select(file =>
            (Name:Path.GetFileName(file),Data:JsonNode.Parse(File.ReadAllBytes(file))!.AsObject())).ToArray();
        var place=modules.Select(m => m.Data).Prepend(book).SelectMany(m => m["scenes"]?.AsArray() ?? [])
            .Single(s => s!["id"]!.ToString()==scene)!;
        var speaker=place["people"]![0]!;
        speaker["canConverse"]=true;
        var choice=place["actions"]!.AsArray().Single(a => a!["id"]!.ToString()==action)!;
        choice["account"]=JsonSerializer.SerializeToNode(new CharacterAccount(speaker["id"]!.ToString(),
            "the observation",claim,"observed") { HeardBy=[Viewer] },JsonSerializerOptions.Web);
        var package=StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(book),File.ReadAllBytes(Path.Combine(root,"world.json")),
            modules.Select(m => (m.Name,JsonSerializer.SerializeToUtf8Bytes(m.Data))).ToArray());
        var edition=new PublishedBook(package.Book,package.Guide,"check",new Dictionary<string,string>());
        var run=PreviewNavigation.Open(edition,package.StartReading());
        foreach (var step in route.Append(action))
            run=await PreviewNavigation.AdvanceAsync(edition,run,null,step,()=>null);
        var reopened=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        var result=await PreviewNavigation.AdvanceAsync(edition,reopened,null,"How do you know?",()=>null);
        Check.That(result.Moments[^1].Text.Contains("observed it myself") &&
            result.State.CharacterMemories.Count(m => m.Item==claim)==run.State.CharacterMemories.Count(m => m.Item==claim),
            $"{relative} answers an evidence question after reload without multiplying witnesses.");
    }
}
