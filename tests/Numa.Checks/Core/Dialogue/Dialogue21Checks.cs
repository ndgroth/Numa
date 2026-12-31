using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

internal static class Dialogue21Checks
{
    internal static async Task RunAsync()
    {
        await Corrections();
        Console.WriteLine("Passed delayed corrections, forwarded reports and prior decisions.");
    }

    private const string Clerk="clerk", Porter="porter", Topic="the sailing",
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
