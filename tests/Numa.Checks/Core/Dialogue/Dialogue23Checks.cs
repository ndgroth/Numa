using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;
using static Numa.Checks.Dialogue21Checks;

namespace Numa.Checks;

internal static class Dialogue23Checks
{
    private const string Viewer="protagonist", Listener="clerk", Other="porter", Topic="the departure";
    private const string Time="The boat sailed at eight.", Notice="I turn the ticket over.";
    private const string SearchTopic="the catch slot";

    internal static async Task RunAsync()
    {
        if (Program.IncludeGateChecks()) await Search();
        await Confidence();
        Console.WriteLine("Passed incomplete searches, witnessed access, conditional confidence and evidence of a breach.");
    }

    internal static async Task CandidateAsync(PublishedBook beacon)
    {
        const string below="the space below the tin", bea="bea-vale", tip="private-tip";
        bool Has(SavedRun run,string id)=>StoryEngine.Available(beacon.Book,run.State).Any(a=>a.Id==id);
        static string? Known(SavedRun run,string actor=Viewer)=>Correspondence.Confidence(run.State,tip,actor);
        static int Trust(SavedRun run)=>SocialDynamics.Attitude(run.State,Viewer,bea).Trust;
        var start=PreviewNavigation.Open(beacon,beacon.StartReading(null));
        var counter=await Play(beacon,start,"give-time");
        var behind=await Play(beacon,counter,"follow-bea");
        var hidden=await Play(beacon,behind,"leave-letter","go-back-for-tin");
        var empty=await Play(beacon,behind,"keep-letter","go-back-for-tin");
        var fast=await Play(beacon,hidden,"glance-below");
        var other=await Play(beacon,empty,"glance-below");
        Check.That(!Has(counter,tip) && !Has(fast,"put-tin-back") &&
            fast.State.Turns[^1].Passage==other.State.Turns[^1].Passage &&
            Inspection.Status(fast.State,Viewer,below)=="incomplete" &&
            Inspection.Status(other.State,Viewer,below)=="incomplete" &&
            KnowledgeHistory.Preferred(fast.State,Viewer,below)==null &&
            KnowledgeHistory.Preferred(other.State,Viewer,below)==null,
            "Neither a letter nor its absence can be inferred from the same partial view of the rail.");
        var found=await Play(beacon,Reload(fast),"search-below");
        var missing=await Play(beacon,Reload(other),"search-below");
        var moved=await Play(beacon,missing,"put-tin-back");
        Check.That(Inspection.Status(found.State,Viewer,below)=="found" &&
            Inspection.Status(missing.State,Viewer,below)=="absent" &&
            found.State.Minute==fast.State.Minute+3 && found.Moments[^1].Text.Contains("envelope") &&
            Has(found,"put-tin-back") && Inspection.Status(moved.State,Viewer,below)=="stale" &&
            !Has(moved,"put-tin-back") && Has(await Play(beacon,moved,"search-below"),"put-tin-back"),
            "A complete inspection of the tin settles the question until it moves.");

        var terms=await Play(beacon,counter,"ask-about-tin","read-fare-time",tip,"follow-bea","read-private-tip");
        Check.That(Known(terms,bea)==null && !Has(terms,"promise-privacy"),
            "Opening the ticket alone does not establish a promise.");
        var received=await Play(beacon,terms,"understand-private-tip");
        var declined=await Play(beacon,received,"decline-privacy","keep-letter","read-decline-privacy",
            "understand-decline-privacy","go-back-for-tin");
        Check.That(Known(declined)=="declined" && !Has(declined,"check-privacy"),
            "An express refusal leaves no agreement for Kit to rely on.");
        var accepted=Reload(await Play(beacon,received,"promise-privacy"));
        foreach (var (filing,outcome,delta) in new[] { ("file-ordinary","honoured",0),
            ("file-credit","exploited",-1),("file-dispute","betrayed",-2) })
        {
            var filed=await Play(beacon,accepted,filing);
            Check.That(Known(filed,bea)==outcome && Known(filed)=="pending" && !Has(filed,"file-ordinary"),
                $"Bea decides how to handle the confidence for {filing}.");
            var waiting=Reload(await Play(beacon,filed,"keep-letter","read-promise-privacy",
                "understand-promise-privacy","go-back-for-tin"));
            Check.That(Known(waiting)=="accepted" && Has(waiting,"check-privacy") && Trust(waiting)==Trust(accepted),
                "The returned agreement does not tell Kit what Bea entered on the sheet.");
            var proof=await Play(beacon,waiting,"check-privacy");
            Check.That(Known(proof)==(delta==0 ? "accepted" : outcome) && Trust(proof)==Trust(waiting)+delta &&
                proof.State.SocialHistory.Count(s=>s.ActorId==Viewer && s.SubjectId==bea &&
                    s.Kind=="confidence-discovered" && s.Key==tip)==(delta==0 ? 0 : 1),
                $"Only the public copy supplies the observable consequence of {filing}.");
        }
        Console.WriteLine("Passed the staged tin searches and all three outcomes of Bea’s confidence agreement.");
    }

