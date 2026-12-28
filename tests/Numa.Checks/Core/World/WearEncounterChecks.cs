using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class WearEncounterChecks
{
    private const string Pair="The black velins had a braided sole.";
    private const string Noise="One heel tapped on the rail.";
    private const string Crossing="On wet granite she needed one hand for the rope until she learnt the step.";
    private const string Invite="Give Asa the signal";
    private const string Change="Correct the signal";
    private const string Invitation="Vera tapped the velins once for Asa.";
    private const string Correction="Vera showed Asa that two taps meant a warning.";
    private const string First="She remembered wanting Asa to come closer.";
    private const string Second="She remembered warning Asa to stay away from the edge.";
    private const string Answer="Ask Asa about the invitation";
    private const string Warn="Check the safety rope";
    private const string Depart="Take the steps";
    private const string Walk="Cross the granite";
    private const string Train="Practise on the landing";
    private const string Leap="Cross without the rope";
    private const string Confidence="Ask who heard the signal";
    private const string Key="pair-ved";

    private static AdaptedScene Edit(AdaptedScene scene,string mode,string choice,string evidence,
        string? origin=null,string? reminder=null,bool first=false,bool restricted=false)
    {
        var fields=new Dictionary<string,StringValues>
        {
            ["articleEdit"]="yes",["articleMode"]=first ? "add" : "revise",
            ["profileKey"]="walker",["profileEvidence"]="0",["profileGrips"]="2",
            ["profileEndurance"]="5",["profilePosture"]="Standing",
            ["articleKey"]=Key,["articleName"]="velins",["articleQuote"]=Pair,
            ["articleMaterial"]="braided quorin",["articleRule"]=mode,["articleAction"]=choice,
            ["articleEvidence"]=evidence,["articleSense"]="hearing",["articlePartner"]="asa",
            ["articleEncounter"]=origin,["articleRecollection"]=reminder
        };
        if (first) fields["articleSound"]=Noise;
        if (mode=="reminder" && origin=="first")
        {
            fields["articleAttitude"]="trust";
            fields["articleMinimum"]="0";
        }
        if (mode=="movement")
        {
            fields["articleEnvironment"]="rain";
            fields["articleSkill"]="stride";
            if (restricted) fields["articleRequiresSkill"]="yes";
            else
            {
                fields["articleEffort"]="2";
                fields["articleGrips"]="1";
            }
        }
        return scene with { World=WardrobeEdit.Apply(scene,new FormCollection(fields)) };
    }

    private static (ImportedBook Source,StudioDraft Draft) Fixture()
    {
        const string earlier="Vera joined Asa at the landing. "+Pair+" "+Noise;
        const string later="Vera returned with Asa. "+Pair+" "+Noise+" "+Crossing;
        var source=new ImportedBook("Landing.md",new string('c',64),2,
            [new(1,"The landing",[new("p1",1,1,earlier)]),new(2,"The path",[new("p2",2,2,later)])],[]);
        var here=new StudioEvidence("p1",earlier);
        var there=new StudioEvidence("p2",later);
        static SceneChoice Local(string label,string text) => new(label,text,"",null,null,"","") { Local=true };
        static AdaptedScene At(int chapter,StudioEvidence evidence,List<SceneChoice> choices) =>
            new(chapter,chapter,"vera","Day "+chapter,"Landing",evidence.Quote,["asa"],[],[evidence],[],choices)
            { Participants=[new("asa",true,null,[evidence]) { HearsSpeech=true,CanConverse=true }] };
        var leave=new SceneChoice(Depart,"Vera took the steps.","",null,null,"","");
        var opening=At(1,here,[Local(Invite,Invitation),Local(Change,Correction),leave]);
        opening=Edit(opening,"encounter",Invite,Invitation,"first",first:true);
        opening=Edit(opening,"encounter",Change,Correction,"second");
        var next=At(2,there,[Local(Answer,"Vera asked about that day."),Local(Warn,"Vera tested the knot."),
            Local(Walk,"Vera crossed the granite."),Local(Train,"Vera rehearsed the step."),
            Local(Leap,"Vera left the rope behind."),Local(Confidence,"Vera glanced at the landing."),leave]) with
        {
            World=new()
            {
                Development=[new(new("stride","ability","Her step was uncertain.","Her footing felt secure.")
                    { Experiences=[new(Train,1)],Threshold=2 },"source",there)],
                Social=new() { Conversations=[new(new("confidence","signal",
                    [new("asa","vera","say","I told everyone about it.") { Intent="betray" }])
                    { ActionId=Confidence },"inferred",there)] }
            }
        };
        next=Edit(next,"reminder",Answer,Noise,"first",First,first:true);
        next=Edit(next,"reminder",Warn,Noise,"second",Second);
        next=Edit(next,"movement",Walk,Crossing);
        next=Edit(next,"movement",Leap,Crossing,restricted:true);
        return (source,new(new("Today","Landing",["Only the two walkers."],[],[here]),
            [new("vera","Vera",[],"Walker.","","",[here]),new("asa","Asa",[],"Walker.","","",[here])],
            [opening,next]));
    }

    internal static async Task RunAsync()
    {
        var (source,draft)=Fixture();
        var problems=EditionCompiler.Check(draft,source,["vera"]);
        Check.That(problems.Count==0,string.Join(" ",problems));
        var package=EditionCompiler.Rehearse(draft,source,["vera"]);
        var book=package.Book;
        var start=package.StartReading(book.Scenarios.Single().Id);
        bool Can(Reading state,string command) => StoryEngine.ResolveCustom(book,state,command)!=null;
        Reading Act(Reading state,string label) => EditionPlaytest.Restore(StoryEngine.Apply(book,state,
            StoryEngine.Available(book,state).Single(a=>a.Label==label).Id));
        var skipped=Act(start,Depart);
        var contact=Act(start,Invite);
        var first=Act(contact,Depart);
        var corrected=Act(Act(contact,Change),Depart);
        var path=book.FindScene(first.SceneId)!;
        Check.That(book.FormatVersion==BookEdition.ThematicFormat &&
            !Can(skipped,Answer) && !Can(skipped,Warn) && Can(first,Answer) && !Can(first,Warn) &&
            !Can(corrected,Answer) && Can(corrected,Warn) &&
            StoryEngine.Suggest(book,first) is { Count: <= 4 } menu && menu.Any(a=>a.Label==Answer) &&
            menu.Any(a=>a.Label==Depart) && StoryEngine.Suggest(book,corrected).Any(a=>a.Label==Warn) &&
            !PassageSafety.Allows(book,path,skipped,First) && !PassageSafety.Allows(book,path,corrected,First) &&
            !PassageSafety.Allows(book,path,first,Second) &&
            !Embodiment.Visible(book,path,skipped).Contains(First) &&
            SceneObservation.TryObserve(book,package.Guide,corrected,"listen")?.Action.Passage.Contains(Second)==true,
            "only a witnessed encounter explains the same sound, and a later correction supersedes the earlier reading");
        Check.That(!StoryWriter.CanNarrate(book,book.FindScene(start.SceneId)!,
            StoryEngine.Available(book,start).Single(a=>a.Label==Invite),contact.Turns[^1],contact,true),
            "preserve the identifying words of a contact during dynamic narration");
        var altered=first with { Turns=[first.Turns[0] with { Passage="A different outcome." },first.Turns[1]] };
        Check.That(!Can(altered,Answer),"an edited outcome cannot supply a remembered incident");
        var response=Act(first,Answer);
        var forged=response with { Turns=[..first.Turns,response.Turns[^1] with { Wear=new(null,2) }] };
        Check.Throws<InvalidOperationException>(()=>StoryEngine.ResolvedTurn(book,first,AnswerAction(first),forged),
            "a receipt from another decision must not authorize the remembered choice");
        StoryAction AnswerAction(Reading state) => StoryEngine.Available(book,state).Single(a=>a.Label==Answer);
        var betrayed=Act(first,Confidence);
        Check.That(!Can(betrayed,Answer) && !PassageSafety.Allows(book,path,betrayed,First) &&
            !Embodiment.Visible(book,path,betrayed).Contains(First) &&
            SocialDynamics.Attitude(betrayed,"vera","asa").Trust < 0 && Can(first,Answer),
            "a later betrayal changes the meaning for this observer without rewriting the earlier choice");
        var masked=draft with { Scenes=[draft.Scenes[0] with
            { World=draft.Scenes[0].World! with { Senses=new(["sight"],"source",draft.Scenes[0].Evidence[0]) } },
            draft.Scenes[1]] };
        var silent=EditionCompiler.Rehearse(masked,source,["vera"]);
        Check.That(StoryEngine.ResolveCustom(silent.Book,silent.StartReading(silent.Book.Scenarios.Single().Id),Invite)==null,
            "a listener without hearing cannot register the audible encounter");
        var wrong=draft with { Scenes=[draft.Scenes[0],Edit(draft.Scenes[1],"reminder",Warn,Noise,"missing","The stranger moved.")] };
        Check.Throws<BookValidationException>(()=>EditionCompiler.Rehearse(wrong,source,["vera"]),
            "a reminder cannot introduce a missing encounter");
        var rain=StoryEnvironment.Change(book,first,new("Rain","The granite is wet.","Rain begins.","rain",null,
            first.Revision+1) { Kind="rain" }).State;
        var tired=Act(Act(rain,Walk),Walk);
        var full=rain with { PersonalItems=[new(Guid.NewGuid(),"folio","vera",rain.SceneId),
            new(Guid.NewGuid(),"lamp","vera",rain.SceneId)] };
        var practised=Act(Act(tired,Train),Train);
        Check.That(Can(first,Leap) && !Can(rain,Leap) && !Can(full,Walk) && tired.BodyHistory[^1].Fatigue==4 &&
            !Can(tired,Walk) && Can(practised,Leap) && Can(practised,Walk) &&
            Act(practised,Walk).BodyHistory[^1].Fatigue==4 && Can(StoryEnvironment.Change(book,tired,null).State,Walk),
            "rain adds a material-specific movement cost and practice removes it without erasing fatigue");
        await JournalAsync(book);
        Associations(source,draft);
        await LayersAsync(source,draft);
        await AttentionAsync(source,draft);
        Console.WriteLine("Passed cited wardrobe encounters, changing meanings, movement, learned footing and reader journal.");
    }

    private static async Task JournalAsync(BookEdition book)
    {
        var temp=Directory.CreateTempSubdirectory("numa-material-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("walker"),writer,menus);
            var start=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            Task<ReadingView> Type(ReadingView v,string label) => reader.CustomAsync(v.Id,v.Revision,label,v.SubmissionId);
            var contact=await Type(start,Invite);
            var next=await Type(contact,Depart);
            var result=await Type(next,Answer);
            var restored=await reader.GetAsync(result.Id);
            var trace=reader.ReviewDecisions(restored).Trace(3);
            Check.That(trace.Steps.Select(s=>s.Turn).SequenceEqual([1,3]) &&
                trace.Steps.Last().Reason.Contains("remembered") && restored.History[3].EarlierChoiceTurn==1,
                "the saved reader journal links the recalled decision to its exact earlier encounter");
            var skip=await Type(await reader.ForkAsync(restored.Id,0),Depart);
            Check.That(skip.Choices.All(c=>c.Label!=Answer) && skip.Snapshot!.Save.State.Turns[0].Wear==null,
                "an earlier fork cannot inherit a later encounter");
        }
        finally { temp.Delete(true); }
    }
}
