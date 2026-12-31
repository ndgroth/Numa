using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;
using static Numa.Checks.Dialogue21Checks;

namespace Numa.Checks;

internal static class Dialogue23Checks
{
    private const string Viewer="protagonist", Listener="clerk", Other="porter", Topic="the departure";
    private const string Time="The boat sailed at eight.", Notice="I turn the ticket over.";

    internal static async Task RunAsync()
    {
        await Confidence();
        Console.WriteLine("Passed witnessed access, conditional confidence and evidence of a breach.");
    }

    internal static PublishedBook Office()
    {
        static StoryAction Send(string id,MessageOperation message)=>new()
            { Id=id,Label="Send "+id,Passage=Notice+" "+message.Text,Message=message };
        static StoryAction Read(string id,bool interpret=false)=>new()
        {
            Id=(interpret ? "read-" : "open-")+id, Label=(interpret ? "Read " : "Open ")+id,
            Passage=Notice,Message=new(id,interpret ? "understand" : "read",Notice)
        };
        static StoryAction Answer(string id,string text)=>Send(id,new(id,"answer",Notice)
            { SourceId="tip",RecipientId=Viewer,Channel="text",Topic=Topic,Text=text,Confidence=id });
        static StoryAction Move(string id,string to)=>new() { Id=id,Label="Go to "+to,Passage="I turn back.",To=to };
        static StoryAction Forward(string id,string source,string target,string? disclosure=null) =>
            Send(id,new(id,"forward",Notice) { RecipientId=target,Channel="text",SourceId=source,Confidence=disclosure });
        var model=new BookEdition
        {
            Id="timetable",Edition="1.0",FormatVersion=23,Title="The crossing",Description=Time,
            Author="Writer",Cover="cover.png",StartScene="ticket",IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
            Facts=[new() { Id="token",Label="A token.",Kind="event" }],
            Scenes=[
                new() { Id="ticket",Title="Ticket",Location="Landing",ViewpointName="Tay",
                    Passage="I check my watch.",Actions=[
                        new() { Id="inspect-drawer",Label="Search the drawer",Passage=Notice,Minutes=2,
                            Inspection=new("token","There is a token.","The drawer is empty.")
                            { Topic="the drawer",Search=new(2,"I cannot tell.") { AccessActions=["shift-drawer","hidden-access"] } } },
                        Send("tip",new("tip","send",Notice)
                            { Topic=Topic,Text=Time,RecipientId=Listener,Channel="text",Confidence="anonymous" }),
                        Read("accept"),Read("accept",true),Read("decline"),Read("decline",true),
                        Read("returned"),Read("returned",true),Read("round-trip"),Read("round-trip",true),
                        Read("plain-copy"),Read("plain-copy",true),
                        new() { Id="check-log",Label="Inspect the published log",Passage=Notice,
                            Discretion=new("tip","inspect","There is no signature.","Ren claims the credit.","My name appears in the log.") },
                        new() { Id="confront",Label="Confront the clerk",Passage="I point to my name.",
                            MessageRequires=new("tip","answered") { Confidence="betrayed" } },
                        Move("to-desk","desk")] },
                new() { Id="desk",Title="Desk",Location="Landing",ViewpointId=Listener,ViewpointName="Ren",
                    Passage="I look down.",People=[new() { Id=Viewer,Name="Tay",SubjectName="Ren",ObservesActions=true },
                        new() { Id=Other,Name="Pat",SubjectName="Ren",CanConverse=true }],
                    Actions=[Read("tip"),Read("tip",true),Answer("accept","I agree."),Answer("decline","I refuse."),
                        new() { Id="shift-drawer",Label="Pull the drawer",Passage=Notice,WitnessSummary="Ren opens the drawer." },
                        new() { Id="hidden-access",Label="Check the drawer privately",Passage=Notice },
                        new() { Id="post",Label="Enter the time in the log",Passage=Notice,
                            Discretion=new("tip","decide","I leave it unsigned.","I claim the credit.","I include the name.") { Temptation=2 } },
                        Forward("relay","tip",Other,"anonymous"),Forward("expose","tip",Other,"betray"),
                        Move("to-ticket","ticket"),Move("to-quay","quay")] },
                new() { Id="quay",Title="Quay",Location="Landing",ViewpointId=Other,ViewpointName="Pat",
                    Passage="I lift the phone.", Actions=[Read("relay"),Read("relay",true),Read("expose"),Read("expose",true),
                        Forward("returned","expose",Viewer), Forward("relay-again","expose","pilot"),
                        Forward("plain-copy","relay",Viewer), Move("to-boat","boat"), Move("back-ticket","ticket")] },
                new() { Id="boat",Title="Boat",Location="Landing",ViewpointId="pilot",ViewpointName="Sal",
                    Passage="I fold the chart.", Actions=[Read("relay-again"),Read("relay-again",true),
                        Forward("round-trip","relay-again",Viewer),Move("return-ticket","ticket")] }
            ]
        };
        return new(model,new WorldGuide(),"check",new Dictionary<string,string>());
    }

