using System.Text.Json;
using Numa.Core;

namespace Numa.Checks;

internal static class SituationChecks
{
    internal static void Run()
    {
        var book = Build();
        var opening = StoryEngine.Start(book);
        Reading Take(Reading state,string id) => StoryEngine.Apply(book,state,id);
        bool Can(Reading state,string id) => StoryEngine.Available(book,state).Any(a => a.Id == id);
        decimal? Value(Reading state,string id) => state.SituationHistory.Last(r => r.SituationId == id).Value;

        Check.That(!Can(opening,"raise") && !Can(opening,"unseen") && !Can(opening,"guess"),
            "an unknown value is distinct from zero and a private observation cannot unlock a reader action");
        var paid = Take(opening,"pay");
        Check.That(Value(paid,"tokens") == 3.25m && Value(paid,"due") == 1.25m &&
            !Can(paid,"pay") && Value(opening,"tokens") == 5.75m && Value(opening,"due") == 3.75m,
            "a coupled transaction debits the correct measures without overdrawing either or altering the prior reading");
        Check.Throws<InvalidOperationException>(() => Take(paid,"pay"),"no partial payment when only one side can still change");
        var started = Take(paid,"weave");
        var crossed = Take(started,"cross");
        Check.That(Value(crossed,"threads") == 3 && Value(crossed,"dye") == 1 && Can(crossed,"raise") &&
            !Situations.Visible(book,book.Scenes[1],crossed).Any(s => s.Contains("wet")),
            "meeting one goal leaves the other measure independent and permits the next action");
        var due = crossed.SituationHistory.Single(r => r.Cause == SituationCause.Event);
        Check.That(due.SourceId == "drying" && due.Minute == started.Minute + 5 && due.Revision == crossed.Revision,
            "a process can finish during a longer journey and records its actual due minute");
        var display = Take(crossed,"raise");
        var replay = JsonSerializer.Deserialize<Reading>(JsonSerializer.Serialize(display))!;
        var back = Take(replay,"return");
        Check.That(Value(back,"threads") == 3 && Value(back,"dye") is null &&
            back.SituationHistory.Count == display.SituationHistory.Count && back.Events.Single().Outcome == EventOutcome.Applied,
            "closing one tracked condition survives re-entry, reload and a pending event is resolved once");
        var disrupted = Take(Take(started,"wash"),"cross");
        Check.That(disrupted.Events.Single().Outcome == EventOutcome.Cancelled && !Can(disrupted,"raise") &&
            Value(disrupted,"threads") == 3 && Value(disrupted,"dye") == 0,
            "the same deadline is cancelled if a prerequisite changes before it falls due");
        var unknown = Take(opening,"inspect");
        Check.That(Can(unknown,"unseen") && !Can(unknown,"guess"),"only an explicit observation reveals the private level");
        var resolved = Take(unknown,"unseen");
        Check.That(Can(resolved,"guess") && !Can(resolved,"unseen"),"a known closure is independent of an unobserved one");

        var invalid = Build();
        invalid.Situations[0] = invalid.Situations[0] with { Maximum=1 };
        Check.Throws<BookValidationException>(invalid.Validate,"the starting amount must fit its scale");
        var duplicate = Build();
        duplicate.Situations.Add(duplicate.Situations[0]);
        Check.Throws<BookValidationException>(duplicate.Validate,"situations have stable unique identities");
        var invalidAction = Build();
        invalidAction.Scenes[0].Actions.Add(new() { Id="bad",Label="Bad",Passage="Bad.",
            SituationChanges=[new("tokens") { Set=1,Delta=1 }] });
        Check.Throws<BookValidationException>(invalidAction.Validate,"ambiguous updates fail package validation");
        var dead = Build();
        dead.Scenes[0].Actions.RemoveAll(a => a.Id is "cross" or "wash");
        Check.Throws<BookValidationException>(dead.Validate,"guarded actions need a path when no condition is met");
        Console.WriteLine("Passed independent stages, precise balances, deadlines, cancellation, observation and validation.");
    }

    private static BookEdition Build() => new()
    {
        Id="loom",Edition="1.0",FormatVersion=4,Title="The Signal Cloth",Author="Writer",Cover="cover.png",
        Description="A dyer prepares a signal.",StartScene="loft",IncidentalPolicy=new(),
        NarrativeStyle=new() { Tense="Past",Perspective="Third person",Tone="Quiet" },
        Characters=[new() { Id="merchant",Name="The merchant" }],
        Situations=[
            new("tokens","protagonist","Tokens") { Unit="marks",Minimum=0,InitialValue=5.75m },
            new("due","protagonist","Due to the merchant") { CounterpartyId="merchant",Unit="marks",Minimum=0,InitialValue=3.75m },
            new("threads","protagonist","Woven rows") { Minimum=0,Maximum=3,InitialValue=2 },
            new("dye","protagonist","Indigo") { Minimum=0,Maximum=2,ShowValue=false,
                Levels=[new(0,"washed out"),new(1,"dry"),new(2,"wet")] },
            new("permit","merchant","Permission") { InitialValue=0,Minimum=0,ShowValue=false,Levels=[new(0,"waiting")] }
        ],
        EventRules=[new("drying",new("loft","weave"),"protagonist","loft","Leave the cloth to dry.")
        {
            Delay=5,LocationIndependent=true,
            SituationRequires=[new("dye") { AtLeast=2 }],SituationChanges=[new("dye") { Set=1 }]
        }],
        Scenes=[
            new() { Id="loft",Title="Loft",Location="The loom",Passage="The shuttle lay on the cloth.",
                SituationChanges=[new("dye") { Initialize=0 }],
                Actions=[
                    new() { Id="pay",Label="Make a payment",Passage="The merchant marked it in the ledger.",
                        SituationChanges=[new("tokens") { Delta=-2.50m },new("due") { Delta=-2.50m }] },
                    new() { Id="inspect",Label="Read the permit",Passage="The request was pending.",
                        SituationChanges=[new("permit") { Observe=true,KnownTo=["protagonist"] }] },
                    new() { Id="unseen",Label="Withdraw the request",Passage="The request was withdrawn.",
                        SituationRequires=[new("permit") { AtLeast=0 }],SituationChanges=[new("permit") { Close=true,KnownTo=["protagonist"] }] },
                    new() { Id="guess",Label="Request a replacement",Passage="She asked again.",
                        SituationRequires=[new("permit") { Active=false }] },
                    new() { Id="weave",Label="Finish the final row",Passage="The fresh dye was wet.",
                        SituationChanges=[new("threads") { Delta=1 },new("dye") { Set=2 }] },
                    new() { Id="wash",Label="Wash the dye away",Passage="The last of the colour ran out.",
                        SituationChanges=[new("dye") { Set=0 }] },
                    new() { Id="cross",Label="Walk to the tower",Passage="She crossed the square.",Minutes=8,To="tower" }
                ] },
            new() { Id="tower",Title="Tower",Location="Tower",Passage="There was a wind.",
                Actions=[
                    new() { Id="raise",Label="Raise the signal",Passage="The cloth flew.",
                        SituationRequires=[new("threads") { AtLeast=3 },new("dye") { AtLeast=1,AtMost=1 }],
                        SituationChanges=[new("dye") { Close=true }] },
                    new() { Id="return",Label="Go to the loom",Passage="She went back.",To="loft" }
                ] }
        ]
    };
}
