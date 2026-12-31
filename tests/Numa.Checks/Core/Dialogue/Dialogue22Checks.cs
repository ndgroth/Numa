using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;
using static Numa.Checks.Dialogue21Checks;

namespace Numa.Checks;

internal static class Dialogue22Checks
{
    private const string Viewer="protagonist", Listener="clerk", Sailing="the sailing";
    private const string Correct="The ferry left at 08:06.", Mistaken="The ferry left at 08:16.";

    internal static async Task RunAsync()
    {
        await Repair();
        Console.WriteLine("Passed mistaken read-back, clarification and confirmation of corrected information.");
    }

    internal static PublishedBook Office()
    {
        var counter=new List<StoryAction> { new() { Id="to-desk",Label="Go to the desk",Passage="I turn away.",To="desk" } };
        var desk=new List<StoryAction> { new() { Id="return-counter",Label="Go back to the counter",Passage="I look up.",To="counter" } };
        void Message(string id,string sender,string text,string? response=null,string? source=null)
        {
            var from=sender==Viewer ? counter : desk;
            var to=sender==Viewer ? desk : counter;
            var passage="I write a note. "+text;
            var operation=new MessageOperation(id,source==null ? "send":"answer",passage)
            {
                RecipientId=sender==Viewer ? Listener : Viewer,Text=text,Topic=Sailing,Intent="information",Channel="text",
                SourceId=source,Acknowledgement=response,
                MisunderstoodAs=source==null ? Mistaken : null,ReadReceipt=true
            };
            from.Add(new StoryAction { Id=id,Label="Send "+id,Passage=passage,Message=operation });
            foreach (string stage in new[] { "read","understand" })
                to.Add(new StoryAction { Id=stage+"-"+id,Label=stage+" "+id,Passage="I check the line.",
                    Message=new(id,stage,"I check the line.") });
        }
        Message("clock-note",Viewer,Correct);
        Message("echo",Listener,"{statement}","repeat","clock-note");
        Message("clarification",Viewer,"{statement}","clarify","echo");
        Message("confirmation",Listener,"{statement}","repeat","clarification");
        Message("acted",Listener,"I used the corrected time.","acted","clarification");
        foreach (var (id,text) in new[] { ("use-early",Correct), ("use-late",Mistaken) })
            desk.Add(new StoryAction { Id=id,Label="Write down "+id,Passage="I fill in the form.",
                BeliefRequires=new(Listener,Sailing,text) });
        counter.Add(new StoryAction
        {
            Id="mark-error",Label="Underline the mistaken time",Passage="I underline the time.",
            MessageRequires=new("clock-note","answered") { Acknowledgement="misunderstood" }
        });
        var book=new BookEdition
        {
            Id="readback",Edition="1.0",FormatVersion=22,Title="The message",Description=Correct,
            Author="Fixture",Cover="cover.png",StartScene="counter",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Scenes=[
                new() { Id="counter",Title="Counter",Location="Landing",ViewpointName="Tay",
                    Passage="I check the boarding time.",Actions=counter },
                new() { Id="desk",Title="Desk",Location="Office",ViewpointId=Listener,ViewpointName="Ivy",
                    Passage="I check the messages.",Actions=desk }
            ]
        };
        book.Validate();
        return new(book,new(),"readback",new Dictionary<string,string>());
    }

    private static async Task Repair()
    {
        var book=Office();
        bool Has(SavedRun s,string id)=>StoryEngine.Available(book.Book,s.State).Any(a=>a.Id==id);
        static string? Known(SavedRun s)=>Correspondence.Acknowledgement(s.State,"clock-note",Viewer);
        var opened=await Play(book,PreviewNavigation.Open(book,book.StartReading(null)),"clock-note","to-desk","read-clock-note");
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
            var fixedTime=Reload(await Play(book,learned,"clarification","to-desk","read-clarification","understand-clarification"));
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
