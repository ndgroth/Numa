using System.Text.Json;
using Numa.Core;
using Numa.Intelligence;

namespace Numa.Checks;

internal static class WholeBookDependencyChecks
{
    private static BookEdition Edition()
    {
        const string full="Four reels remain.";
        var book=new BookEdition
        {
            Id="looms", Edition="1.0", Title="The mill", Author="Writer", Description="A day of work.",
            FormatVersion=BookEdition.DeliberationFormat, Cover="cover.png", StartScene="yard", IncidentalPolicy=new(),
            NarrativeStyle=new() { Tense="Present", Perspective="Third", Tone="Quiet" },
            Facts=[new() { Id="night", Kind="event", Label="Night shift", ReaderVisible=true }],
            Situations=[new("reels","protagonist","Reels") { InitialValue=4, Minimum=0, Maximum=4 }],
            Scenes=[new()
            {
                Id="yard", Title="Yard", Chapter=1, Location="Mill", Passage="The mill opens.", ViewpointName="Sal",
                Actions=[
                    new() { Id="use", Label="Load the loom", Passage="Sal loads the loom.",
                        SituationChanges=[new("reels") { Set=1 }] },
                    new() { Id="return", Label="Unload the loom", Passage="Sal unloads the loom.",
                        SituationChanges=[new("reels") { Set=4 }] },
                    new() { Id="enrol", Label="Volunteer", Passage="Sal volunteers.", Add=["night"] },
                    new() { Id="leave", Label="Withdraw", Passage="Sal withdraws.", Remove=["night"] },
                    new() { Id="rest", Label="Pause", Passage="Sal rests." },
                    new() { Id="go", Label="Enter", Passage="Sal goes inside.", To="room-2" }
                ]
            }]
        };
        for (int chapter=2;chapter<=20;chapter++)
            book.Scenes.Add(new()
            {
                Id=$"room-{chapter}", Chapter=chapter, Title=$"Room {chapter}", Location="Mill", ViewpointName="Sal",
                Passage=chapter>=19 ? full : "The windows are open.", Ending=chapter==20,
                Actions=chapter==20 ? [] : [new() { Id="go", Label="Continue", Passage="Sal moves on.", To=$"room-{chapter+1}" }],
                SituationClaims=chapter>=19 ? [new("reels",4,0,full,"One reel remains.")] : [],
                Arrivals=chapter==16 ? [new() { Requires=["night"], Passage="The lamps are lit." }] : []
            });
        return book;
    }

