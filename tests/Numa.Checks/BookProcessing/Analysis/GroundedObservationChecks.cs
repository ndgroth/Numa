using Numa.Core;
using Numa.Web.Services;
using Numa.BookStudio;
using System.Text.Json;

namespace Numa.Checks;

internal static class GroundedObservationChecks
{
    private const string First="A copper dial hangs by the ladder.";
    private const string Second="Une perle blanche brille sur le banc.";
    private const string Final="A folded sail lies beside the hatch.";
    private const string Text=First+"\n\n"+Second+"\n\n"+Final;
    private static int Middle=>First.Length+2+Second.Length;

    private static BookEdition Edition()=>new()
    {
        Id="soundings",FormatVersion=12,Edition="1.0",Title="Soundings",Description="A night passage.",
        Author="Fixture",Cover="cover.png",StartScene="deck",IncidentalPolicy=new(),
        NarrativeStyle=new(){Tense="Present",Perspective="Third person",Tone="Quiet"},
        Facts=[new(){Id="rung",Kind="event",Label="The bell has rung."},
            new(){Id="counted",Kind="event",Label="The ropes have been counted."}],
        Situations=[new("stops","source-narrator","Stops")],
        Scenes=[
            new()
            {
                Id="deck",Chapter=1,Title="Aboard",Location="Deck",ViewpointId="source-narrator",
                ViewpointName="The account",Passage=Text,
                Interventions=[new("p1",First.Length,"bell"),new("p2",Middle,"ropes")],
                SourceSituations=[new(First.Length,First,new("stops"){Initialize=1}),
                    new(Middle,Second,new("stops"){Set=2,Follows=1}),new(Text.Length,Final,new("stops"){Set=3,Follows=2})],
                Actions=[
                    new(){Id="bell",Label="Ring the bell",Passage="One note carries.",Add=["rung"],Forbids=["rung"]},
                    new(){Id="ropes",Label="Count the ropes",Passage="There are four.",Add=["counted"],Forbids=["counted"]},
                    new(){Id="land",Label="Go ashore",Passage="The boat stops.",To="home"}
                ]
            },
            new(){Id="home",Chapter=2,Title="Home",Location="Shore",Passage="A boat passes.",Ending=true,
                ViewpointId="source-narrator",ViewpointName="The account"}
        ]
    };

