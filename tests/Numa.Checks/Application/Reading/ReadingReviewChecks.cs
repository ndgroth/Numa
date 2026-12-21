using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingReviewChecks
{
    private static PublishedBook Edition()
    {
        var book = SocialDynamicsChecks.Edition(23);
        book.Validate();
        return new(book, new WorldGuide(), "checks", new Dictionary<string,string>());
    }

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(state))!;

    private static async Task<string> Ask(PublishedBook edition, Reading state, string question)
    {
        var start = PreviewNavigation.Open(edition, Reload(state));
        var result = await PreviewNavigation.AdvanceAsync(edition, start, null, question, () => null);
        Check.That(result.State.Minute == state.Minute && result.State.Turns[^1].ActionId == CharacterRecall.ActionId,
            $"review is a recall without elapsed story time for {question}");
        return result.Moments[^1].Text;
    }

    private static SocialChange Agreement(int origin, string debtor, string terms, int? due, string status = "accepted",
        bool privateUpdate = false) =>
        new(0, "chamber", $"agreement-{origin}", debtor, debtor == "ori" ? "vela" : "ori", "agreement")
        {
            Promise = new(origin, debtor, debtor == "ori" ? "vela" : "ori", terms, due, status)
                { Audience = privateUpdate ? ["vela"] : ["ori","vela"] }
        };

    internal static async Task RunAsync()
    {
        PromiseVisibilityChecks.Run();
        var edition = Edition();
        var start = StoryEngine.Start(edition.Book) with { Minute = 12 };
        var state = start with { SocialHistory = [
            Agreement(1,"ori","Carry the parcels",23), Agreement(2,"vela","Open the gate",16),
            Agreement(3,"ori","Lock the hall",18,"countered"), Agreement(4,"ori","Count the chairs",10,"overdue"),
            Agreement(5,"vela","Collect the stamps",14,"claimed"), Agreement(6,"vela","Check the lock",18,"disputed"),
            Agreement(7,"ori","Old wording",30), Agreement(7,"ori","Old wording",30,"fulfilled"),
            Agreement(8,"ori","Private arrangement",40,privateUpdate:true), Agreement(9,"ori","File the return",12),
            Agreement(2,"vela","Offstage outcome",16,"fulfilled",true),
            new(0,"chamber","rota","ori","tam","team")
            { Team = new("rota","watch","tam","ori","Ring the bell","accepted") { Deadline=15 } },
            new(0,"chamber","rota","tam","ori","team")
            { Team = new("rota","watch","tam","ori","Different instructions","completed") }
        ] };
        var mine = await Ask(edition,state,"What did I promise?");
        var theirs = await Ask(edition,state,"Who owes me?");
        var offers = await Ask(edition,state,"Which offers are still open?");
        var late = await Ask(edition,state,"What's overdue?");
        var claims = await Ask(edition,state,"What needs confirmation?");
        Check.That(mine.Contains("due now") && mine.IndexOf("File the return") < mine.IndexOf("Carry the parcels") &&
            !mine.Contains("Old wording") && !mine.Contains("Private") && !mine.Contains("Open the gate"),
            "own commitments are ordered by deadline, with replaced and private terms excluded");
        Check.That(theirs.Contains("Open the gate") && theirs.Contains("Vela") && !theirs.Contains("Offstage") &&
            theirs.Contains("Ring the bell") && !theirs.Contains("Different instructions") && !theirs.Contains("parcels"),
            "an unwitnessed completion cannot rewrite a creditor's understanding of a promise or a team assignment");
        Check.That(offers.Contains("counteroffer pending") && !offers.Contains("accepted") &&
            late.Contains("2 min past deadline") && !late.Contains("File the return"),
            "pending proposals and overdue commitments are distinct at the exact deadline");
        Check.That(claims.Contains("completion reported, unconfirmed") && claims.Contains("completion disputed") &&
            !claims.Contains("Offstage"), "claims and disputes do not become verified outcomes");
        var disputed = await Ask(edition,state,"Which promises are disputed?");
        Check.That(disputed.Contains("Check the lock") && !disputed.Contains("Collect the stamps"),
            "a request for disputes excludes unchallenged claims");
        Console.WriteLine("Passed five commitment reviews and viewpoint-safe deadlines.");
        await Mail(edition,start);
        await Questions(edition,start);
    }

    private static async Task Mail(PublishedBook edition, Reading start)
    {
        static SocialChange Receipt(MessageRecord message, string actor = "ori") =>
            new(0,"chamber",message.Id,actor,actor == message.Sender ? message.Recipient : message.Sender,"message")
                { Message=message };
        var draft = new MessageRecord("draft","ori","vela","letter","meeting","First version",null,"drafted");
        var sent = draft with { Id="parcel", SenderStatus="sent", Text="Did it arrive?", ReplyDeadline=12 };
        var read = new MessageRecord("read","tam","ori","text","arrival","At noon.",null,"delivered","understood")
            { MisunderstoodAs="At night." };
        var unread = read with { Id="new", Text="A sealed report", MisunderstoodAs=null, RecipientStatus="delivered" };
        var state = start with { SocialHistory = [
            Receipt(draft), Receipt(draft with { Text="Latest version" }), Receipt(draft with { Id="discard" }),
            Receipt(draft with { Id="discard", SenderStatus="abandoned" }), Receipt(sent),
            Receipt(sent with { SenderStatus="delivered", RecipientStatus="understood" },"vela"),
            Receipt(read), Receipt(read with { RecipientStatus="answered" }), Receipt(unread),
            Receipt(unread with { Id="notmine", Recipient="vela" },"vela"),
            Receipt(unread with { Id="intransit", RecipientStatus=null },"tam"),
            Receipt(unread with { Id="opened", RecipientStatus="read" }) ] };
        var drafts = await Ask(edition,state,"What drafts do I have?");
        var outgoing = await Ask(edition,state,"What did I send?");
        var incoming = await Ask(edition,state,"What messages have I received?");
        var count = await Ask(edition,state,"How many unread messages do I have?");
        var late = await Ask(edition,state,"Which replies are overdue?");
        Check.That(drafts.Contains("Latest version") && !drafts.Contains("First version") && !drafts.Contains("arrive"),
            "revised, abandoned and transmitted drafts stay distinct");
        Check.That(outgoing.Contains("Did it arrive?") && !outgoing.Contains("understood") && late.Contains("unanswered") &&
            !(await Ask(edition,state with { Minute=11 },"Which replies are overdue?")).Contains("arrive"),
            "sent mail uses the sender's receipts and the precise reply deadline");
        Check.That(count.Contains("one unread") && !count.Contains("sealed") && incoming.Contains("At night.") &&
            !incoming.Contains("At noon.") && !incoming.Contains("sealed"), "delivery is separate from the recipient's interpretation");
        var mail = Correspondence.Review(edition.Book,edition.Book.Scenes[0],state).ToArray();
        Check.That(Correspondence.Unread(state,"ori") == 1 && mail.Length == 3 && mail.Any(m => m.Status == "unanswered") &&
            mail.Single(m => m.Direction == "Received").Text == "At night.", "mail summaries reflect the recipient's interpretation");
        Console.WriteLine("Passed five mail reviews including private delivery, revisions and reply deadlines.");
        await Notebook(state);
    }

    private static async Task Notebook(Reading state)
    {
        var temp = Directory.CreateTempSubdirectory("numa-review-");
        try
        {
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,SocialDynamicsChecks.Edition(23));
            var edition = catalog.Current(state.BookId);
            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menus) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,store,new TestIdentity("review"),writer,menus);
            var snapshot = state with { SocialHistory = [..state.SocialHistory, Agreement(1,"ori","Sort the records",20),
                Agreement(2,"vela","Collect the files",21), Agreement(3,"ori","Send the invitation",26,"offered"),
                new(0,"chamber","the bells","ori","tam","question") { Detail="when", Response="deferred" }] };
            await store.WriteAsync("review",edition,PreviewNavigation.Open(edition,snapshot),null);
            var view = await reader.GetAsync(snapshot.Id);
            var notes = view.Notes!.Value;
            Check.That(notes.Unread == 1 && notes.Mail.Count == 3 && notes.Outstanding.Count == 3 &&
                notes.AwaitingReply.Single().Person == "Tam" && notes.ToAnswer.Count == 0 &&
                notes.People.Any(p => p.Name == "Tam"), "the saved reader projects the right person, tasks and inbox");
            Check.That(notes.Mail.Count(m => m.Matches(" VeLA ","Sent")) == 1 &&
                notes.Mail.Count(m => m.Matches("unanswered","")) == 1 &&
                notes.Mail.Count(m => m.Matches("NIGHT","Received")) == 1 &&
                !notes.Mail.Any(m => m.Matches("sealed","") || m.Matches("noon","")),
                "mail search respects direction, known status, recipient wording and unread text");

            await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
            await using var renderer = new HtmlRenderer(services,services.GetRequiredService<ILoggerFactory>());
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var calendar = await renderer.RenderComponentAsync<CommitmentList>(ParameterView.FromDictionary(
                    new Dictionary<string,object?> { [nameof(CommitmentList.Notes)]=notes }));
                var html = calendar.ToHtmlString();
                Check.That(html.Contains("Your commitments") && html.Contains("Promised to you") &&
                    html.Contains("Pending offers") && html.Contains("8 min left"), "the calendar separates the two parties and offers");
                RenderFragment<WrittenRecord> item = record => b => b.AddContent(0,record.Text);
                var mailbox = await renderer.RenderComponentAsync<ReaderMail>(ParameterView.FromDictionary(
                    new Dictionary<string,object?> { [nameof(ReaderMail.Entries)]=notes.Mail, [nameof(ReaderMail.Item)]=item,
                        [nameof(ReaderMail.Unread)]=notes.Unread, [nameof(ReaderMail.Older)]=true }));
                var mail = mailbox.ToHtmlString();
                Check.That(mail.Contains("Search correspondence") && mail.Contains("1 unread message") &&
                    mail.Contains("3 results") && mail.Contains("Latest version") && mail.Contains("Include older passages") &&
                    !mail.Contains("sealed") && !mail.Contains("At noon."), "the rendered mailbox is searchable without leaking unread content");
            });
            Check.That((await reader.GetAsync(snapshot.Id)).Revision == view.Revision && provider.Calls == 0,
                "opening the notebook needs no provider and changes no turn");
            Console.WriteLine("Passed notebook reload, personal reminders, calendar groups, mail filtering and rendered privacy checks.");
        }
        finally { temp.Delete(true); }
    }

    private static async Task Questions(PublishedBook edition, Reading start)
    {
        var learned = StoryEngine.Apply(edition.Book,start,"study");
        var scene = edition.Book.Scenes[0];
        var asked = CharacterDialogue.Speak(edition.Book,learned,"vela","Which flag?",null,"speech:High").State;
        var exchange = SocialDynamics.ReviewQuestions(edition.Book,scene,Reload(asked)).Single();
        Check.That(!exchange.Open && exchange.Status == "answered" && exchange.Person == "Vela",
            "an actual spoken question and its authored answer survive reload");

        SocialChange Question(string subject, string topic, string form, string status) =>
            new(learned.Revision,scene.Id,topic,"ori",subject,"question") { Response=status, Detail=form };
        var incoming = new SocialChange(learned.Revision,scene.Id,"private motive","tam","ori","inquiry")
            { Inquiry=new("private-rule",learned.Revision,"Can you help me?"), Response="pending" };
        var outgoing = Question("vela","the notice","where","partial");
        var state = learned with
        {
            SocialHistory = [..learned.SocialHistory, outgoing,
                Question("vela","the notice","when","deferred"), Question("tam","the notice","where","pending"),
                Question("tam","the bells","why","evaded"), incoming,
                incoming with { ActorId="rex", Key="other private motive", Inquiry=new("unheard",learned.Revision,"Who saw the note?") }],
            CharacterMemories = [..learned.CharacterMemories,
                new("ori","tam","heard-from","Can you help me?",scene.Id,learned.Revision,"Tam")]
        };
        var owe = await Ask(edition,state,"Who is waiting for my answer?");
        var open = await Ask(edition,state,"What questions are still open?");
        var partial = await Ask(edition,state,"Which answers were incomplete?");
        var deferred = await Ask(edition,state,"Who deferred a reply?");
        Check.That(owe.Contains("Can you help me?") && !owe.Contains("private") && !owe.Contains("Who saw"),
            "incoming reminders only quote the words heard and never include a motive or unheard question");
        Check.That(open.Contains("Question sidestepped") && open.Contains("Partial answer") && !open.Contains("Can you help") &&
            partial.Contains("where") && !partial.Contains("when") && deferred.Contains("when") && !deferred.Contains("where"),
            "pending, evaded, partial and deferred replies retain the original form and direction");
        var resolved = Reload(state with { SocialHistory = [..state.SocialHistory, outgoing with { Response="answered" },
            incoming with { Response="answered" }] });
        var remaining = await Ask(edition,resolved,"Which questions are unanswered?");
        var done = await Ask(edition,resolved,"Which questions were answered?");
        Check.That(remaining.Contains("Tam") && remaining.Contains("when") && !remaining.Contains("Partial answer") &&
            done.Contains("Vela") && done.Contains("where") && !done.Contains("Tam") &&
            !(await Ask(edition,resolved,"Who is waiting for my answer?")).Contains("Can you help") &&
            (await Ask(edition,state,"Which answers were incomplete?")).Contains("where"),
            "resolution closes one question on one branch without erasing another form, speaker or earlier save");
        Console.WriteLine("Passed five conversation reviews including follow-ups, heard questions and independent branches.");
    }
}
