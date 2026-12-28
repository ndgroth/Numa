using System.Text.Json;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class RelationshipDevelopmentChecks
{
    private const string Purpose="Jules wants the duplicate for a private collection.";
    private const string Impression="The entire visit should seem like a routine cleaning.";
    private const string Challenge="Sam circled the second entry in the ledger.";
    private const string Ordinary="Sam rubbed a smudge off the second entry.";
    private const string Cleared="Sam struck the duplicate entry from the page.";
    private const string Cover="Jules wrapped the spare plate in a polishing cloth.";
    private const string RecordCloth="Sketch the outline of the cloth";

    private static Project AudienceProject(int? blocked=null,int funds=2)
    {
        var fixture=ExpectationProject();
        var draft=fixture.Draft;
        if (blocked is int chapter)
        {
            var scene=draft.Scenes[chapter-1];
            // Separate sightlines. Sam may miss Jules's reply. Jules may
            // instead miss Sam's challenge or the subsequent correction.
            var (observer,speaker)=chapter==1 ? ("assistant","artist") : ("artist","assistant");
            draft.Scenes[chapter-1]=scene with { World=new()
            {
                Social=new() { Attention=[new(new(observer,scene.Passage) { SpeakerId=speaker,Barrier="wall" },
                    "source",scene.Evidence[0])] }
            }};
        }
        draft.Situations.Add(new("fund","artist","Plate credits"){InitialValue=funds,Minimum=0,Maximum=2});
        return fixture;
    }

    private static DevelopmentPlan GuardedPlan(Project fixture,bool misread=false)
    {
        var sites=fixture.Review.Sites(fixture.Draft,fixture.Profile).ToList();
        return new ResponseDevelopmentForm
        {
            Enabled=true,CounterTrait=Counter,Shift=2,Topic="velin",Order=7,Cue=Cue,Delay=3,
            RecallOrder=10,RecallCue=Return,
            Pursue=new(){Action=Proceed,Label=Use,Outcome="Kim noted the second plate."},
            Reconsider=new(){Action=Hold,Label=Recall,Outcome="Kim noted the time of the last sitting."},
            Tactic=new(){Action=Cover,Label=RecordCloth,Outcome="Kim put the sketch in the register.",Minutes=2,
                Account="fund",Amount=1,Trust=-1},
            Concealment=new()
            {
                Enabled=true,Aim=Purpose,Impression=Impression,ObserverId="assistant",Tell="held up the shutter release",
                Probe=sites.FindIndex(x=>x.Label==FirstMark),ProbeCue="raised the brass marker",
                Challenge=Challenge,Ordinary=Ordinary,Misread=misread,
                Correction=sites.FindIndex(x=>x.Label==SecondMark),CorrectionCue="tied the cord",
                Acknowledgement=Cleared,WatchMinutes=8
            }
        }.Plan(n=>sites[n!.Value])!;
    }

    private static async Task ConcealmentAsync()
    {
        static PublishedBook Compile(Project fixture,DevelopmentPlan plan)
        {
            var approved=Approve(fixture,plan);
            var restored=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.SerializeToUtf8Bytes(approved))!;
            fixture.Review.Validate(restored);
            var package=EditionCompiler.Rehearse(restored,fixture.Source,Roles);
            Check.That(package.Book.FormatVersion==BookEdition.SubtextFormat &&
                package.Book.EventRules.Count(e=>e.Initiative?.Relationship?.Guarded==true)==1,
                "a reviewed guarded tactic compiles in format 53");
            return new(package.Book,package.Guide,"guarded",new Dictionary<string,string>());
        }
        var project=AudienceProject();
        var plan=GuardedPlan(project);
        var book=Compile(project,plan);
        static PublishedBook Variant(int? blocked,bool misread=false,int funds=2)
        {
            var fixture=AudienceProject(blocked,funds);
            return Compile(fixture,GuardedPlan(fixture,misread));
        }
        static async Task<SavedRun> Decide(PublishedBook edition,bool correct=false,bool refuse=false,
            bool wait=false,bool ask=true,string opening=Signal)
        {
            var before=await Play(edition,Open(edition),opening,ask ? FirstMark : LeaveAlone,
                correct ? SecondMark : LeaveAlone,LeaveAlone,LeaveAlone);
            if (wait) before=await Play(edition,before,Linger);
            before=await Play(edition,Reload(before),LeaveAlone);
            if (refuse) before=await Play(edition,before,Decline);
            return Reload(await Play(edition,before,Delay));
        }
        static bool Shows(SavedRun run,int revision,string text)=>run.Moments[revision].Text.Contains(text,StringComparison.Ordinal);
        static decimal Funds(SavedRun run)=>Situations.Last(run.State,"fund")!.Value!.Value;
        var guarded=await Decide(book);
        Check.That(Shows(guarded,2,Challenge) && !Shows(guarded,2,Ordinary) && Shows(guarded,7,Cover) &&
            Funds(guarded)==1 && SocialDynamics.Attitude(guarded.State,"portrait","artist").Trust==-1,
            "two sightlines create a public challenge and a guarded, costly choice");
        var unseen=await Decide(Variant(1));
        Check.That(Shows(unseen,2,Ordinary) && Shows(unseen,7,Proceed) && Funds(unseen)==2,
            "an observer who missed the revealing gesture gives an ordinary reaction");
        var blocked=Variant(2);
        var unaware=await Decide(blocked);
        Check.That(Shows(unaware,2,Challenge) && Shows(unaware,7,Proceed) &&
            unaware.State.Turns[1].Response?.ReplyObservation?.WitnessId==null,
            "the observer can be suspicious without the actor learning it");
        var ambiguous=Variant(1,true);
        var alarm=await Decide(ambiguous);
        Check.That(Shows(alarm,2,Ordinary) && Shows(alarm,7,Cover),
            "an explicitly ambiguous ordinary reaction can provoke a false alarm");
        var settled=await Decide(book,correct:true);
        Check.That(Shows(settled,3,Cleared) && Shows(settled,7,Proceed) && Funds(settled)==2,
            "a witnessed acknowledgment settles both readings");
        var missed=Variant(3);
        var stillGuarded=await Decide(missed,correct:true);
        Check.That(Shows(stillGuarded,3,Cleared) && Shows(stillGuarded,7,Cover),
            "settling the observer's suspicion cannot silently settle the actor's belief");
        static SocialDecision? Ask(PublishedBook edition,SavedRun run,string person) =>
            edition.Book.ResponseIndex!.LaterReply(edition.Book,edition.Scene(run.State.SceneId),run.State,person,"velin");
        Check.That(Ask(blocked,unaware,"assistant")==SocialDecision.AskForEvidence &&
            Ask(ambiguous,alarm,"assistant")==null && Ask(missed,stillGuarded,"assistant")==SocialDecision.Clarify,
            "the observer's own answer depends on what that observer saw, independently of the actor's tactics");
        var quiet=await Decide(book,ask:false,correct:true);
        Check.That(!Shows(quiet,3,Cleared) && Shows(quiet,7,Proceed),
            "the actor cannot infer an unexpressed suspicion and a skipped exchange has no automatic repair");
        var noSource=await Decide(book,opening:Skip);
        Check.That(!Shows(noSource,2,Challenge) && !Shows(noSource,2,Ordinary) && noSource.State.Events.Count==0,
            "no competing response or observer reaction depends on a skipped opening");
        var late=await Decide(book,wait:true);
        Check.That(Shows(late,2,Challenge) && Shows(late,8,Proceed),"the alarm expires in story time");
        var stopped=await Decide(book,refuse:true);
        var poor=await Decide(Variant(null,funds:0));
        Check.That(Shows(stopped,8,Hold) && Funds(stopped)==2 && Shows(poor,7,Hold) && Funds(poor)==0,
            "a refusal or an unaffordable tactic leaves only the safe retreat");
        var after=await Play(book,guarded,Leave,LeaveAlone,Trigger,Later);
        var afterRepair=await Play(book,settled,Leave,LeaveAlone,Trigger,Later);
        Check.That(Shows(after,10,Other) && Shows(afterRepair,10,Changed) && Can(book,after,RecordCloth) &&
            !Can(book,after,Use) && !Can(book,afterRepair,RecordCloth) && Can(book,afterRepair,Use),
            "guarded conduct changes a later reply and earns its own observed consequence");
        var taken=Reload(await Play(book,after,RecordCloth));
        Check.That(!Can(book,taken,RecordCloth) && taken.State.Minute==5,
            "the earned response survives reload and can be taken once");
        var fork=ReaderLibrary.ForkSnapshot(taken,2);
        var replay=await Play(book,fork,SecondMark,LeaveAlone,LeaveAlone,LeaveAlone,Delay);
        Check.That(Shows(replay,7,Proceed) && Funds(replay)==2,"a repaired fork does not inherit the original guarded cost");
        var prior=ReaderLibrary.ForkSnapshot(taken,1);
        var item=StoryEngine.Suggest(book.Book,prior.State).Single(a=>a.Label==FirstMark);
        var selected=await PreviewNavigation.AdvanceAsync(book,prior,item.Id,null,()=>null);
        Check.That(Shows(selected,2,Challenge) &&
            selected.State.Turns[1].Response?.Matches(taken.State.Turns[1].Response)==true &&
            !StoryWriter.CanNarrate(book.Book,book.Scene(prior.State.SceneId),item,
                selected.State.Turns[1],selected.State,true),"menu and typed reactions share a preserved, visible receipt");
        var json=JsonSerializer.Serialize(book.Book)+JsonSerializer.Serialize(taken);
        Check.That(!json.Contains(Purpose) && !json.Contains(Impression) && !json.Contains(Private),
            "private purpose and intended impression never enter the package or save");
        await GuardedJournalAsync(book.Book);
        var hidden=plan.Concealment!;
        Check.Throws<InvalidDataException>(()=>Compile(project,plan with {Concealment=hidden with {ObserverId="artist"}}),
            "the observer must be a third person");
        Check.Throws<InvalidDataException>(()=>Compile(project,plan with {Concealment=hidden with {Tell="invented gesture"}}),
            "the initial revealing gesture must occur in the reviewed reply");
        Check.Throws<InvalidDataException>(()=>Compile(project,plan with {Concealment=hidden with {Challenge=Purpose}}),
            "the observer cannot recite the hidden purpose");
        Check.Throws<BookValidationException>(()=>ResponseIndex.Bind(book.Book,book.Book.Responses!,BookEdition.ExpectationFormat),
            "earlier editions cannot silently opt into the new strategy");
        var edited=Approve(project,plan);
        edited.Scenes[1].Choices[0]=edited.Scenes[1].Choices[0] with {Outcome="Kim raised the brass marker differently."};
        Check.Throws<InvalidDataException>(()=>ResponseReview.Compile(edited),"changed gestures invalidate the plan approval");
        Console.WriteLine("Passed observer suspicion, unseen challenges, false alarms, corrections, guarded tactics, cost, refusal and later choices.");
    }

    private static async Task GuardedJournalAsync(BookEdition book)
    {
        var root=Directory.CreateTempSubdirectory("numa-guarded-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(root.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            foreach (var action in new[] {Signal,FirstMark,LeaveAlone,LeaveAlone,LeaveAlone,LeaveAlone,Delay,
                Leave,LeaveAlone,Trigger,Later,RecordCloth})
                view=await reader.CustomAsync(view.Id,view.Revision,action,view.SubmissionId);
            var restored=await reader.GetAsync(view.Id);
            var trail=reader.ReviewDecisions(restored).Trace(12);
            Check.That(trail.Steps.Select(step=>step.Turn).SequenceEqual([1,7,12]) &&
                restored.History[2].Text.Contains(Challenge) && restored.History[7].Text.Contains(Cover) &&
                !JsonSerializer.Serialize(trail).Contains(Purpose),
                "the ordinary reader journal links only the visible actions and the earned recollection");
        }
        finally {root.Delete(true);}
    }
}
