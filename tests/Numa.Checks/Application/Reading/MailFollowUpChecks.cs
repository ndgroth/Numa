using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Components.Pages;
using Numa.Web.Services;
using static Numa.Checks.Dialogue21Checks;

namespace Numa.Checks;

internal static class MailFollowUpChecks
{
    internal static async Task RunAsync()
    {
        await Deadlines();
        await ReadBack();
        await Confidentiality();
        Console.WriteLine("Passed letter deadlines, linked replies, read-backs, corrected information and confidentiality.");
    }

    private static async Task<string> Ask(PublishedBook edition, SavedRun reading, string question)
    {
        var result = await Play(edition,Reload(reading),question);
        Check.That(result.State.Minute == reading.State.Minute &&
            result.State.Turns[^1].ActionId == CharacterRecall.ActionId, $"No story time spent on {question}");
        return result.Moments[^1].Text;
    }

    private static async Task Deadlines()
    {
        var temp = Directory.CreateTempSubdirectory("numa-mail-");
        try
        {
            var book = SocialDynamicsChecks.Edition(23);
            var catalog = await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            var edition = catalog.Current(book.Id);
            var state = StoryEngine.Start(edition.Book) with { Minute=12 };
            foreach (var (id,due,status) in new[] { ("quay",12,"read"), ("ferry",9,"delivered"),
                ("pier",15,"delivered"), ("arch",11,"answered") })
            {
                var sent = new MessageRecord(id,"ori","vela","letter","meeting",$"Meet at the {id}?",null,"sent")
                    { ReplyDeadline=due };
                state.SocialHistory.Add(new(0,"chamber",id,"ori","vela","message") { Message=sent });
                state.SocialHistory.Add(new(0,"chamber",id,"vela","ori","message")
                    { Message=sent with { SenderStatus=status, RecipientStatus="understood" } });
            }
            var note = new MessageRecord("window","tam","ori","text","access","The side door is open.",
                null,"delivered","understood") { ValidUntil=12 };
            state.SocialHistory.Add(new(0,"chamber","window","ori","tam","message") { Message=note });
            var saved = PreviewNavigation.Open(edition,state);
            var dueNow = await Ask(edition,saved,"Which replies am I waiting for?");
            Check.That(dueNow.Contains("Reply overdue by 3 min") && dueNow.Contains("Reply due now") &&
                dueNow.Contains("Reply due in 3 min") && !dueNow.Contains("arch") &&
                dueNow.IndexOf("ferry",StringComparison.Ordinal) < dueNow.IndexOf("quay",StringComparison.Ordinal),
                "Only unresolved deadlines return, in time order, including the exact deadline.");
            var next = await Ask(edition,saved,"When is my next reply due?");
            Check.That(next.Contains("quay") && !next.Contains("ferry") && !next.Contains("pier"),
                "The next reply excludes past deadlines and later letters.");
            Check.That((await Ask(edition,saved,"Which messages have expired?")).Contains("side door") &&
                !Correspondence.Review(edition.Book,edition.Book.Scenes[0],state with { Minute=11 })
                    .Any(m => m.FollowUps.Any(f => f.Kind == MailFollowUpKind.Expired)),
                "An expired message retains its wording without changing the earlier reading.");

            var store = new MemoryStore();
            using var provider = new ProviderStub();
            using var http = new HttpClient(provider);
            var (writer,menus) = ProviderStub.Services(http,false);
            var reader = new ReaderLibrary(catalog,store,new TestIdentity("mail"),writer,menus);
            await store.WriteAsync("mail",edition,saved,null);
            var notes = (await reader.GetAsync(state.Id)).Notes!.Value;
            var ordered = new CorrespondenceBrowser { DeadlinesFirst = true }.Results(notes.Mail, state.Minute);
            Check.That(ordered.Select(m => m.ReplyDeadline).SequenceEqual(new int?[] { 9, 12, 15, null, null }) &&
                ordered.Single(m => m.Text.Contains("arch")).ReplyDeadline == null,
                "restore only outstanding reply deadlines and leave answered mail out of the deadline queue");
            Check.That(notes.Mail.Count(m => m.Matches("due","Sent",MailFollowUpKind.AwaitingReply)) == 3 &&
                notes.Mail.Single(m => m.Matches("expired","Received",MailFollowUpKind.Expired)).Text == note.Text &&
                !notes.Mail.Any(m => m.Matches("","Received",MailFollowUpKind.AwaitingReply)) && provider.Calls == 0,
                "Filtering a restored notebook combines the follow-up, direction and wording.");
            await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
            await using var renderer = new HtmlRenderer(services,services.GetRequiredService<ILoggerFactory>());
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                RenderFragment<WrittenRecord> item = record => b => b.AddContent(0,record.Text);
                var mailbox = await renderer.RenderComponentAsync<ReaderMail>(ParameterView.FromDictionary(
                    new Dictionary<string,object?> { [nameof(ReaderMail.Entries)]=notes.Mail, [nameof(ReaderMail.Item)]=item }));
                var html = mailbox.ToHtmlString();
                Check.That(html.Contains("Awaiting a reply") && html.Contains("Confidentiality") &&
                    html.Contains("Since corrected") && html.Contains("Replies received") &&
                    html.Contains("Understanding") && html.Contains("Expired information"),
                    "The rendered mailbox exposes the follow-up filters.");
            });
        }
        finally { temp.Delete(true); }
    }

    private static async Task ReadBack()
    {
        var book = Dialogue22Checks.Beacon();
        var opening = PreviewNavigation.Open(book,book.StartReading(null));
        var sent = await Play(book,opening,"give-time","ask-about-tin","read-fare-time","check-fare-rule",
            "read-quay-entry","check-clock","clock-note","follow-bea","read-clock-note","understand-clock-note");
        var opened = await Play(book,sent,"echo","return-counter","read-echo");
        const string question = "Were my messages understood?";
        const string replies = "What replies have I received?";
        var prior = await Ask(book,opened,question);
        Check.That(prior.Contains("Understanding unconfirmed") && !prior.Contains("08:16") &&
            !(await Ask(book,opened,replies)).Contains("08:16"), "An opened answer stays sealed until understood.");
        var heard = await Play(book,opened,"understand-echo");
        var pair = await Ask(book,heard,replies);
        Check.That(pair.Contains("In reply to") && pair.Contains("08:06") && pair.Contains("08:16") &&
            (await Ask(book,heard,question)).Contains("Repeated back differently"),
            "The reply is linked to the sent wording without conflating the two interpretations.");
        var repaired = await Play(book,heard,"clarification","follow-bea","read-clarification","understand-clarification");
        var corrected = await Ask(book,repaired,"Which messages were corrected?");
        Check.That(corrected.Contains("Since corrected") && corrected.Contains("08:16") &&
            !(await Ask(book,sent,"Which messages were corrected?")).Contains("08:16"),
            "The recipient learns about a correction only on their own branch.");
        var confirmed = await Play(book,repaired,"confirmation","return-counter","read-confirmation","understand-confirmation");
        var known = await Ask(book,confirmed,question);
        Check.That(known.Contains("Understanding clarified") && known.Contains("Repeated back accurately") &&
            !known.Contains("Repeated back differently") && !known.Contains("Since corrected"),
            "An accurate confirmation repairs a mistaken interpretation without rewriting the original statement.");
        Check.That(!Correspondence.Review(book.Book,book.Scene("under-counter"),confirmed.State).Any(),
            "A caller cannot use a different character's scene to review their correspondence.");
    }

    private static async Task Confidentiality()
    {
        var book = Dialogue23Checks.Office();
        var opening = PreviewNavigation.Open(book,StoryEngine.Start(book.Book));
        var inbox = await Play(book,opening,"tip","to-desk","open-tip","read-tip","accept","expose","to-quay",
            "open-expose","read-expose","returned","back-ticket");
        const string question = "Which messages are confidential?";
        var pending = await Ask(book,inbox,question);
        var agreement = await Play(book,inbox,"open-accept","read-accept","open-returned");
        var accepted = await Ask(book,agreement,question);
        var discovered = await Play(book,agreement,"read-returned");
        var proof = await Ask(book,discovered,question);
        Check.That(pending.Contains("Withhold source") && pending.Contains("pending") && !pending.Contains("betrayed") &&
            accepted.Contains("accepted") && !accepted.Contains("betrayed") && proof.Contains("betrayed"),
            "A sender needs evidence of the agreement and the breach before seeing it as a betrayal.");
        var replies = await Ask(book,discovered,"Who wrote back?");
        Check.That(replies.Contains("I agree.") && !replies.Contains("Tay wrote"),
            "A returned forward cannot masquerade as an answer to the original message.");
    }
}
