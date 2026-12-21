using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class HorizonChecks
{
    private static PublishedBook Edition(bool witness=false,bool quiet=true)
    {
        var book=new BookEdition
        {
            Id="cliff",Edition="1.0",FormatVersion=12,StartScene="room",Author="Fixture",Title="West",
            Description="One night.",Cover="cover.png",AllowIncidentalItems=true,IncidentalPolicy=new(),
            NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},
            Facts=[
                new(){Id="ready",Kind="event",Label="Power available",ReaderVisible=true},
                new(){Id="aligned",Kind="event",Label="Alignment complete",ReaderVisible=true},
                new(){Id="concealed",Kind="event",Label="A name under the paint."}],
            Scenes=[
                new(){Id="room",Title="The cliff",Location="Lamp room",ViewpointName="Alix",PlaceId="cliff",Surfaces=["table"],
                    InitialPlacements=[new("sheet","letter","table")],AllowIncidentalItems=true,
                    People=witness ? [new(){Id="clerk",Name="Ren",ObservesActions=true,SubjectName="Alix"}] : [],
                    Passage="A letter lies on the table. The instructions say to charge the cell for Power available, then adjust the lens for Alignment complete, then light the beacon.",
                    Actions=[
                        new(){Id="power",Label="Charge the cell",Add=["ready"],Forbids=["ready"],Passage="The cell takes a charge."},
                        new(){Id="align",Label="Adjust the lens",Add=["aligned"],Requires=["ready"],Forbids=["aligned"],Passage="I align the lens."},
                        new(){Id="on",Label="Light the beacon",Requires=["aligned"],Passage="The beacon shines.",To="light"},
                        new(){Id="private",Label="Reveal the inscription",Requires=["concealed"],Passage="I see a name."},
                        new(){Id="leave",Label="Leave the room",Minutes=3,Quiet=quiet,Passage="I cross the threshold.",To="home"},
                        new(){Id="walk",Label="Walk away",Minutes=3,Passage="The steps lead down the cliff.",To="home"}
                    ]},
                new(){Id="home",Title="Shore",Location="Shore",ViewpointName="Alix",Ending=true,Passage="The tide is out."},
                new(){Id="light",Title="Beacon",Location="Room",ViewpointName="Alix",Ending=true,Passage="The beam reaches the bay."}
            ]
        };
        book.Validate();
        return new(book,new(),"example",new Dictionary<string,string>());
    }

    private static void ReaderControls()
    {
        var book=Edition().Book;
        var actions=book.Scenes[0].Actions;
        actions.Clear();
        actions.AddRange([
            new(){Id="role.room.next",Label="Continue reading",Passage="I cross the threshold.",To="home",Forbids=["ready"]},
            new(){Id="role.room.note",Label="Remember the words",Passage="I remember the inscription.",Add=["concealed"],Forbids=["aligned"]},
            new(){Id="power",Label="Charge the cell",Passage="The cell takes a charge.",Add=["ready"]},
            new(){Id="align",Label="Adjust the lens",Passage="I align the lens.",Add=["aligned"]},
            new(){Id="on",Label="Light the beacon",Passage="The beacon shines.",Requires=["ready","aligned"],To="light"}
        ]);
        var start=StoryEngine.Start(book);
        var next=StoryEngine.Apply(book,start,"role.room.next");
        var note=StoryEngine.Apply(book,start,"role.room.note");
        Check.That(next.SceneId=="home" && note.Facts.Contains("concealed") &&
            next.Turns[^1].Comparison==null && note.Turns[^1].Comparison==null,
            "authored navigation and memory commit their effects without comparing decisions");
        var charged=StoryEngine.Apply(book,start,"power");
        Check.That(charged.Turns[^1].Comparison is {Alternatives:1,ChangedWorld:1,ChangedOptions:0,DifferentRoutes:0},
            "only the other decision counts, and changing which reader controls remain cannot change the option count");
    }

    internal static async Task RunAsync()
    {
        ReaderControls();
        var book=Edition();
        SavedRun Open(PublishedBook e)=>PreviewNavigation.Open(e,StoryEngine.Start(e.Book));
        Task<SavedRun> Act(PublishedBook e,SavedRun run,string s)=>PreviewNavigation.AdvanceAsync(e,run,null,s,()=>null);
        var opening=Open(book);
        var original=JsonSerializer.SerializeToUtf8Bytes(opening);
        try
        {
            await Act(book,opening,"How can I light the beacon?");
            throw new InvalidDataException("A route question cannot act for the reader.");
        }
        catch(ClarificationNeeded q){Check.That(q.Options.SequenceEqual(["Charge the cell"]),"explain the first visible prerequisite");}
        Check.That(GoalPlanning.Question(book.Book,opening.State,"Why can’t I light the beacon?",
            StoryEngine.Available(book.Book,opening.State)) is { NextStep:"Charge the cell" },
            "causal questions lead to the first known step without skipping it");
        var counter=Edition();
        counter.Book.Situations.Add(new("units","protagonist","Units"){InitialValue=0,Minimum=0,Maximum=8});
        counter.Book.Scenes[0].Actions.Add(new(){Id="collect",Label="Collect units",Passage="Two units arrive.",
            SituationChanges=[new("units"){Delta=2}]});
        counter.Book.Validate();
        var numeric=await Act(counter,Open(counter),"goal: Units >= 4");
        Check.That(ReaderPlans.For(counter,numeric)!.Routes[1] is {NextStep:"Collect units",Steps:2},
            "an exact known amount can be planned over several steps");
        var halfway=await Act(counter,numeric,"Collect units");
        var complete=await Act(counter,halfway,"Collect units");
        Check.That(ReaderPlans.For(counter,halfway)!.Routes[1].Steps==1 &&
            ReaderPlans.For(counter,complete)!.Intentions.Count==0 && complete.State.Revision==3,
            "a quantity goal closes only when observed and fulfilled");
        var planned=await Act(book,opening,"goal: Light the beacon");
        var advice=ReaderPlans.For(book,planned)!;
        Check.That(advice.Routes[1] is {NextStep:"Charge the cell",Steps:3} &&
            GoalPlanning.Next(book.Book,planned.State,"Reveal the inscription")==null &&
            !JsonSerializer.Serialize(advice).Contains("concealed") && planned.State.Facts.Count==0,
            "work backwards only from a disclosed goal and give no private or simulated effect");
        var charged=await Act(book,planned,advice.Routes[1].NextStep);
        var progress=ReaderPlans.For(book,charged)!;
        Check.That(progress.Routes[1] is {NextStep:"Adjust the lens",Steps:2} &&
            progress.Causes.Any(c=>c.Contains("Power available") && c.Contains("Charge the cell")),
            "a known causal change advances a plan by exactly one step");
        Check.That(charged.State.Turns[^1].Comparison is {Alternatives:>=2,ChangedOptions:>0} &&
            charged.State.SceneId=="room" && charged.State.Revision==2 &&
            charged.State.Facts.SequenceEqual(["ready"]),"simulated alternatives never change a committed route");
        var focused=await Act(book,charged,progress.Routes[1].NextStep);
        Check.That(ReaderPlans.For(book,focused)!.Intentions.Single().ReadyAction=="on","the actual goal is now eligible");
        var lit=await Act(book,focused,"carry out 1");
        Check.That(lit.State.SceneId=="light" && lit.State.Turns[^1].Comparison is {DifferentEndings:>0},
            "an earned choice reaches an optional ending");
        var compound="I leave the room quietly, taking the letter without attracting attention.";
        var combined=await Act(book,opening,compound);
        Check.That(combined.State is {Revision:1,Minute:3,SceneId:"home"} &&
            combined.State.PersonalItems.Single() is {SourceId:"sheet",HolderId:"protagonist",Placement:null} &&
            combined.Moments[^1].Text.Contains("letter") && combined.Moments[^1].Text.Contains("threshold"),
            "two compatible activities share one movement, one clock and one effect");
        var restored=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(combined))!;
        Check.That(restored.State.PersonalItems[0].Id==combined.State.PersonalItems[0].Id &&
            opening.State.PersonalItems.Count==0 && original.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(opening)),
            "a joint action retains custody and never mutates its parent");
        foreach(var blocked in new[]{Edition(witness:true),Edition(quiet:false)})
        {
            var start=Open(blocked);
            await Check.ThrowsAsync<InvalidOperationException>(()=>Act(blocked,start,compound),"cannot silently omit a guard");
            Check.That(start.State.Revision==0 && start.State.PersonalItems.Count==0,"a failed condition commits nothing");
        }
        await Check.ThrowsAsync<InvalidOperationException>(()=>Act(book,opening,"Leave the room while taking the missing parcel"),
            "a concurrent action cannot conjure an unobserved prop");
        var findings=new RequestReview();
        findings.Observe("Inspect the private locket",new UnmatchedAction(false));
        findings.Observe("Inspect the other private locket",new UnmatchedAction(false));
        findings.Observe("Ask the visitor",new ClarificationNeeded(["Talk to the visitor"]));
        findings.Observe("Move",null);
        Check.That(findings.Attempts==4 && findings.Findings()[0] is {Operation:"observation",Count:2} &&
            !JsonSerializer.Serialize(findings.Findings()).Contains("locket"),"weakness summaries keep counts without requests");
        var impact=ChoiceImpact.Compare([
            new(5,5,5,"different visits",["scene"],["eligible actions"]),
            new(5,7,5,"matched later visit",[],["eligible actions"]),
            new(20,20,20,"same visit",[],[]),new(100,null,100,"unreached",[],[])],false);
        Check.That(impact is {Matched:2,ChangedEligibility:1,Rejoined:true,Unreached:1},
            "different timing cannot double count an aligned choice or erase later reconvergence");
        Console.WriteLine("Passed causal explanations, goal planning, concurrent actions, protected forecasts, weakness diagnosis and branch impacts.");
    }
}