    private static async Task Search()
    {
        var book=Edition("gold-rush",Program.GoldRushEdition,scenes=>
        {
            var gate=scenes["gate-lesson"];
            var options=gate["actions"]!.AsArray();
            var policy=new InspectionSearch(2,"The back of the slot is still unchecked.")
                { ValidForMinutes=8,AccessActions=["touch-slot"] };
            void Add(string id,string label,int minutes,InspectionSearch search) =>
                options.Add(Node(new StoryAction { Id=id,Label=label,Passage="I check the catch.",Minutes=minutes,
                    Inspection=new("globe-key","A key lies in the slot.","The slot is empty.")
                    { Topic=SearchTopic,Search=search } }));
            Add("glance-slot","Glance into the slot",1,policy);
            Add("study-slot","Examine the entire slot",2,policy);
            Add("blocked-slot","Look behind the plate",2,policy with { AccessFact="failed-lock" });
            Add("busy-slot","Check the slot while distracted",2,policy with { DistractionFact="rate" });
            Add("skilled-slot","Try the specialist check",2,policy with { Ability="Read the maker’s marks" });
            options.Add(Node(new StoryAction { Id="touch-slot",Label="Reach into the slot",Passage="I move the catch." }));
            options.Add(Node(new StoryAction { Id="trust-slot",Label="Rely on the last check",Passage="I put my hand down.",
                KnowledgeRequires=new(SearchTopic,"current") }));
        },23);
        var start=await Play(book,PreviewNavigation.Open(book,book.StartReading(null)),
            "open-gate","take-room","learn-the-gate");
        var absent=start.State with { Facts=start.State.Facts.Where(f=>f!="globe-key").ToList() };
        var present=absent with { Facts=[..absent.Facts,"globe-key"] };
        var busy=present with { Facts=present.Facts.Append("rate").Distinct().ToList() };
        Reading Apply(Reading state,string id)=>StoryEngine.Apply(book.Book,state,id);
        bool Eligible(Reading state)=>StoryEngine.Available(book.Book,state).Any(a=>a.Id=="trust-slot");
        static string? Reason(Reading state)=>state.CharacterMemories.FindLast(m=>m.Search!=null)?.Search!.Limitation;
        var glance=Apply(absent,"glance-slot");
        Check.That(Reason(glance)=="time" && !Eligible(glance) &&
            Inspection.Status(glance,Viewer,SearchTopic)=="incomplete" &&
            SocialDynamics.Visible(book.Book,book.Scene("gate-lesson"),glance).Any(line=>line.Contains("more time needed")) &&
            glance.Turns[^1].Passage==Apply(present,"glance-slot").Turns[^1].Passage &&
            KnowledgeHistory.Preferred(glance,Viewer,SearchTopic)==null,
            "The same quick search establishes neither presence nor absence.");
        var dark=absent with { Environment=new("Night","The light goes out.","It grows dark.",null,null,absent.Revision)
            { Kind="dark" } };
        Check.That(Reason(Apply(dark,"study-slot"))=="light" && Reason(Apply(absent,"blocked-slot"))=="access" &&
            Reason(Apply(busy,"busy-slot"))=="attention" && Reason(Apply(absent,"skilled-slot"))=="ability",
            "Lighting, access, attention and ability can independently limit a search.");
        var full=Apply(glance,"study-slot");
        var reopened=Apply(full,"touch-slot");
        Check.That(Inspection.Status(full,Viewer,SearchTopic)=="absent" && Eligible(full) &&
            Inspection.Status(Apply(present,"study-slot"),Viewer,SearchTopic)=="found" &&
            !Eligible(full with { Minute=full.Minute+8 }) && !Eligible(reopened) &&
            Inspection.Status(reopened,Viewer,SearchTopic)=="stale" && Eligible(Apply(reopened,"study-slot")),
            "An exhaustive search has evidentiary value until expiry or known access. Checking again restores it.");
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
