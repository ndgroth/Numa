using System.Text.Json;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class RelationshipDevelopmentChecks
{
    private const string MeaningOfRoutine="The artist privately measures professional competence by the setup.";
    private const string CopingPurpose="The artist takes back control of time by changing the order of the work.";
    private const string Practised="Jules set both shutters in a single motion.";
    private const string Cope="Jules paid for a fresh plate and reset the timer.";
    private const string CopyMethod="Sketch the position of both shutters";
    private const string CopyCost="Enter the replacement plate in the register";
    private const string Ease="Return the missing sleeve";

    private static Project RoutineProject(string? barrier=null,bool fragment=false,int funds=2)
    {
        var fixture=AttentionProject(barrier,fragment,funds:funds);
        fixture.Draft.Scenes[5].Choices.Add(new(Ease,"Kim returned the missing sleeve.","",null,null,"",""));
        return fixture;
    }

    private static DevelopmentPlan Repeated(Project project)
    {
        var sites=project.Review.Sites(project.Draft,project.Profile).ToList();
        RoutineRow Experience(string label,string cue,string effect,string sense="sight")=>new()
        {
            Site=sites.FindIndex(x=>x.Label==label),Cue=cue,Sense=sense,Effect=effect
        };
        return new ResponseDevelopmentForm
        {
            Enabled=true,CounterTrait=Counter,Shift=2,Topic="velin",Order=7,Cue=Cue,Delay=3,
            RecallOrder=10,RecallCue=Return,
            Pursue=new(){Action=Proceed,Label=Use,Outcome="Kim noted the second plate."},
            Reconsider=new(){Action=Hold,Label=Recall,Outcome="Kim noted the time of the last sitting."},
            Practised=new(){Action=Practised,Label=CopyMethod,Outcome="Kim sketched the two shutters."},
            Cope=new(){Action=Cope,Label=CopyCost,Outcome="Kim noted the price of the fresh plate.",
                Minutes=2,Account="fund",Amount=1},
            Adaptation=new()
            {
                Enabled=true,Routine="Session setup",Significance=MeaningOfRoutine,CopingPurpose=CopingPurpose,
                FamiliarAfter=2,SensitiveAfter=2,Experiences=[
                    Experience(FirstMark,"raised the brass marker","routine"),
                    Experience(SecondMark,"tied the cord","routine"),
                    Experience(Doubt,"contract face down","strain"),
                    Experience(AskMarker,Phrase,"strain","words"),
                    Experience(RepairDoubt,"displayed the signed copy","break"),
                    Experience(Ease,"returned the missing sleeve","relief"),
                    Experience(RepairReverse,"lifted away the older marker","relief")]
            }
        }.Plan(n=>sites[n!.Value])!;
    }

    private static async Task CharacterAdaptationAsync()
    {
        PublishedBook Compile(Project fixture,DevelopmentPlan proposal)
        {
            var approved=Approve(fixture,proposal);
            var restored=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.SerializeToUtf8Bytes(approved))!;
            fixture.Review.Validate(restored);
            var package=EditionCompiler.Rehearse(restored,fixture.Source,Roles);
            Check.That(package.Book.FormatVersion==BookEdition.AdaptationFormat &&
                package.Book.EventRules.Count(e=>e.Initiative?.Relationship?.AdaptationTactic!=null)==2,
                "format 56 carries both adaptation paths after Studio reload");
            return new(package.Book,package.Guide,"routine",new Dictionary<string,string>());
        }
        static async Task<SavedRun> Decide(PublishedBook book,bool marks=false,bool stress=false,
            string last=LeaveAlone,bool wait=false,bool refuse=false,string opening=Signal)
        {
            var entered=await Play(book,Open(book),opening,marks ? FirstMark : LeaveAlone,
                marks ? SecondMark : LeaveAlone,stress ? Doubt : LeaveAlone,stress ? AskMarker : LeaveAlone);
            if (wait) entered=await Play(book,entered,Linger);
            var later=await Play(book,Reload(entered),last);
            if (refuse) later=await Play(book,later,Decline);
            return Reload(await Play(book,later,Delay));
        }
        static bool Shows(SavedRun run,string text)=>run.Moments[^1].Text.Contains(text,StringComparison.Ordinal);
        static decimal Funds(SavedRun run)=>Situations.Last(run.State,"fund")!.Value!.Value;
        var project=RoutineProject();
        var plan=Repeated(project);
        var routine=plan.Adaptation!;
        var book=Compile(project,plan);
        var ordinary=await Decide(book);
        var trained=await Decide(book,marks:true);
        var strained=await Decide(book,stress:true);
        var both=await Decide(book,marks:true,stress:true);
        Check.That(Shows(ordinary,Proceed) && Shows(trained,Practised) && Funds(trained)==2 &&
            SocialDynamics.Attitude(trained.State,"portrait","artist").Trust==0 &&
            trained.State.Turns.All(t=>t.Participation==null),"practice changes technique without creating trust or permission");
        Check.That(Shows(strained,Cope) && Shows(both,Cope) && Funds(both)==1 && Funds(strained)==1,
            "an experienced person can remain under strain and pay for a protective strategy");
        var eased=await Decide(book,stress:true,last:Ease);
        var broken=await Decide(book,marks:true,last:RepairDoubt);
        var unresolved=await Decide(book,stress:true,last:RepairDoubt);
        Check.That(Shows(eased,Practised) && Shows(broken,Proceed) && Shows(unresolved,Cope),
            "relief preserves learning, and a break interrupts practice without deleting strain");
        var visits=project.Review.Sites(project.Draft,project.Profile);
        var extra=new RoutineEvidence(visits.Single(v=>v.Label==Linger),"sight","length of the corridor","routine");
        var repeated=Compile(project,plan with {Adaptation=routine with
            {Experiences=[..routine.Experiences.Take(6),extra,routine.Experiences[6]]}});
        Check.That(Shows(await Decide(repeated,marks:true,last:RepairDoubt,wait:true),Practised),
            "two decisions in the same encounter cannot count as two separate experiences");
        var timed=Compile(project,plan with {Adaptation=routine with {RecoveryMinutes=5}});
        Check.That(Shows(await Decide(timed,stress:true),Cope) &&
            Shows(await Decide(timed,stress:true,wait:true),Practised),
            "timed recovery uses elapsed story minutes while retaining experience");
        var distant=RoutineProject(fragment:true);
        var blocked=RoutineProject("wall");
        Check.That(Shows(await Decide(Compile(distant,Repeated(distant)),stress:true),Proceed) &&
            Shows(await Decide(Compile(blocked,Repeated(blocked)),marks:true),Proceed),
            "a fragment or an unwitnessed act cannot count as a complete experience");
        var poor=RoutineProject(funds:0);
        var denied=await Decide(book,marks:true,stress:true,refuse:true);
        var unwilling=Compile(project,plan with {Pursue=plan.Pursue with {Cost=3}});
        Check.That(Shows(denied,Hold) && Funds(denied)==2 &&
            Shows(await Decide(Compile(poor,Repeated(poor)),stress:true),Hold) &&
            Shows(await Decide(unwilling,marks:true),Hold),
            "neither practice nor stress overrules refusal, affordability or the original lack of willingness");
        var skip=await Decide(book,marks:true,opening:Skip);
        Check.That(skip.State.Events.Count==0,"a missing initial exchange cannot be replaced by repetition");
        var still=await Play(book,both,Leave,LeaveAlone,Trigger);
        var relieved=await Play(book,both,Leave,RepairReverse,Trigger);
        var helps=Compile(project,plan with {Adaptation=routine with {CopingRelieves=true}});
        var helped=await Play(helps,await Decide(helps,stress:true),Leave,LeaveAlone,Trigger);
        Check.That(Shows(still,Other) && Shows(relieved,Changed) && Shows(helped,Changed) &&
            Funds(relieved)==1 && Funds(helped)==1,
            "only actual relief or a completed helpful strategy changes the later answer, keeping the expense");
        var sensitive=Compile(project,plan with {Adaptation=routine with {FamiliarAfter=3}});
        Check.That(Shows(await Decide(sensitive,stress:true),Cope),
            "sensitisation can occur before a person becomes practised");
        var actorHidden=ReaderLibrary.ForkSnapshot(both,3);
        actorHidden=actorHidden with {State=actorHidden.State with
        {
            ExperienceHistory=[new(3,0,actorHidden.State.SceneId,"artist","person","identity","hidden","Stranger")
                {SubjectId="portrait"}]
        }};
        var lost=await Play(book,actorHidden,LeaveAlone,LeaveAlone,LeaveAlone,Delay);
        Check.That(lost.State.Events.All(e=>e.Outcome!=EventOutcome.Applied),
            "a loss of recognition breaks the actor's personal chain");
        var later=await Play(book,relieved,Later);
        var skill=await Play(book,trained,Leave,LeaveAlone,Later);
        Check.That(Can(book,later,CopyCost) && !Can(book,later,CopyMethod) &&
            Can(book,skill,CopyMethod) && !Can(book,skill,CopyCost),
            "a later recovery cannot rewrite the observed decision or its personal consequence");
        var option=StoryEngine.Suggest(book.Book,later.State).Single(a=>a.Label==CopyCost);
        var menu=await PreviewNavigation.AdvanceAsync(book,later,option.Id,null,()=>null);
        var typed=Reload(await Play(book,later,CopyCost));
        Check.That(menu.Moments[^1].Text==typed.Moments[^1].Text && typed.State.Minute==5 &&
            !Can(book,typed,CopyCost),"menu and typed follow-ups produce the same single-use result");
        var fork=ReaderLibrary.ForkSnapshot(typed,3);
        var other=await Play(book,fork,LeaveAlone,LeaveAlone,LeaveAlone,Delay);
        Check.That(Shows(other,Practised) && Funds(other)==2,"a fork keeps the earlier routine but releases the later strain and cost");
        var json=JsonSerializer.Serialize(book.Book)+JsonSerializer.Serialize(typed);
        Check.That(!json.Contains(MeaningOfRoutine) && !json.Contains(CopingPurpose),
            "private self-assessment and the interpretation of coping stay in Studio");
        await AdaptationJournalAsync(book.Book);
        Check.Throws<InvalidDataException>(()=>Compile(project,plan with
            {Adaptation=routine with {FamiliarAfter=5}}),"unreachable practice threshold");
        Check.Throws<InvalidDataException>(()=>Compile(project,plan with
            {Adaptation=routine with {Cope=routine.Cope with {Action=CopingPurpose}}}),"private coping text as an action");
        Check.Throws<BookValidationException>(()=>ResponseIndex.Bind(book.Book,book.Book.Responses!,BookEdition.AttentionFormat),
            "the new routines require their own package format");
        var audience=CompanyPlan(false,Sam("watching"),Sam("earshot","divert")).Audience!;
        static DevelopmentOption MoveToReturn(DevelopmentOption path)=>path with {Recall=path.Recall with {Order=10}};
        var forecasts=Predict(project);
        var complete=Compile(project,plan with
        {
            Expectations=forecasts.Expectations,Compromise=forecasts.Compromise,
            Attention=Sensitivity(project).Attention,Concealment=GuardedPlan(project).Concealment,
            Audience=audience with {Reveal=MoveToReturn(audience.Reveal!),Divert=MoveToReturn(audience.Divert!)}
        });
        Check.That(complete.Book.EventRules.Count(e=>e.Initiative?.Relationship!=null)==10 &&
            Shows(await Decide(complete,stress:true,refuse:true),Hold),
            "all ten reviewed alternatives share the same pressure and refusal gate");
        var edited=Approve(project,plan);
        edited.Scenes[1].Choices[0]=edited.Scenes[1].Choices[0] with {Outcome="Kim raised the brass marker at noon."};
        Check.Throws<InvalidDataException>(()=>ResponseReview.Compile(edited),"a change to a reviewed encounter requires new approval");
        Console.WriteLine("Passed independent practice, strain, mixed histories, coping, recovery, agency, costs, forks and later replies.");
    }

    private static async Task AdaptationJournalAsync(BookEdition book)
    {
        var root=Directory.CreateTempSubdirectory("numa-adaptation-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(root.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            foreach (var action in new[] {Signal,FirstMark,SecondMark,Doubt,AskMarker,LeaveAlone,Delay,
                Leave,RepairReverse,Trigger,Later,CopyCost})
                view=await reader.CustomAsync(view.Id,view.Revision,action,view.SubmissionId);
            var restored=await reader.GetAsync(view.Id);
            var trace=reader.ReviewDecisions(restored).Trace(12);
            Check.That(trace.Steps.Select(step=>step.Turn).SequenceEqual([1,7,12]) &&
                restored.History[7].Text.Contains(Cope) && restored.History[10].Text.Contains(Changed) &&
                !JsonSerializer.Serialize(trace).Contains(CopingPurpose),
                "recovery changes the next answer without rewriting the witnessed strategy in the ordinary reader journal");
        }
        finally {root.Delete(true);}
    }
}
