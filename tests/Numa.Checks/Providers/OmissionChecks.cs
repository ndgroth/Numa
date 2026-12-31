using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class OmissionChecks
{
    private const string Offer = "Board the ferry";
    private const string Unplayed = "The captain hands me a sealed packet.";
    private const string Evidence = "Boarding closes in five minutes.";
    private const string Hidden = "Ask for a private cabin";

    private static PublishedBook Edition(bool protect=false)
    {
        var book = new BookEdition
        {
            Id="crossing", Edition="1.0", Title="Crossing", Description="A morning at the quay.", Author="Writer",
            FormatVersion=BookEdition.AuthorPolicyFormat, Cover="cover.png", StartScene="dock", IncidentalPolicy=new(),
            AuthorPolicy=protect ? new() { ProtectedScenes=["dock"] } : null,
            NarrativeStyle=new() { Tense="Present", Perspective="First person", Tone="Quiet" },
            Facts=[new() { Id="ticket", Kind="event", Label="The ticket is stamped.", ReaderVisible=true }],
            Scenes=[
                new()
                {
                    Id="dock", Chapter=1, Title="Dock", Location="Port", ViewpointName="Sid", Passage=Evidence,
                    World=new() { Opportunities=[new("board","Boarding",Evidence)
                        { ExpiresAfter=5, ReserveAction="hold", HoldMinutes=8, WithdrawAction="release", Alternatives=["walk"] }] },
                    Actions=[
                        new() { Id="board", Label=Offer, Passage=Unplayed, To="road" },
                        new() { Id="hold", Label="Hold a seat", Passage="I reserve a seat.", Minutes=1 },
                        new() { Id="release", Label="Decline the seat", Passage="I withdraw my request." },
                        new() { Id="watch", Label="Watch the gulls", Passage="I watch the gulls." },
                        new() { Id="stamp", Label="Stamp the ticket", Passage="I stamp the ticket.", Add=["ticket"] },
                        new() { Id="cabin", Label=Hidden, Passage="A door opens.", Requires=["ticket"] },
                        new() { Id="later", Label="Read the paper", Passage="I read.", Minutes=5 },
                        new() { Id="walk", Label="Walk away", Passage="I take the road.", To="road" }
                    ]
                },
                new() { Id="road", Chapter=2, Title="Road", Location="Road", Passage="It is quiet.", Ending=true }
            ]
        };
        return new(book,new WorldGuide(),"crossing-fixture",new Dictionary<string,string>());
    }

    // Feed the normal turn resolver an explicit legal screen menu. It records
    // the actual offered IDs in the receipt before the next menu is built.
    private static Task<SavedRun> Choose(PublishedBook book,SavedRun save,string selected,params string[] shown)
    {
        var available=StoryEngine.Available(book.Book,save.State);
        var menu=shown.Select(id=>ChoiceCard.From(available.Single(a=>a.Id==id))).ToList();
        var current=save.Moments[^1] with { Menu=menu };
        return PreviewNavigation.AdvanceAsync(book,save with { Moments=[..save.Moments.SkipLast(1),current] },
            selected,null,()=>null);
    }

    internal static async Task RunAsync()
    {
        var book=Edition();
        var start=PreviewNavigation.Open(book,StoryEngine.Start(book.Book));
        IReadOnlyList<ReadingOmission> Find(SavedRun save) => ReadingOmissions.Find(book,save);
        var first=await Choose(book,start,"watch","board","watch");
        var repeated=await Choose(book,first,"watch","board","watch");
        Check.That(Find(start).Count==0 && Find(first) is
            [{ Label:Offer, Status:"passed over", FirstTurn:1, LastTurn:1, Count:1, Chapter:1 }] &&
            Find(repeated) is [{ Label:Offer, Status:"repeated", FirstTurn:1, LastTurn:2, Count:2 }] &&
            !JsonSerializer.Serialize(Find(repeated)).Contains(Unplayed),
            "An unplayed outcome leaked or an actual offer lost its scene and turn citations.");
        var done=await Choose(book,repeated,"board","board","watch");
        Check.That(!Find(done).Any(o=>o.Label==Offer) && Find(ReaderLibrary.ForkSnapshot(done,1)).Single().Count==1,
            "A later selection stayed unresolved or affected an earlier fork.");
        var held=await Choose(book,start,"hold","board","hold");
        var declined=await Choose(book,held,"release","board","release");
        var expired=await Choose(book,start,"later","board","later");
        Check.That(Find(held) is [{Status:"deferred"}] && Find(declined) is [{Status:"declined"}] &&
            Find(expired) is [{Status:"expired"}] &&
            Find(expired with { State=expired.State with { ClockHistory=[] } }) is [{Status:"passed over"}],
            "The omission review inferred an explicit refusal or expiry without a matching opportunity receipt.");

        SavedRun WithMenu(List<ChoiceCard> cards) => first with { Moments=[first.Moments[0] with { Menu=cards },first.Moments[1]] };
        var original=first.Moments[0].Menu!;
        var unshown=WithMenu([..original,new("stamp","Stamp the ticket")]);
        var forged=WithMenu([new("board",Hidden),original[1]]);
        var locked=WithMenu([new("cabin",Hidden),original[1]]) with { State=first.State with
            { Turns=[first.State.Turns[0] with { Offered=["cabin","watch"] }] } };
        Check.That(Find(unshown) is [{Label:Offer}] && Find(forged).Count==0 && Find(locked).Count==0 &&
            Find(first with { EditionDigest="different" }).Count==0 &&
            Find(first with { Moments=[first.Moments[0] with { ReadThrough=1 },first.Moments[1]] }).Count==0,
            "An unshown, mislabeled, locked, cut or foreign option was treated as witnessed.");
        var next=await Choose(book,start,"walk","board","walk");
        var split=book.Book.WithProfileIdentities(new Dictionary<string,IReadOnlyDictionary<int,string>>
            { ["protagonist"]=new Dictionary<int,string> { [1]="one",[2]="two" } });
        Check.That(Find(next).Count==1 && ReadingOmissions.Find(book with { Book=split },next).Count==0,
            "The same role ID after an identity change inherited an earlier omission.");
        var protectedBook=Edition(protect:true);
        var protectedStart=PreviewNavigation.Open(protectedBook,StoryEngine.Start(protectedBook.Book));
        Check.That(ReadingOmissions.Find(protectedBook,await Choose(protectedBook,protectedStart,"watch","board","watch")).Count==0,
            "Author-protected actions were treated as prompts for a new consequence.");
    }
}
