using System.Text.Json;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class RelationshipDevelopmentChecks
{
    private const string Hope="The artist privately expects a long association.";
    private const string Fear="The artist privately fears an empty exhibition.";
    private const string FirstMark="Set the brass marker upright";
    private const string SecondMark="Tie the cord to the frame";
    private const string Doubt="Turn the contract over";
    private const string Reverse="Uncover the old marker";
    private const string RepairDoubt="Lay the signed copy alongside";
    private const string RepairReverse="Remove the obsolete marker";
    private const string LeaveAlone="Continue without touching anything";
    private const string Linger="Walk the long corridor";
    private const string Trial="Jules laid out a single test strip.";

    private static Project ExpectationProject(int? blocked=null)
    {
        var fixture=Fixture();
        string[] lines=[
            "Jules watched Kim lift the blue flag.",
            "Jules examined a brass marker beside Kim.",
            "Jules laid a cord across the frame.",
            "Kim and Jules bent over the contract.",
            "Jules stood by a cloth covering the old marker.",
            "The signed copy lay in the drawer by Jules.",
            Cue,
            "Kim and Jules stood beside the two markers.",
            "Jules watched Kim hold up the invitation.",
            Return];
        var source=new ImportedBook("portrait.md",new string('d',64),lines.Length,lines.Select((line,i)=>
            new ImportedChapter(i+1,$"Session {i+1}",[new($"p{i+1}",i+1,i+1,line)])).ToArray(),[]);
        StudioEvidence Cite(int chapter)=>new($"p{chapter}",lines[chapter-1]);
        static SceneChoice Choice(string label,string outcome,bool local=false) =>
            new(label,outcome,"",null,null,"",""){Local=local};
        AdaptedScene Room(int n,params SceneChoice[] choices)
        {
            var scene=new AdaptedScene(n,n,"portrait",$"Session {n}","Studio",lines[n-1],
                n<10 ? ["artist","assistant"] : [],[],[Cite(n)],[],[..choices])
            {
                Participants=n<10 ? [new("artist",true,null,[Cite(n)]) {HearsSpeech=true,CanConverse=true},
                    new("assistant",true,null,[Cite(n)]){HearsSpeech=true,CanConverse=true}] : []
            };
            if (n==blocked) scene=scene with {World=new()
            {
                Social=new() {Attention=[new(new("artist",lines[n-1]) {SpeakerId="portrait",Barrier="wall"},"source",Cite(n))]}
            }};
            return scene;
        }
        AdaptedScene Evidence(int n,string label,string outcome)=>
            Room(n,Choice(label,outcome),Choice(LeaveAlone,"Kim walked past."));
        var draft=fixture.Draft with { Scenes=[
            fixture.Draft.Scenes[0],
            Evidence(2,FirstMark,"Kim raised the brass marker."),
            Evidence(3,SecondMark,"Kim tied the cord to the frame."),
            Evidence(4,Doubt,"Kim turned the contract face down."),
            Evidence(5,Reverse,"Kim uncovered the older marker."),
            Room(6,Choice(RepairDoubt,"Kim displayed the signed copy."),Choice(LeaveAlone,"Kim walked past."),
                Choice(Linger,"Kim walked the length of the corridor.",true) with {Minutes=10}),
            Room(7,Choice(Delay,"Kim heard the third chime.",true) with {Minutes=3},
                Choice("Correct the signal","Kim lowered the blue flag.",true),
                Choice(Decline,"Kim refused the next sitting.",true) with
                {ChoiceEvidence=Cite(7),Participation=new(new("artist","velin","by the curtain"),"refused","refused the next sitting")},
                Choice(Leave,"Kim walked to the gallery.")),
            Evidence(8,RepairReverse,"Kim lifted away the older marker."),
            Room(9,Choice(Trigger,"Kim lifted the invitation.",true),Choice(Later,"Kim turned to the catalogue.")),
            Room(10,Choice("Shut the register","Kim shut the book."))]};
        var profile=fixture.Profile with {ToChapter=9,CitedChapters=[1,2,3,4,5,6,7,8,9]};
        return new(draft,source,new(new(1,[profile],[])),profile);
    }

    private static DevelopmentPlan Predict(Project fixture)
    {
        var sites=fixture.Review.Sites(fixture.Draft,fixture.Profile).ToList();
        ExpectationRow Row(string label,string cue,string effect,int weight=1,int? addresses=null)=>
            new(){Site=sites.FindIndex(site=>site.Label==label),Cue=cue,Effect=effect,Weight=weight,EarlierRow=addresses};
        return new ResponseDevelopmentForm
        {
            Enabled=true,CounterTrait=Counter,Shift=1,Topic="velin",Order=7,Cue=Cue,Delay=3,
            RecallOrder=10,RecallCue=Return,UseCompromise=true,
            Pursue=new(){Action=Proceed,Cost=2,Label=Use,Outcome="Kim noted the second plate."},
            Reconsider=new(){Action=Hold,Label=Recall,Outcome="Kim noted the time of the last sitting."},
            Compromise=new(){Action=Trial,Label=Consider,Outcome="Kim compared both impressions."},
            Expectations=new()
            {
                Hope=Hope,Concern=Fear,FadeMinutes=10,Evidence=[
                    Row(FirstMark,"raised the brass marker","supports"),
                    Row(SecondMark,"tied the cord","supports"),
                    Row(Doubt,"contract face down","challenges",2),
                    Row(Reverse,"uncovered the older marker","reconsiders",2,1),
                    Row(RepairDoubt,"displayed the signed copy","resolves",addresses:3),
                    Row(RepairReverse,"lifted away the older marker","resolves",addresses:4)]
            }
        }.Plan(n=>sites[n!.Value])!;
    }

    private static async Task NpcExpectationsAsync()
    {
        var project=ExpectationProject();
        var plan=Predict(project);
        PublishedBook Compile(Project fixture,DevelopmentPlan proposal,int? expires=null)
        {
            var approved=Approve(fixture,proposal,expires);
            var package=EditionCompiler.Rehearse(approved,fixture.Source,Roles);
            Check.That(package.Book.FormatVersion==BookEdition.ExpectationFormat &&
                package.Book.Responses!.Single(r=>r.DevelopmentPlan!=null).DevelopmentPlan!.Expectations?.Encounters.Count==6,
                "format 52 keeps the six reviewed signal references");
            return new(package.Book,package.Guide,"npc-expectations",new Dictionary<string,string>());
        }
        var book=Compile(project,plan);
        static async Task<SavedRun> Reach(PublishedBook published,params string[] steps)
        {
            var before=await Play(published,Open(published),Signal);
            return await Play(published,Reload(before),steps);
        }
        static string Last(SavedRun run)=>run.Moments[^1].Text;
        static StoryOccurrence Result(SavedRun run)=>run.State.Events.Single(e=>e.Outcome==EventOutcome.Applied);
        var first=await Reach(book,FirstMark,LeaveAlone,LeaveAlone,LeaveAlone,LeaveAlone,Delay);
        var both=await Reach(book,FirstMark,SecondMark,LeaveAlone,LeaveAlone,LeaveAlone,Delay);
        var mixed=Reload(await Reach(book,FirstMark,SecondMark,Doubt,LeaveAlone,LeaveAlone,Delay));
        Check.That(Last(first).Contains(Hold) && Last(both).Contains(Proceed) && Last(mixed).Contains(Trial) &&
            Result(mixed).ResolvedMinute==3,"distinct actions accumulate and contradictory expectations select the third initiative");
        var repaired=await Reach(book,FirstMark,SecondMark,Doubt,LeaveAlone,RepairDoubt,Delay);
        Check.That(Last(repaired).Contains(Proceed),"a witnessed repair settles just its own concern");
        var changed=Reload(await Reach(book,FirstMark,SecondMark,LeaveAlone,Reverse,LeaveAlone,Delay));
        var ongoing=await Play(book,changed,Leave,LeaveAlone);
        var settled=await Play(book,changed,Leave,RepairReverse);
        SocialDecision? Answer(SavedRun run)=>book.Book.ResponseIndex!.LaterReply(book.Book,
            book.Scene(run.State.SceneId),run.State,"artist","velin");
        Check.That(Answer(ongoing)==SocialDecision.AskForEvidence && Answer(settled)==SocialDecision.Clarify,
            "a later witnessed correction can leave a disagreement open or resolve it after the scheduled decision");
        Check.That(Last(await Play(book,ongoing,Trigger)).Contains(Other) &&
            Last(await Play(book,settled,Trigger)).Contains(Changed),
            "the same later choice elicits a different real response after repair");
        var later=await Play(book,mixed,Leave,LeaveAlone,Later);
        Check.That(Can(book,later,Consider) && !Can(book,later,Recall) && !Can(book,later,Use),
            "only the initiative actually witnessed creates its personal consequence");
        var rollback=ReaderLibrary.ForkSnapshot(mixed,3);
        Check.That(Last(await Play(book,rollback,LeaveAlone,LeaveAlone,LeaveAlone,Delay)).Contains(Proceed),
            "forking before the contrary gesture removes its influence");
        var stopped=await Play(book,rollback,LeaveAlone,LeaveAlone,LeaveAlone,Decline,Delay);
        Check.That(Last(stopped).Contains(Hold),"a refusal outranks a strong positive expectation");
        var corrected=await Play(book,rollback,LeaveAlone,LeaveAlone,LeaveAlone,"Correct the signal",Delay);
        Check.That(corrected.State.Events.All(e=>e.Outcome!=EventOutcome.Applied),
            "a repair of the triggering exchange still cancels the entire initiative");
        var faded=await Play(book,rollback,LeaveAlone,LeaveAlone,Linger,LeaveAlone,Delay);
        Check.That(Last(faded).Contains(Hold) && Result(faded).ResolvedMinute==13,
            "elapsed story time reduces the influence of unreinforced observations");
        var absent=ExpectationProject(5);
        var blocked=Compile(absent,Predict(absent));
        var unseen=await Reach(blocked,FirstMark,SecondMark,LeaveAlone,Reverse,LeaveAlone,Delay);
        Check.That(Last(unseen).Contains(Proceed) && unseen.State.Turns[4].Response?.Witnesses.Contains("artist")!=true,
            "a reversal hidden by a wall cannot change the actor's expectations");
        var unseenRepair=ExpectationProject(6);
        var repairBook=Compile(unseenRepair,Predict(unseenRepair));
        Check.That(Last(await Reach(repairBook,FirstMark,SecondMark,Doubt,LeaveAlone,RepairDoubt,Delay)).Contains(Trial),
            "a hidden repair leaves conflicting expectations active");
        var skipped=await Reach(book,LeaveAlone,SecondMark,LeaveAlone,Reverse,LeaveAlone,Delay);
        Check.That(Last(skipped).Contains(Hold),"a reversal has no independent force when the original gesture was skipped");
        var firstStep=await Reach(book,FirstMark);
        var before=ReaderLibrary.ForkSnapshot(firstStep,1);
        var site=book.Scene(before.State.SceneId);
        var option=StoryEngine.Suggest(book.Book,before.State).Single(a=>a.Label==FirstMark);
        var chosen=await PreviewNavigation.AdvanceAsync(book,before,option.Id,null,()=>null);
        Check.That(chosen.State.Turns[^1].Response?.Matches(firstStep.State.Turns[^1].Response)==true &&
            Last(chosen)==Last(firstStep),"menu and typed inputs leave the same witnessed evidence");
        Check.That(!StoryWriter.CanNarrate(book.Book,site,site.Actions.Single(a=>a.Label==FirstMark),
            firstStep.State.Turns[^1],firstStep.State,true),"the visible signal must survive a request for dynamic prose");
        var json=JsonSerializer.Serialize(book.Book)+JsonSerializer.Serialize(mixed);
        Check.That(!json.Contains(Hope) && !json.Contains(Fear) && !json.Contains(Aim),
            "private forecasts and profile wording stay out of packages and saves");
        var prediction=plan.Expectations!;
        var items=prediction.Evidence;
        DevelopmentPlan Replace(int i,ExpectationEvidence edited)=>plan with
        { Expectations=prediction with {Evidence=items.Select((e,n)=>n==i ? edited : e).ToArray()} };
        Check.Throws<InvalidDataException>(()=>Compile(project,Replace(1,items[0])),"one decision cannot count twice");
        Check.Throws<InvalidDataException>(()=>Compile(project,Replace(4,items[4] with {EarlierOrder=8})),
            "a repair cannot settle a future encounter");
        Check.Throws<InvalidDataException>(()=>Compile(project,Replace(0,items[0] with {Cue="A wholly invented gesture."})),
            "a forecast needs an exact action quote");
        Check.Throws<InvalidDataException>(()=>Compile(project,plan with { Pursue=plan.Pursue with {Action=Hope} }),
            "an exact private forecast cannot be copied into an actor's visible gesture");
        Check.Throws<BookValidationException>(()=>Compile(project,plan with
            { Expectations=prediction with {Evidence=[items[0],items[1]]} }),
            "an expectation-only mixed option needs potentially conflicting observations");
        Check.Throws<BookValidationException>(()=>ResponseIndex.Bind(book.Book,book.Book.Responses!,BookEdition.TreatmentFormat),
            "an older format cannot contain the new evidence references");
        var expired=Compile(project,plan,expires:3);
        var late=await Reach(expired,FirstMark,SecondMark,LeaveAlone,LeaveAlone,LeaveAlone,Delay);
        Check.That(late.State.Events.All(e=>e.Outcome!=EventOutcome.Applied),
            "reinforcement cannot prolong the approved response's own deadline");
        var changedIdentity=rollback with {State=rollback.State with
        {
            ExperienceHistory=[new(3,0,rollback.State.SceneId,"artist","person","identity","hidden","Stranger")
                {SubjectId="portrait"}]
        }};
        var stranger=await Play(book,changedIdentity,LeaveAlone,LeaveAlone,LeaveAlone,Delay);
        Check.That(stranger.State.Events.All(e=>e.Outcome!=EventOutcome.Applied),
            "a change of identity breaks the observer's chain of evidence");
        var altered=Approve(project,plan);
        var restored=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.SerializeToUtf8Bytes(altered))!;
        project.Review.Validate(restored);
        Check.That(ResponseReview.Compile(restored)!.Single(r=>r.DevelopmentPlan!=null)
            .DevelopmentPlan?.Expectations?.Encounters.Count==6,"the approved evidence survives a Studio draft reload");
        altered.Scenes[1].Choices[0]=altered.Scenes[1].Choices[0] with {Outcome="Kim raised the brass marker much later."};
        Check.Throws<InvalidDataException>(()=>ResponseReview.Compile(altered),"changed outcomes invalidate expectation approval");
        Console.WriteLine("Passed NPC expectations, direct observation, conflicting motives, repairs, fading, refusal, forks and later behaviour.");
    }
}
