using System.Text.Json;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class RelationshipDevelopmentChecks
{
    private const string Middle = "Jules used two credits to develop a test plate.";
    private const string Consider = "Compare the test plate with the register";
    private const string Report = "Describe the plate";

    private static Project ContextProject(decimal balance=2, bool blocked=false)
    {
        var fixture=Fixture();
        var draft=fixture.Draft;
        var studio=draft.Scenes[1];
        studio.Possessions.Add(new("device","velin camera","artist",studio.Evidence[0]));
        if (blocked)
            draft.Scenes[1]=studio with { World=studio.World! with
            {
                Social=new() { Attention=[new(new("assistant",Cue) { SpeakerId="artist", Barrier="wall" },
                    "source",studio.Evidence[0])] }
            } };
        draft.Scenes[2].Choices.Add(new("Walk around for ten minutes","Kim studied the photographs.","",null,null,"","")
            { Local=true,Minutes=10 });
        draft.Facts.Add(new() { Id="licence",Kind="appointment",Label="The studio appointed Jules.",
            ReaderVisible=false, KnownTo=["artist"] });
        draft.Situations.Add(new("fund","artist","Plate credits") { InitialValue=balance, Minimum=0, Maximum=10 });
        return fixture;
    }

    private static DevelopmentPlan ContextPlan()
    {
        return new ResponseDevelopmentForm
        {
            Enabled=true, CounterTrait=Counter, Shift=2, Topic="velin", Order=2, Delay=3, Cue=Cue,
            RecallOrder=4, RecallCue=Return, UseCompromise=true,
            Desire=new() { Source="knowledge", Reference="velin", Cue=Cue, Weight=3 },
            Inhibition=new() { Source="audience", Reference="assistant", Cue=Cue, Weight=3 },
            Power=new() { Source="resources", Reference="fund", Cue=Cue, Minimum=2 },
            Pursue=new() { Action=Proceed, Trust=-1, Label=Use, Outcome="Kim noted the second plate.", Minutes=5 },
            Reconsider=new() { Action=Hold, Trust=1, Label=Recall, Outcome="Kim noted the time of the last sitting." },
            Compromise=new() { Action=Middle, Trust=0, Label=Consider, Outcome="Kim compared both impressions.", Minutes=4,
                Account="fund", Amount=2, Witness="assistant", Reputation=-1, AfterShift=-2, RecoveryMinutes=4 }
        }.Plan()!;
    }

    internal static async Task MotiveDevelopmentAsync()
    {
        var project=ContextProject();
        var plan=ContextPlan();
        PublishedBook Compile(Project input,DevelopmentPlan proposal)
        {
            var approved=Approve(input,proposal);
            var package=EditionCompiler.Rehearse(approved,input.Source,Roles);
            Check.That(package.Book.FormatVersion==BookEdition.MotiveFormat &&
                package.Book.EventRules.Count(r=>r.Initiative?.Relationship!=null)==3,
                "format 49 compiles a three-way decision from reviewed evidence");
            return new(package.Book,package.Guide,"motives",new Dictionary<string,string>());
        }
        static decimal Funds(SavedRun run)=>Situations.Last(run.State,"fund")!.Value!.Value;
        static bool Saw(SavedRun run) => run.State.CharacterMemories.Any(m=>m.CharacterId=="assistant" &&
            m.SubjectId=="artist" && m.Kind=="event-observation" && m.Item==Middle);
        var book=Compile(project,plan);
        var waiting=await Play(book,Open(book),Signal);
        var reserve=await Play(book,waiting,Delay);
        Check.That(reserve.Moments[^1].Text.Contains(Hold) && Funds(reserve)==2 && !Saw(reserve),
            "an unopposed inhibition favours restraint and spends nothing");
        var mixed=Reload(await Play(book,waiting,Report,Delay));
        Check.That(mixed.Moments[^1].Text.Contains(Middle) && Funds(mixed)==0 && Saw(mixed) &&
            SocialDynamics.Attitude(mixed.State,"assistant","artist").Reputation==-1 &&
            !Situations.Visible(book.Book,book.Scene(mixed.State.SceneId),mixed.State).Any(x=>x.Contains("credits")),
            "both motives activate the third path, a real private cost and a witnessed change of reputation");
        var early=await Play(book,mixed,Leave,Trigger);
        var recovered=await Play(book,mixed,Leave,"Walk around for ten minutes",Trigger);
        Check.That(early.Moments[^1].Text.Contains(Other) && recovered.Moments[^1].Text.Contains(Changed) &&
            Funds(recovered)==0 && Saw(recovered),"a change in inclination can fade without erasing a cost or a memory");
        var later=await Play(book,recovered,Later);
        Check.That(Can(book,later,Consider) && !Can(book,later,Use) && !Can(book,later,Recall),
            "the personal decision follows only the observed outcome");
        var committed=Reload(await Play(book,later,Consider));
        Check.That(!Can(book,committed,Consider) && committed.State.Minute==17 && Funds(committed)==0,
            "the recalled outcome is single-use, time-bounded and replayable");
        var fork=ReaderLibrary.ForkSnapshot(committed,1);
        var refusal=await Play(book,fork,Report,Decline,Delay);
        Check.That(refusal.Moments[^1].Text.Contains(Hold) && !Saw(refusal) && Funds(refusal)==2,
            "a refusal excludes both approaches regardless of motive and restores the unspent branch");
        var unseen=Compile(ContextProject(blocked:true),plan with
        {
            Context=plan.Context! with { Inhibition=new("resources","fund",Cue) {Weight=3,Minimum=1} }
        });
        var hidden=await Play(unseen,Open(unseen),Signal,Report,Delay);
        Check.That(hidden.Moments[^1].Text.Contains(Middle) && !Saw(hidden) &&
            SocialDynamics.Attitude(hidden.State,"assistant","artist").Reputation==0,
            "seeing the viewpoint alone does not establish that the assistant witnessed the act");
        var poor=Compile(ContextProject(balance:1),plan);
        Check.That((await Play(poor,Open(poor),Signal,Report,Delay)).Moments[^1].Text.Contains(Hold),
            "insufficient resources bar both approaches");
        var owner=Compile(project,plan with { Context=plan.Context! with { Power=new("custody","device",Cue) } });
        Check.That((await Play(owner,Open(owner),Signal,Report,Delay)).Moments[^1].Text.Contains(Middle),
            "present custody can support an action independently of formal status");
        var authority=Compile(project,plan with { Context=plan.Context! with { Power=new("office","licence",Cue) } });
        Check.That((await Play(authority,Open(authority),Signal,Report,Delay)).Moments[^1].Text.Contains(Hold),
            "possession confers no appointment");
        var licensed=Open(authority);
        licensed=licensed with {State=licensed.State with {Facts=[..licensed.State.Facts,"licence"]}};
        Check.That((await Play(authority,licensed,Signal,Report,Delay)).Moments[^1].Text.Contains(Middle),
            "the same person can act under a known, active appointment");
        var expensive=Compile(project,plan with
        {
            Compromise=plan.Compromise! with {Effects=new() {Expense=new("fund",3)}}
        });
        var available=await Play(expensive,Open(expensive),Signal,Report,Delay);
        Check.That(available.Moments[^1].Text.Contains(Proceed) && Funds(available)==2,
            "an unaffordable third option falls back atomically to the feasible approach");
        var quiet=await Play(book,Open(book),Skip,Report,Delay);
        Check.That(quiet.State.Events.Count==0 && Funds(quiet)==2 && !Saw(quiet),"evidence cannot replace the original cue");
        Check.Throws<InvalidDataException>(()=>Compile(project,plan with { Context=plan.Context! with
            { Desire=new("knowledge","velin","This text appears nowhere.") } }),"counterfeit local evidence is rejected");
        Check.Throws<BookValidationException>(()=>Compile(project,plan with { Context=plan.Context! with
            { Power=new("role","director",Cue) } }),"a title without a voluntary agreement cannot grant authority");
        var json=JsonSerializer.Serialize(book.Book)+JsonSerializer.Serialize(mixed);
        Check.That(!json.Contains(Aim) && !json.Contains(Private) && !json.Contains(Counter),"private trait names stay in Studio");
        Console.WriteLine("Passed contextual motives, three-way decisions, independent power sources, cost, observation, recovery and branch controls.");
        await NpcExpectationsAsync();
        await ConcealmentAsync();
        await AudienceBehaviourAsync();
        await CharacterAttentionAsync();
        await CharacterAdaptationAsync();
    }
}
