using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class Planning21Checks
{
    internal static async Task RunAsync()
    {
        await FutureAsync();
        ActorPlans();
        Console.WriteLine("Passed prospective intentions, confirmation, changing travel budgets and private schedule decisions.");
    }

    private static SavedRun Reload(SavedRun saved) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(saved))!;

    private static async Task<SavedRun> Play(PublishedBook book,SavedRun? saved,params string[] steps)
    {
        var run=saved ?? PreviewNavigation.Open(book,book.StartReading(null));
        foreach (var step in steps)
            run=await PreviewNavigation.AdvanceAsync(book,run,null,step,()=>null);
        return run;
    }

    private static IntentionCard Only(PublishedBook book,SavedRun run) =>
        ReaderIntentions.Visible(book.Book,book.Scene(run.State.SceneId).At(run.State),run.State).Single();

    private static PublishedBook Edition(StoryPackage package) =>
        new(package.Book,package.Guide,"check",new Dictionary<string,string>());

    private static BookEdition Fixture(int format=21,bool busy=false) => new()
    {
        Id="planning",FormatVersion=format,Edition="1.0",Title="Planner",Description="A small test",Author="Writer",
        StartScene="desk",Cover="cover.png",IncidentalPolicy=new(),
        NarrativeStyle=new() { Tense="Present",Perspective="First person",Tone="Quiet" },
        Calendar=busy ? new() { Schedules=[new("clerk",[new(5,5,"desk","work","The register is open.")])] } : null,
        Situations=[new("cash","protagonist","Balance") { InitialValue=2,Unit="dollars",Minimum=0 }],
        Facts=[new() { Id="parcel",Label="The package arrived.",Kind="event",ReaderVisible=true }],
        Scenes=[new()
        {
            Id="desk",Title="Desk",Location="Station",ViewpointName="Tay",
            Passage="The register is open. The letter is on the desk.",
            People=[new() { Id="clerk",Name="Ren",CanConverse=true,HearsSpeech=true,ObservesActions=true }],
            World=new() { Social=new() { Conversations=[
                new("letter","the letter",[new("clerk","protagonist","say","I found the letter.")])
                    { WhenAddressed=true,Reply=new("answered") { Form="what" } }] } },
            Actions=[
                new() { Id="waiter",Label="Check the platform",Passage="I check the platform." },
                new() { Id="inspect",Label="Inspect the package",Passage="I check it.",Requires=["parcel"] },
                new() { Id="deposit",Label="Collect the payment",Passage="I take the money.",
                    SituationChanges=[new("cash") { Delta=8 }] },
                new() { Id="fee",Label="Pay a service fee",Passage="I pay a fee.",
                    SituationChanges=[new("cash") { Delta=-1 }] },
                new() { Id="pay",Label="Pay the outstanding bill",Passage="The bill is paid.",
                    SituationRequires=[new("cash") { AtLeast=10 }],SituationChanges=[new("cash") { Delta=-10 }] }
            ]
        }],
        EventRules=[new("arrival",new("desk","waiter"),"clerk","desk","Deliver the package.")
            { Delay=3,Add=["parcel"],Discoveries=[new("desk","The package arrives.")] }]
    };

    private static async Task FutureAsync()
    {
        var book=Edition(StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(Fixture(),JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()));
        var order=await Play(book,null,"When the delivery arrives, inspect the package.","Check the platform");
        var delivered=Reload(await Play(book,order,"wait 12 minutes"));
        Check.That(delivered.State.Minute==3 && Only(book,delivered).ReadyAction=="inspect",
            "A witnessed arrival offers an inspection.");
        var undisclosed=Fixture();
        undisclosed.Facts[0]=new() { Id="parcel",Label="The package arrived.",Kind="event",KnownTo=["clerk"] };
        undisclosed.EventRules[0]=undisclosed.EventRules[0] with { Discoveries=[] };
        var hidden=Edition(StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(undisclosed,JsonSerializerOptions.Web),
            """{"entries":[]}"""u8.ToArray()));
        var quiet=await Play(hidden,null,"When the delivery arrives, inspect the package.","Check the platform","wait 12 minutes");
        Check.That(quiet.State.Minute==12 && Only(hidden,quiet).ReadyAction==null,
            "Private changes cannot stop a wait or confirm a delivery by themselves.");
        var saved=Reload(await Play(book,null,"When I have enough money, pay the outstanding bill."));
        Check.That(Only(book,saved).ReadyAction==null,"The debit cannot happen before funds arrive.");
        var paid=Reload(await Play(book,saved,"Collect the payment"));
        var ready=Only(book,paid);
        Check.That(ready.ReadyAction=="pay" && paid.State.SituationHistory.Last().Value==10 &&
            (await Play(book,paid,"carry out "+ready.Id)).State.SituationHistory.Last().Value==0,
            "A known balance triggers only an offer, and confirmation spends exactly the known amount.");
        var lost=await Play(book,paid,"Pay the outstanding bill");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(book,lost,"carry out "+ready.Id),
            "The original expense cannot be confirmed after the funds are gone.");
        var fee=await Play(book,paid,"Pay a service fee");
        Check.That(Only(book,fee).ReadyAction==null,"An expense can make a pending intention temporarily unaffordable.");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(book,fee,"carry out "+ready.Id),
            "A depleted balance must be checked before confirmation.");
        var listen=await Play(book,null,"If she mentions the letter again, ask where she found it.");
        var heard=Reload(await Play(book,listen,"Ask Ren, What about the letter?"));
        Check.That(Only(book,heard).ReadyAction=="reader:confirm-speech" &&
            !heard.Moments[^1].Text.Contains("Where did you find") &&
            (await Play(book,heard,"carry out "+Only(book,heard).Id)).Moments[^1].Text.Contains("Where did you find the letter?"),
            "A received line can prepare a grounded follow-up without speaking on the reader's behalf.");
    }

    private static void ActorPlans()
    {
        BookEdition Scenario(bool busy,int format=21,int minutes=6)
        {
            var book=Fixture(format,busy);
            StoryEventRule Task(string id,int value,int work,int preparation,int priority) =>
                new(id,null,"clerk","desk","Decide what to do next.")
                {
                    OnEntry=["desk"],Delay=1,PlanId="shift",Evidence="The register is open.",
                    Forecast=new([new("service",1,value)]) { Schedule=new(work)
                        { PreparationMinutes=preparation,ReserveMinutes=1,TravelMinutes=1,WithinMinutes=10,Priority=priority } }
                };
            book.EventRules.AddRange([Task("long",4,minutes,1,3),Task("short",7,1,0,1)]);
            return book;
        }
        Check.Throws<BookValidationException>(Scenario(false,20).Validate,"Schedule estimates require format 21.");
        Check.Throws<BookValidationException>(Scenario(false,21,-1).Validate,"Negative work is invalid.");
        string Choice(BookEdition book) => PhysicalItems.Wait(book,StoryEngine.Start(book),"wait one minute")!
            .Value.State.Events.Single().RuleId;
        Check.That(Choice(Scenario(false))=="long" && Choice(Scenario(true))=="short" &&
            Choice(Scenario(false,21,8))=="short","A private priority selects a longer task only when the whole job fits.");
    }
}
