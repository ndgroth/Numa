using System.Text.Json;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CarrierTeamChecks
{
    internal static async Task RunAsync()
    {
        await CheckCustody();
        await CheckWork();
        CheckAgreement();
        Console.WriteLine("Passed physical carriers, independent enclosures, negotiated work and viewpoint-specific outcomes.");
    }

    private static SavedRun Reload(SavedRun run) => JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;

    private static async Task<SavedRun> Play(PublishedBook book, SavedRun? start, params string[] choices)
    {
        var run = start ?? PreviewNavigation.Open(book,StoryEngine.Start(book.Book));
        foreach (var choice in choices)
            run = await PreviewNavigation.AdvanceAsync(book,run,null,choice,() => null);
        return run;
    }

    private static bool Offered(PublishedBook book,SavedRun run,string id) =>
        StoryEngine.Available(book.Book,run.State).Any(a => a.Id == id);

    private static BookEdition Fixture(int format = 18) => new()
    {
        Id="lockers", FormatVersion=format, Edition="1.0", Title="Lockers", Author="Writer",
        Description="Two clerks take inventory.", StartScene="desk", Cover="cover.png",
        NarrativeStyle=new() { Perspective="First person", Tense="Present", Tone="Quiet" },
        IncidentalPolicy=new(), PhysicalItems=[new("brass ring") { Capacity=1 }],
        Scenes=[
            new()
            {
                Id="desk", Location="Hall", PlaceId="hall", Title="Desk", ViewpointName="Del",
                Passage="Ren has left a bag on the desk. My card reads locker twelve.",
                People=[new() { Id="ren", Name="Ren", CanConverse=true, HearsSpeech=true }],
                Possessions=[new("bag","canvas bag","protagonist"), new("ring","brass ring","protagonist"),
                    new("key","locker key","protagonist"), new("spare","small key","protagonist")],
                Actions=[
                    new() { Id="fit-key", Label="Put the key on the ring", Passage="I fit it to the ring.",
                        Carrier=new("attach","ring","fit it") { ItemId="key" } },
                    new() { Id="fit-spare", Label="Add the spare", Passage="I slip the spare on.",
                        Carrier=new("attach","ring","slip the spare") { ItemId="spare" } },
                    new() { Id="pack-ring", Label="Put the ring away", Passage="I stow the ring.",
                        Carrier=new("attach","bag","stow the ring") { ItemId="ring" } },
                    new() { Id="pack-bag", Label="Hook the bag on the ring", Passage="I hook the bag on.",
                        Carrier=new("attach","ring","hook the bag") { ItemId="bag" } },
                    new() { Id="read-card", Label="Read the card", Passage="I read my card.",
                        Document=new("original","card","read my card") { Name="Card", Topic="locker", Text="locker twelve" } },
                    new() { Id="take-photo", Label="Photograph the card", Passage="I take a photograph.",
                        Document=new("copy","photo","take a photograph") { SourceId="card", Name="Photo" } },
                    new() { Id="send-photo", Label="Email the photograph", Passage="See the enclosed image.",
                        Message=new("post","send","enclosed image") { Channel="email", RecipientId="ren", Topic="locker",
                            Text="See the enclosed image.", AttachmentId="photo" } },
                    new() { Id="erase-photo", Label="Erase the original photo", Passage="I delete the file.",
                        Document=new("delete","photo","delete the file") },
                    new() { Id="hide-card", Label="Slip the card into the bag", Passage="I tuck it into the lining.",
                        Document=new("store","card","tuck it") { CarrierId="bag" } },
                    new() { Id="recover-card", Label="Recover the card", Passage="I remove the card.",
                        Document=new("remove","card","remove the card") { CarrierId="bag" } },
                    new() { Id="pass-bag", Label="Hand over the bag", Passage="Ren takes the bag.",
                        Handoff=new("bag","protagonist","ren") },
                    new() { Id="follow-ren", Label="Follow Ren", Passage="Ren turns away.", To="bench" }
                ]
            },
            new()
            {
                Id="bench", Location="Hall", PlaceId="hall", Title="Bench", ViewpointId="ren", ViewpointName="Ren",
                Passage="I sit on the bench.", People=[new() { Id="protagonist", Name="Del", CanConverse=true, HearsSpeech=true }],
                Actions=[
                    new() { Id="search-bag", Label="Inspect the bag", Passage="I check the bottom.",
                        Carrier=new("inspect","bag","check the bottom") { ItemId="ring", Found="I find a brass ring." } },
                    new() { Id="search-ring", Label="Examine the ring", Passage="I turn the ring over.",
                        Carrier=new("inspect","ring","turn the ring") { ItemId="key", Found="There is a key on the ring." } },
                    new() { Id="free-key", Label="Unhook the key", Passage="I work the key free.",
                        Carrier=new("detach","ring","work the key") { ItemId="key" } },
                    new() { Id="check-lining", Label="Check the lining", Passage="I check the lining.",
                        Document=new("find","card","check the lining") { CarrierId="bag", Found="A card slips out." } },
                    new() { Id="lift-card", Label="Pick up the card", Passage="I pick it up.",
                        Document=new("remove","card","pick it up") { CarrierId="bag" } },
                    new() { Id="open-mail", Label="Open the email", Passage="I open my mail.",
                        Message=new("post","read","open my mail") },
                    new() { Id="read-mail", Label="Read the email", Passage="I read it.",
                        Message=new("post","understand","read it") },
                    new() { Id="check-photo", Label="Study the image", Passage="I enlarge the enclosed image.",
                        Document=new("verify","attachment.post","enlarge the enclosed image") },
                    new() { Id="follow-del", Label="Follow Del", Passage="I wave at Del.", To="desk" }
                ]
            }
        ]
    };

    private static async Task CheckCustody()
    {
        Check.Throws<BookValidationException>(Fixture(17).Validate,"carriers need format 18");
        var book = new PublishedBook(Fixture(),new(),"checks",new Dictionary<string,string>());
        var packed = await Play(book,null,"pack-ring");
        Check.That(!Offered(book,packed,"pack-bag"),"a bag cannot be attached to a ring inside it");
        var ready = await Play(book,null,"fit-key","pack-ring","read-card","take-photo","send-photo","erase-photo","hide-card");
        Check.That(Offered(book,ready,"recover-card") && !Offered(book,ready,"fit-spare"),
            "the author can limit the ring to one key independently of the bag");
        var transferred = Reload(await Play(book,ready,"pass-bag"));
        Check.That(!Offered(book,transferred,"recover-card") && !Offered(book,transferred,"fit-spare") &&
            transferred.State.SocialHistory.Last(s => s.Document?.Id == "card").Document is
                { CarrierId:"bag", HolderId:null, KnownAtCarrier:["protagonist"] },
            "passing the bag revokes access to its physical contents");
        var other = await Play(book,transferred,"follow-ren");
        Check.That(!Offered(book,other,"search-ring") && !Offered(book,other,"free-key") &&
            !Offered(book,other,"lift-card") && !Offered(book,other,"check-photo"),
            "transferring a bag and sending a file do not tell the recipient what they contain");
        var inspected = await Play(book,other,"search-bag","search-ring");
        Check.That(inspected.Moments[^1].Text.Contains("key on the ring") && Offered(book,inspected,"free-key"),
            "searching a nested carrier exposes the real item only to its new holder");
        var removed = Reload(await Play(book,inspected,"free-key","check-lining","lift-card","open-mail"));
        Check.That(removed.State.PersonalItems.Single(i => i.SourceId == "key") is { HolderId:"ren", CarrierId:null } &&
            removed.State.SocialHistory.Last(s => s.Document != null).Document is { Id:"card", HolderId:"ren", CarrierId:null } &&
            !Offered(book,removed,"check-photo"),"detached items move independently and opening an email is distinct from reading it");
        var verified = await Play(book,removed,"read-mail","check-photo");
        Check.That(verified.Moments[^1].Text.Contains("locker twelve") &&
            verified.State.SocialHistory.Any(s => s.Document is { Id:"photo", Deleted:true }) &&
            verified.State.SocialHistory.Last(s => s.Document != null).Document is
                { Id:"attachment.post", SourceId:"photo", HolderId:"ren", Deleted:false },
            "the attached photograph survives independent erasure, handoff and reload");
    }

    private static async Task CheckWork()
    {
        var edition = Fixture();
        var desk = edition.Scenes[0].Actions;
        var bench = edition.Scenes[1].Actions;
        static StoryAction Choice(string id,string label,string passage,string role,string kind) =>
            new() { Id=id, Label=label, Passage=passage, Team=new("inventory",role,kind,passage) };
        desk.AddRange([
            new() { Id="offer-count", Label="Offer to count the lockers", Passage="I offer to count the lockers.",
                Team=new("inventory","count","offer","offer to count") { PartnerId="ren", Task="Count all lockers",
                    Motive="I want the supervisor to notice." } },
            Choice("accept-count","Agree to Ren's terms","I agree.","count","accept"),
            Choice("drop-count","Withdraw my offer","I take back my offer.","count","withdraw"),
            Choice("finish-count","Count empty lockers","I record the total.","count","contribute"),
            Choice("evade-count","Skip the count","I leave the page blank.","count","shirk"),
            Choice("spoil-count","Deliberately spoil the count","I double the total.","count","sabotage"),
            Choice("claim-count","Take credit for counting","I say I did the count.","count","claim"),
            Choice("check-labels","Look at the labels","I examine the labels.","labels","inspect"),
            new() { Id="finish-inventory", Label="Close the inventory", Passage="Both columns match.",
                TeamRequires=new("inventory","count","completed") { AlsoCompleted=["labels"] } },
            new() { Id="offer-keys", Label="Offer to sort the keys", Passage="I say I will sort them.",
                Team=new("inventory","keys","offer","I say I will sort them.") { PartnerId="ren",
                    Task="Sort keys by number", MisunderstoodAs="Sort keys by size", Response="accepted" } },
            Choice("sort-keys","Sort by number","I line them up in order.","keys","contribute")
        ]);
        bench.AddRange([
            new() { Id="counter-count", Label="Ask for empty lockers only", Passage="“Just the empty ones.”",
                Team=new("inventory","count","counter","Just the empty ones.") { CounterTask="Count empty lockers" } },
            Choice("reject-count","Decline the offer","I say no.","count","decline"),
            Choice("check-count","Check the figures","I examine the page.","count","inspect"),
            Choice("take-credit","Claim the credit myself","I take the credit.","count","claim"),
            new() { Id="offer-labels", Label="Offer to write labels", Passage="I take the job of writing labels.",
                Team=new("inventory","labels","offer","writing labels") { PartnerId="protagonist", Task="Write labels",
                    Response="accepted", Motive="I need a list of the vacant numbers." } },
            Choice("finish-labels","Write labels","I fill out the labels.","labels","contribute"),
            Choice("check-keys","Check the sorting","I look along the row.","keys","inspect"),
            Choice("clarify-keys","Check which order was intended","I ask what order we agreed on.","keys","clarify"),
            new() { Id="catch-error", Label="Demand a recount", Passage="I ask for a new count.",
                TeamRequires=new("inventory","count","sabotaged") }
        ]);
        var book = new PublishedBook(edition,new(),"checks",new Dictionary<string,string>());
        static bool Status(SavedRun run,string actor,string status) =>
            Cooperation.Meets(run.State,actor,new("inventory","count",status));
        var proposed = await Play(book,null,"offer-count","follow-ren");
        var refused = await Play(book,proposed,"reject-count","follow-del");
        var counter = await Play(book,proposed,"counter-count","follow-del");
        var withdrawn = await Play(book,counter,"drop-count");
        var agreed = Reload(await Play(book,counter,"accept-count"));
        Check.That(Status(refused,"protagonist","declined") && Status(withdrawn,"ren","withdrawn") &&
            !Offered(book,withdrawn,"finish-count") && !Offered(book,counter,"finish-count") &&
            Offered(book,agreed,"finish-count") &&
            agreed.State.SocialHistory.Last(s => s.Team != null).Team!.Task == "Count empty lockers",
            "the other clerk can decline or revise terms and only acceptance commits the worker");
        var waiting = await Play(book,agreed,"follow-ren","check-count");
        var spoilt = await Play(book,agreed,"spoil-count","follow-ren");
        var done = await Play(book,agreed,"finish-count","follow-ren");
        var evaded = await Play(book,agreed,"evade-count","claim-count","follow-ren");
        Check.That(Status(waiting,"ren","accepted") && Status(done,"ren","accepted") &&
            Status(spoilt,"ren","accepted") && Status(evaded,"ren","claimed") &&
            !Offered(book,spoilt,"catch-error") && !Offered(book,done,"take-credit"),
            "an unobserved result remains private and a claim is not proof of completion");
        var caught = await Play(book,spoilt,"check-count");
        var exposed = await Play(book,evaded,"check-count");
        var checkedWork = await Play(book,done,"check-count");
        var stolen = await Play(book,checkedWork,"take-credit");
        Check.That(Status(caught,"ren","sabotaged") && Offered(book,caught,"catch-error") &&
            Status(exposed,"ren","shirked") && !Offered(book,exposed,"catch-error") &&
            SocialDynamics.Attitude(caught.State,"ren","protagonist").Trust <
                SocialDynamics.Attitude(exposed.State,"ren","protagonist").Trust &&
            Cooperation.Meets(stolen.State,"protagonist",new("inventory","count","disputed") { CreditId="ren" }),
            "inspection distinguishes evasion, sabotage and useful work, and false credit provokes a dispute");
        var labels = Reload(await Play(book,checkedWork,"offer-labels","finish-labels","follow-del"));
        var both = await Play(book,labels,"check-labels");
        Check.That(!Offered(book,labels,"finish-inventory") && Offered(book,both,"finish-inventory") &&
            both.State.SocialHistory.Where(s => s.ActorId == "protagonist" && s.Team?.Role == "labels")
                .All(s => s.Team?.Motive == null),
            "two independently motivated workers must each complete their part and learn about the other's");
        var wrong = await Play(book,null,"offer-keys","sort-keys","follow-ren","check-keys");
        var right = await Play(book,wrong,"clarify-keys");
        Check.That(Cooperation.Meets(wrong.State,"ren",new("inventory","keys","misunderstood")) &&
            Cooperation.Meets(right.State,"ren",new("inventory","keys","completed")) &&
            !Offered(book,right,"clarify-keys"),
            "clarification repairs the mismatch without repeating the work or rewarding a second inspection");
    }

    private static void CheckAgreement()
    {
        var book = Fixture();
        var desk = book.Scenes[0];
        desk.People[0] = new() { Id="ren", Name="Ren", CanConverse=true, HearsSpeech=true, ObservesActions=true };
        desk.Actions.AddRange([
            new() { Id="assign-count", Label="Record my share", Passage="I enter my name.",
                Team=new("audit","count","offer","enter my name")
                    { Task="Count empty lockers", PartnerId="ren", FromAgreement=true } },
            new() { Id="complete-count", Label="Count empty lockers", Passage="I record the total.",
                Team=new("audit","count","contribute","record the total") }
        ]);
        var offer = CharacterDialogue.Speak(book,StoryEngine.Start(book),"ren","I promise to count empty lockers.",null).State;
        var reply = CharacterDialogue.Speak(book,StoryEngine.Apply(book,offer,"follow-ren"),"protagonist","I accept.",null).State;
        var accepted = StoryEngine.Apply(book,reply,"follow-del");
        var assigned = StoryEngine.Apply(book,accepted,"assign-count");
        var completed = StoryEngine.Apply(book,assigned,"complete-count");
        Check.That(!StoryEngine.Available(book,offer).Any(a => a.Id == "assign-count") &&
            Negotiations.Known(completed,"ren").Single().Status == "fulfilled" &&
            Cooperation.Meets(completed,"ren",new("audit","count","completed")) &&
            SocialDynamics.Attitude(completed,"ren","protagonist").Trust == 1,
            "a live accepted promise supports a role and the same witnessed success counts only once");
    }
}
