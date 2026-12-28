using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    private const string Attend="Go inside the studio";
    private const string Imagine="Imagine what might happen";
    private const string Rehearse="Rehearse in silence";
    private const string Gesture="Lift the tuning card";
    private const string Stay="Check the second hand";
    private const string Listen="Listen through the refrain";
    private const string ReturnVisit="Walk back to the booth";
    private const string Look="Take in the detail";
    private const string Remember="Recall the earlier moment";
    private const string Collect="Sign for the spare reel";
    private const string Reschedule="Request another appointment";
    private const string Unspoken="She wanted to keep singing until the sun came up.";
    private const string Motive="Keep their unresolved dispute out of the accounts.";
    private const string Preparation="Roy put two coins on the counter.";
    private const string Completion="Roy sealed the new reel in a box.";
    private const string Trace="A sealed reel stood on the counter.";
    private const string Alternative="A blank appointment slip lay on the counter.";

    private static (ImportedBook Source,StudioDraft Draft) PrivateFixture()
    {
        var (_,draft)=Fixture();
        const string prelude="The lamp outside the studio glowed amber.";
        const string ending="The studio door opened on a silent booth.";
        string[] lines=[prelude,Opening,Later,ending];
        var source=new ImportedBook("reels.md",new string('a',64),4,lines.Select((line,i)=>
            new ImportedChapter(i+1,$"Session {i+1}",[new($"s{i+1}",i+1,i+1,line)])).ToArray(),[]);
        StudioEvidence Cite(int chapter) => new($"s{chapter}",lines[chapter-1]);
        static SceneChoice Choice(string label,string outcome,bool local=false,int minutes=0)=>
            new(label,outcome,"",null,null,"",""){Local=local,Minutes=minutes};
        AdaptedScene Scene(int i,string location,List<SceneChoice> choices)=>
            new(i,i,"ina",$"Session {i}",location,lines[i-1],[],[],[Cite(i)],[],choices);
        var booth=draft.Scenes[0];
        booth=booth with
        {
            Order=2,Chapter=2,Evidence=[Cite(2)],
            Participants=booth.Participants.Select(p=>p with {Evidence=[Cite(2)]}).ToList(),
            Choices=[Choice(Gesture,"Ina lifted the tuning card.",true),Choice(Stay,"Ina watched the clock.",true,2),
                Choice(Listen,"Ina heard the last note.",true,6),
                ..booth.Choices.Select(c=>c with { ChoiceEvidence=c.ChoiceEvidence==null ? null : Cite(2) })]
        };
        var plan=new ReactionPlan(1,"roy","velin","Roy replied to Ina","lifted the tuning card",Motive,12,
            "Keep the last coins for another rehearsal.",2,2,3,"Reel fund",3,2,Preparation,Completion,
            "Roy closed the till.",4,Trace,Alternative,1,2) {CompletionTrust=1,DeferralTrust=-1};
        draft=draft with
        {
            Setting=draft.Setting with { Evidence=[Cite(2)] },
            Cast=draft.Cast.Select(c=>c with {Evidence=[Cite(2)]}).ToList(),
            Scenes=[
                Scene(1,"Porch",[Choice(Attend,"Ina opened the studio door.")]),
                booth,
                Scene(3,"Office",[Choice(ReturnVisit,"Ina crossed the hall.",false,6)]),
                Scene(4,"Studio",[Choice(Collect,"Ina signed the form."),Choice(Reschedule,"Ina requested another day."),
                    Choice("Leave the booth","Ina turned away.")])],
            PrivateDecisions=[
                new("ina",2){Moment=new("rehearsed","closed booth","She tried out the rhythm in her head.",
                    "One more verse might settle the matter.","It might be too late to start again."),
                    EarlierOrder=1,ActAfterOrder=2,ActChoice=1,Reaction=plan},
                new("ina",3){Moment=new("witnessed","studio log","She noticed how thin the log had grown.",
                    "There might still be a page.","There might be no room at all.")},
                new("ina",4){Moment=new("remembered","silent booth","She could picture the log again.",
                    "Perhaps there was still time.","Perhaps the last page had gone."),EarlierOrder=3}]
        };
        var form = new FormCollection(new()
        {
            ["inner.kind"]="imagined",["inner.cue"]="glowed amber",["inner.thought"]="She pictured herself singing alone.",
            ["inner.hope"]="She might find her voice again.",["inner.fear"]="The notes might fail.",["inner.desire"]=Unspoken
        });
        return (source,PrivateDecisionEdit.Apply(draft,0,form));
    }

    internal static async Task PrivateOutcomesAsync()
    {
        var (source,draft)=PrivateFixture();
        PublishedBook Build(StudioDraft input)
        {
            var package=EditionCompiler.Rehearse(input,source,["ina"]);
            return new(package.Book,package.Guide,"reels",new Dictionary<string,string>());
        }
        StudioDraft Change(Func<ReactionPlan,ReactionPlan> adapt)=>draft with
        {
            PrivateDecisions=draft.PrivateDecisions!.Select(x=>x.Reaction is {} p ? x with { Reaction=adapt(p) } : x).ToList()
        };
        var published=Build(draft);
        var book=published.Book;
        var start=PreviewNavigation.Open(published,StoryEngine.Start(book,book.Scenarios.Single().Id));
        async Task<SavedRun> Play(SavedRun save,params string[] steps)
        {
            foreach(var label in steps)save=await PreviewNavigation.AdvanceAsync(published,save,null,label,()=>null);
            return save;
        }
        static SavedRun Roundtrip(SavedRun save)=>JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(save))!;
        bool Can(SavedRun save,string action)=>StoryEngine.ResolveCustom(book,save.State,action)!=null;
        Check.That(book.FormatVersion==BookEdition.TreatmentFormat && book.EventRules.Count==3 &&
            draft.Situations.Count==0 && book.Situations.Count==1,"private decisions compile without changing the editable resources");
        var noThought=await Play(start,Attend);
        Check.That(!Can(noThought,Gesture) && !Can(noThought,Rehearse) && Can(noThought,Leave),
            "a skipped possibility gives no rehearsal or real gesture");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(noThought,Rehearse),
            "an unearned rehearsal cannot be supplied by a typed request");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(noThought,Gesture),
            "the ordinary typed path cannot bypass the decision gate");
        var option=StoryEngine.Suggest(book,start.State).Single(a=>a.IsInterior);
        Check.That(!PassageSafety.AllowsBrief(book,book.ScenesById[start.State.SceneId],start.State,"The lamp was on."),
            "a short reading cannot omit the detail behind a private moment");
        var imagined=Roundtrip(await PreviewNavigation.AdvanceAsync(published,start,option.Id,null,()=>null));
        Check.That(imagined.State.Turns.Single().Interior is { Kind:"imagined",Owner:"ina" } &&
            imagined.State.Minute==start.State.Minute && imagined.State.CharacterMemories.Count==0 &&
            imagined.State.Facts.SequenceEqual(start.State.Facts) && imagined.State.PersonalItems.Count==0 &&
            !JsonSerializer.Serialize(imagined).Contains(Unspoken,StringComparison.Ordinal) &&
            !Can(imagined,Imagine),"a private moment creates no real inventory, knowledge or public prose");
        var booth=await Play(imagined,Attend);
        var rehearsed=Roundtrip(await Play(booth,Rehearse));
        Check.That(!Can(booth,Gesture) && Can(rehearsed,Gesture) && !Can(rehearsed,Perform) &&
            rehearsed.State.Events.Count==0 && rehearsed.State.Turns[^1].Interior?.EarlierRevision==1,
            "rehearsal enables a particular choice without agreement or a bystander response");
        var scheduled=Roundtrip(await Play(rehearsed,Gesture));
        var hiddenActor=rehearsed.State with { ExperienceHistory=[new(rehearsed.State.Revision,0,
            rehearsed.State.SceneId,"roy","person","identity","hidden","Stranger"){SubjectId="ina"}] };
        var unknown=StoryEngine.Apply(book,hiddenActor,StoryEngine.ResolveCustom(book,hiddenActor,Gesture)!);
        Check.That(unknown.Events.Count==0,"a signal from an unrecognized person cannot start the plan");
        var wrongOwner=rehearsed.State with {Turns=[..rehearsed.State.Turns.Take(2),
            rehearsed.State.Turns[2] with {Interior=new("rehearsed","bea",1)}]};
        Check.That(StoryEngine.ResolveCustom(book,wrongOwner,Gesture)==null,
            "another person's private rehearsal cannot unlock this decision");
        Check.That(scheduled.State.Events is [{Outcome:EventOutcome.Pending}] &&
            scheduled.State.Turns[^1].Interior is {Kind:"acted",EarlierRevision:3},
            "a witnessed real choice schedules a decision");
        var waited=Roundtrip(await Play(scheduled,Stay));
        Check.That(waited.State.Events is [{ Outcome:EventOutcome.Applied },{Outcome:EventOutcome.Pending,ParentOccurrence:0}] &&
            waited.Moments[^1].Text.Contains(Preparation,StringComparison.Ordinal) &&
            waited.State.SituationHistory.Last().Value==1,"a witnessed preparation spends the actor's private balance once");
        var present=await Play(scheduled,Listen);
        Check.That(present.State.SocialHistory.Any(s=>s.Kind=="reaction" && s.ActorId=="ina" &&
            s.SubjectId=="roy" && s.Attitude?.Trust==1) && present.Moments[^1].Text.Contains(Completion),
            "a firsthand reaction changes trust only on seeing the act");
        var refusal=await Play(waited,Accept,Withdraw);
        Check.That(refusal.State.Events[^1].Outcome==EventOutcome.Cancelled,"withdrawal interrupts an outstanding plan at once");
        var stopped=await Play(refusal,Leave,ReturnVisit);
        Check.That(stopped.State.Events[^1].Outcome==EventOutcome.Cancelled && !Can(stopped,Collect) &&
            !Can(stopped,Reschedule) && stopped.State.SituationHistory.Last().Value==1,"a later withdrawal stops follow-through without undoing costs");
        var left=Roundtrip(await Play(scheduled,Leave,Look));
        var returned=Roundtrip(await Play(left,ReturnVisit));
        var prose=string.Join(' ',returned.Moments.Select(m=>m.Text));
        Check.That(returned.State.Events is [{ResolvedMinute:2},{ResolvedMinute:5}] &&
            !prose.Contains(Motive) && !prose.Contains(Preparation) && !prose.Contains(Completion) &&
            prose.Contains(Trace) && Can(returned,Collect) && !Can(returned,Reschedule) &&
            returned.State.SocialHistory.All(s=>s.Kind!="reaction") &&
            returned.State.CharacterMemories.All(m=>m.CharacterId!="ina" || m.Item!=Preparation && m.Item!=Completion),
            "a long absence resolves both decisions and discloses only the surviving trace");
        var remembered=await Play(returned,Remember);
        var noTrace=returned.State with { CharacterMemories=returned.State.CharacterMemories
            .Where(m=>m.CharacterId!="ina" || m.Item!=Trace).ToList() };
        Check.That(StoryEngine.ResolveCustom(book,noTrace,Collect)==null,
            "an event log alone cannot reveal an unwitnessed result");
        Check.That(remembered.State.Turns[^1].Interior is {Kind:"remembered",EarlierRevision:6} &&
            !Can(await Play(scheduled,Leave,ReturnVisit),Remember),"only witnessed detail supports remembrance");
        var fork=ReaderLibrary.ForkSnapshot(returned,3);
        var skip=await Play(fork,Leave,ReturnVisit);
        Check.That(skip.State.Events.Count==0 && skip.State.SituationHistory.Single().Value==3 &&
            !Can(skip,Collect) && !Can(skip,Reschedule),"fork before the gesture removes both future traces and costs");
        Check.Throws<BookValidationException>(()=>Build(Change(p=>p with { Signal="No such gesture" })),
            "the plan needs a precise signal");
        Check.Throws<BookValidationException>(()=>Build(draft with {PrivateDecisions=draft.PrivateDecisions!
            .Select(x=>x.Order==4 ? x with {EarlierOrder=1} : x).ToList()}),"an imagining cannot be recalled as witnessed evidence");
        foreach (var other in new[]{Build(Change(p=>p with {Budget=1})),Build(Change(p=>p with {Reserve=40}))})
        {
            var run=PreviewNavigation.Open(other,StoryEngine.Start(other.Book,other.Book.Scenarios.Single().Id));
            foreach (var step in new[]{Imagine,Attend,Rehearse,Gesture,Leave,ReturnVisit})
                run=await PreviewNavigation.AdvanceAsync(other,run,null,step,()=>null);
            Check.That(run.State.Events is [{Outcome:EventOutcome.Applied}] && run.State.SituationHistory.Count==1 &&
                run.Moments[^1].Text.Contains(Alternative) && StoryEngine.ResolveCustom(other.Book,run.State,Collect)==null &&
                StoryEngine.ResolveCustom(other.Book,run.State,Reschedule)!=null,
                "lack of funds or a stronger independent goal changes what can be done on return");
        }
        await PrivateJournalAsync(book);
        Console.WriteLine("Passed private imagination, rehearsal, memory, independent plans, refusal, resources, return, forks and journal.");
    }

    private static async Task PrivateJournalAsync(BookEdition book)
    {
        var temp=Directory.CreateTempSubdirectory("numa-interior-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            async Task Choose(string label)=>view=await reader.CustomAsync(view.Id,view.Revision,label,view.SubmissionId);
            await Choose(Imagine);
            Check.That(view.Interior?.Desire==Unspoken && !JsonSerializer.Serialize(view).Contains(Unspoken),
                "only an explicit local presentation can reveal the private paragraph");
            foreach(var label in new[] {Attend,Rehearse,Gesture,Leave,Look,ReturnVisit,Remember}) await Choose(label);
            view=await reader.GetAsync(view.Id);
            Check.That(view.Interior is {EarlierTurn:6,WitnessedDetail:"studio log"},"saved memory shows the witnessed detail and original turn");
            await Choose(Collect);
            var journal=reader.ReviewDecisions(await reader.GetAsync(view.Id));
            Check.That(journal.Search("").Count(d=>d.Interior!=null)==4 &&
                journal.Trace(4).Steps.Select(s=>s.Turn).SequenceEqual([1,3,4]) &&
                journal.Trace(8).Steps.Select(s=>s.Turn).SequenceEqual([6,8]) &&
                journal.Trace(9).Steps.Any(s=>s.Turn==7),"journal connects choices and observations without disclosing the unseen work");
        }
        finally { temp.Delete(true); }
    }
}