    private static async Task Confidence()
    {
        var book=Office();
        var opening=PreviewNavigation.Open(book,StoryEngine.Start(book.Book));
        var pending=await Play(book,opening,"inspect-drawer","tip","to-desk","open-tip","read-tip");
        bool Has(SavedRun run,string id)=>StoryEngine.Available(book.Book,run.State).Any(a=>a.Id==id);
        static string? Known(SavedRun run,string actor=Viewer)=>Correspondence.Confidence(run.State,"tip",actor);
        var seen=await Play(book,pending,"shift-drawer");
        var unseen=await Play(book,pending,"hidden-access");
        Check.That(Inspection.Status(seen.State,Viewer,"the drawer")=="stale" &&
            Inspection.Status(unseen.State,Viewer,"the drawer")=="absent",
            "A different viewpoint's access invalidates a search only with evidence.");
        Check.That(!Has(pending,"relay") && !Has(pending,"post") &&
            StoryEngine.Available(book.Book,pending.State).All(a=>a.Account?.Text!=Time) &&
            Known(pending,Other)==null,"A confidence never becomes an automatic report or an assumed agreement.");
        var declined=await Play(book,pending,"decline","to-ticket","open-decline","read-decline");
        Check.That(Known(declined)=="declined" && !Has(declined,"check-log"),"A recipient can decline the condition.");
        var agreed=Reload(await Play(book,pending,"accept"));
        Check.That(Known(agreed)=="pending" && Known(agreed,Listener)=="accepted","The sender awaits the actual reply.");
        var forgotten=agreed with { State=agreed.State with { CharacterMemories=agreed.State.CharacterMemories
            .Where(m=>m.CharacterId!=Listener || m.EvidenceSource!="message/tip").ToList() } };
        Check.That(!Has(forgotten,"relay") && !Has(forgotten,"expose") && Has(agreed,"relay"),
            "An absent sender attribution cannot be replaced with a name from behind the viewpoint.");
        var tip=agreed.State.CharacterMemories.Single(m=>m.CharacterId==Listener && m.EvidenceSource=="message/tip");
        SavedRun Corrected(int minute) => agreed with { State=agreed.State with
        {
            CharacterMemories=[..agreed.State.CharacterMemories,tip with
                { Kind="account-correction", Item="The boat sailed at seven.", EvidenceVersion=1,ReceivedAt=minute }]
        } };
        Check.That(!Has(Corrected(agreed.State.Minute),"post") && !Has(Corrected(agreed.State.Minute),"relay") &&
            Has(Corrected(agreed.State.Minute+1),"post") && Has(Corrected(agreed.State.Minute+1),"relay"),
            "An understood correction retires the tip for a local decision and relay only when it reaches the confidant.");
        var anonymous=await Play(book,agreed,"relay","to-quay","open-relay","read-relay");
        Check.That(KnowledgeHistory.Preferred(anonymous.State,Other,Topic)?.Item==Time &&
            !anonymous.Moments[^1].Text.Contains("Tay") && Known(anonymous,Listener)=="honoured",
            "An anonymous relay shares the information without its source.");
        var plain=await Play(book,anonymous,"plain-copy","back-ticket","open-accept","read-accept","open-plain-copy","read-plain-copy");
        Check.That(Known(plain)=="accepted" && !Has(plain,"confront"),
            "An unsigned copy returning to the sender provides no evidence of a breach.");
        var forwarded=await Play(book,agreed,"expose","to-quay","open-expose","read-expose","returned","back-ticket");
        var disclosed=await Play(book,forwarded,"open-accept","read-accept","check-log","open-returned");
        Check.That(!Has(disclosed,"confront") && Has(await Play(book,disclosed,"read-returned"),"confront"),
            "A returned copy exposes the breach only when seen and understood.");
        var proofFirst=await Play(book,forwarded,"open-returned","read-returned");
        Check.That(!Has(proofFirst,"confront") && Has(await Play(book,proofFirst,"open-accept","read-accept"),"confront"),
            "An earlier signed copy first becomes a breach when the promise is known.");
        var routed=Reload(await Play(book,agreed,"expose","to-quay","open-expose","read-expose","relay-again",
            "to-boat","open-relay-again","read-relay-again","round-trip","return-ticket","open-round-trip","read-round-trip"));
        var recognised=await Play(book,routed,"open-accept","read-accept");
        Check.That(Known(routed)=="pending" && Has(recognised,"confront") &&
            SocialDynamics.Attitude(recognised.State,Viewer,Listener).Trust==-2 &&
            SocialDynamics.Attitude(recognised.State,Viewer,"pilot").Trust==0,
            "An intact signed copy can return through several people. Attribute the original betrayal only once.");
        foreach (var (standing,status) in new[] { (new SocialAttitude(Trust:2),"honoured"),
            (new SocialAttitude(),"exploited"),(new SocialAttitude(Suspicion:2),"betrayed") })
        {
            var prior=agreed with { State=agreed.State with { SocialHistory=[..agreed.State.SocialHistory,
                new(agreed.State.Revision,"desk",Topic,Listener,Viewer,"reaction") { Attitude=standing }] } };
            var waiting=Reload(await Play(book,prior,"post","to-ticket","open-accept","read-accept"));
            Check.That(Known(waiting)=="accepted" && Known(waiting,Listener)==status && !Has(waiting,"confront") &&
                SocialDynamics.Attitude(waiting.State,Viewer,Listener).Trust==0,
                "The sender cannot see the confidant’s independent decision.");
            var proof=await Play(book,waiting,"check-log");
            Check.That(Has(proof,"confront")==(status=="betrayed") &&
                SocialDynamics.Attitude(proof.State,Viewer,Listener).Trust==(status=="betrayed" ? -2 : status=="exploited" ? -1 : 0),
                "Only discoverable evidence changes trust.");
        }
    }
}