    internal static async Task RunAsync()
    {
        var book=Edition();
        var edition=new PublishedBook(book,new(),"example",new Dictionary<string,string>());
        var opening=PreviewNavigation.Open(edition,StoryEngine.Start(book));
        Task<SavedRun> Try(SavedRun run,string action,int part=0)=>
            PreviewNavigation.AdvanceAsync(edition,run,null,action,()=>null,sourcePart:part);
        async Task Denied(SavedRun run,string action,int part=0)
        {
            var before=JsonSerializer.SerializeToUtf8Bytes(run);
            try { await Try(run,action,part); }
            catch(InvalidOperationException)
            {
                Check.That(before.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(run)),"a rejected inspection preserves its parent");
                return;
            }
            throw new InvalidDataException("A missing or unread detail reached the observer.");
        }
        foreach(var request in new[]{"Examiner la perle","Study the sail","Inspect the dial with a torch",
            "Inspect the dial for a code","Inspect the dial and take it","Inspect the blue dial","Count the ropes"})
            await Denied(opening,request);
        var studied=await Try(opening,"Inspect the copper dial");
        Check.That(studied.State.Revision==1 && studied.State.Studies.Single().Evidence==First &&
            studied.State.Minute==0 && studied.State.Facts.Count==0 && studied.State.PersonalItems.Count==0 &&
            studied.State.CharacterMemories.Count==0 && studied.State.SituationHistory.Count==0 &&
            studied.Moments[0].JournalText==First && SourceReading.FinalPart(edition,studied)==2 &&
            !PassageLayout.VisibleText(edition,studied).Contains(Second),"a citation preserves the first decision and withholds the next segment");
        var restored=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(studied))!;
        await Denied(restored,"Inspect the sail");
        var repeated=await Try(restored,"Inspect the dial");
        Check.That(repeated.State.Studies.Count==1 && SourceReading.FinalPart(edition,repeated)==2,
            "a second citation does not duplicate evidence or consume a marker");
        var rung=await Try(repeated,"Ring the bell");
        Check.That(rung.State.Facts.SequenceEqual(["rung"]) && rung.State.SituationHistory.Single().Value==1 &&
            SourceReading.FinalPart(edition,rung)==1,"the original decision can still fire exactly once");
        var pearl=await Try(rung,"Examiner la perle blanche");
        Check.That(pearl.State.Studies.Last().Evidence==Second && !PassageLayout.VisibleText(edition,pearl).Contains(Final),
            "a French request can cite the current sentence after a decision without exposing the suffix");
        await Denied(pearl,"Inspect the sail");
        var sail=await Try(pearl,"Inspect the folded sail",SourceReading.FinalPart(edition,pearl));
        Check.That(sail.State.Studies.Last().Evidence==Final && sail.State.SituationHistory.Count==1 &&
            SourceReading.FinalPart(edition,sail)==0,"a completed source section may cite the last paragraph");
        var ending=await Try(sail,"Go ashore");
        Check.That(ending.State.SceneId=="home" && ending.State.SituationHistory.Last().Value==3 &&
            opening.State.Revision==0,"a completed reading still advances and an earlier branch is unaffected");

        var ordinary=IntentCorpus.Edition(false);
        var start=StoryEngine.Start(ordinary);
        const string main="Mira’s string of shells remains on the low wall";
        const string visible=main+", which might fall before dusk.";
        var found=SceneObservation.TryObserve(ordinary,new(),start,"Inspect Mira's string of shells.",visible);
        Check.That(found?.State.Studies.Single().Evidence==main &&
            SceneObservation.TryObserve(ordinary,new(),start,"Inspect the wall.",$"“{visible}”") == null &&
            SceneObservation.TryObserve(ordinary,new(),start,"Inspect the tablet.", "A tablet might rest here, which would be strange.") == null,
            "the independently stated main clause is evidence and the speculative relative clause is not");
        const string shown="One striped pennant flutters above the steps.";
        try
        {
            SceneObservation.TryObserve(ordinary,new(),start,"Inspect the fluttering flag",shown);
            throw new InvalidDataException("A related description needs explicit confirmation.");
        }
        catch(ClarificationNeeded question)
        {
            var again=SceneObservation.TryObserve(ordinary,new(),start,question.Options.Single(),shown);
            Check.That(again?.State.Studies.Single().Evidence==shown && start.Revision==0,
                "a predicate can suggest a different visible name but the player makes the choice");
        }
        Check.That(SceneObservation.TryObserve(ordinary,new(),start,"Inspect the fluttering flag",
            shown+" A flag lies on the floor.")==null &&
            SceneObservation.TryObserve(ordinary,new(),start,"Inspect the fluttering flag",
            shown+" An apron flutters over the chair.")==null,
            "a known conflicting target or multiple subjects cannot be replaced by an inferred noun");
        foreach(var uncertain in new[]{"“A copper dial hangs by the ladder.","A copper dial hangs by the ladder.”","« Une perle blanche brille sur le banc.",
            "A copper dial might hang by the ladder.","A copper dial is hidden by the ladder."})
            Check.That(SceneObservation.TryReadSource(book,new(),opening.State,
                uncertain.StartsWith('«') ? "Examiner la perle" : "Inspect the copper dial",uncertain)==null,
                "a quotation fragment, guess or concealment cannot justify an inspection");
        Console.WriteLine("Passed source-window evidence, repeated local inspections, preserved markers and end-of-section continuity.");
    }
}