    internal static Task RunAsync()
    {
        var book=Edition();
        var start=StoryEngine.Start(book);
        var origin=book.Scenes[0];
        IReadOnlyList<ChapterDependency> Trace(Reading state) => BookDependencies.Trace(book,state,origin);
        var used=StoryAudit.Check(book,start,StoryEngine.Apply(book,start,"use"));
        var changes=Trace(used);
        var areas=DivergenceManager.Assess(book,used,origin);
        Check.That(areas.Any(a=>a is {Area:"Physical",Turns:1,LastTurn:1}) &&
            DivergenceManager.Prioritize([new("other",7,"recurrence",1),..changes],areas)[^1].Kind=="recurrence" &&
            DivergenceManager.Assess(book,used with {Edition="other"},origin).Count==0,
            "Confirmed changes guide planning without assuming a hypothetical route or crossing editions.");
        Check.That(Trace(start).Count==0 && changes.Count==2 && changes.All(d =>
            d.Chapter>=19 && d.Kind=="situation" && d.CauseRevision==1) && changes[0].Chapter==20 &&
            !JsonSerializer.Serialize(changes).Contains("reel",StringComparison.OrdinalIgnoreCase),
            "The reverse index missed a distant claim or exposed unpublished text.");
        var selected=ChapterPlan.Targets(book,origin,null,changes);
        Check.That(selected.Any(s=>s.Chapter==20) && selected.Any(s=>s.Chapter==19) && !selected.Any(s=>s.Chapter==17),
            "A far dependency did not join the normal working set or pulled in unrelated chapters.");
        var both=StoryEngine.Apply(book,used,"enrol");
        var returned=StoryEngine.Apply(book,both,"return");
        Check.That(Trace(both).Count==3 && Trace(returned) is [{Chapter:16,Kind:"arrival",CauseRevision:2}] &&
            !ChapterPlan.Targets(book,origin,null,Trace(returned)).Any(s=>s.Chapter>=19) &&
            Trace(StoryEngine.Apply(book,returned,"leave")).Count==0 && Trace(used).SequenceEqual(changes),
            "An undone change left a stale dependency or affected an independent fork.");
        var older=both;
        for (int i=0;i<130;i++) older=StoryEngine.Apply(book,older,"rest");
        var window=older with { Turns=[..older.Turns.TakeLast(128)] };
        Check.That(Trace(window).SequenceEqual(Trace(older)) &&
            Trace(window).Any(d=>d is {Chapter:16,CauseRevision:0}) &&
            Trace(window).Count(d=>d.CauseRevision==1)==2,
            "A compact reading lost a live dependency or assigned an invented cause.");
        var split=book.WithProfileIdentities(new Dictionary<string,IReadOnlyDictionary<int,string>>
            { ["protagonist"]=new Dictionary<int,string> { [1]="one", [19]="two", [20]="two" } });
        Check.That(BookDependencies.Trace(split,used,split.Scenes[0]).Count==0,
            "A replacement viewpoint inherited a private dependency.");
        var coast=ChapterWeavingChecks.Edition();
        var picked=IncidentalActions.PickUp(coast,StoryEngine.Start(coast),
            IncidentalActions.ParsePickup("take the brass tag")!).State;
        Check.That(BookDependencies.Trace(coast,picked,coast.Scenes[0]) is
            [{Kind:"placement"},{Kind:"placement"}],"A moved object left its later locations untracked.");
        var other=ChapterWeavingChecks.Edition(viewpoint:"observer");
        Check.That(BookDependencies.Trace(other,StoryEngine.Apply(other,StoryEngine.Start(other),"drain"),
            other.Scenes[0]).Count==0,"A future role inherited another's working passages.");
        Check.Throws<OperationCanceledException>(() => BookDependencies.Trace(book,used,origin,new(true)),
            "A cancelled dependency pass continued.");
        CheckGates();
        return Task.CompletedTask;
    }

    private static void CheckGates()
    {
        var book=Edition();
        book.Arcs.Add(new() { Id="inspection", Title="Inspection", ReaderVisible=true,
            Beats=[new() { Id="report", Title="Report", Scenes=["yard"] }] });
        var origin=book.Scenes[0];
        origin.Actions.Add(new() { Id="inspect", Label="Inspect the gears", Passage="The gears are sound.",
            ArcChanges=[new("inspection","checked","progress") { KnownTo=["protagonist"], ReaderLabel="Checked" }] });
        book.Scenes.Single(s=>s.Chapter==11).Actions.Add(new()
            { Id="bell", Label="Ring the bell", Passage="Sal rings the bell.", Requires=["night"] });
        book.Scenes.Single(s=>s.Chapter==12).Actions.Add(new()
            { Id="approve", Label="Approve the work", Passage="Sal signs the report.", ArcRequires=[new("inspection","checked")] });
        book.Rules.Add(new() { Scenes=["room-13"], Action=new() { Id="polish", Label="Polish the lamp",
            Passage="Sal polishes the lamp.", Requires=["night"] } });
        var inspected=StoryEngine.Apply(book,StoryEngine.Start(book),"inspect");
        var requested=StoryEngine.Apply(book,inspected,"enrol");
        var trace=BookDependencies.Trace(book,requested,origin);
        Check.That(trace.Any(d=>d is {Chapter:11,Kind:"fact",CauseRevision:2}) &&
            trace.Any(d=>d is {Chapter:12,Kind:"arc",CauseRevision:1}) &&
            trace.Any(d=>d is {Chapter:13,Kind:"rule",CauseRevision:2}) &&
            BookDependencies.Trace(book,inspected,origin) is [{Chapter:12,Kind:"arc"}],
            "An unchosen action propagated or an earned prerequisite did not reach a later rule.");
    }
}
