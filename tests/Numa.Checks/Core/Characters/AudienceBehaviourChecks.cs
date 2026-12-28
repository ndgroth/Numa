using System.Text.Json;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class RelationshipDevelopmentChecks
{
    private const string AudienceReveal="Jules laid the contact sheet beside the lens.";
    private const string AudienceDivert="Jules turned the lens toward the blank wall.";
    private const string CopySheet="Copy the contact number";
    private const string MarkWall="Note the angle of the lens";
    private const string Statement="Ask Sam to read the border";
    private const string Addressed="Listen as Jules tells Sam";
    private const string Unnoticed="Listen to Jules beside the screen";
    private const string SendAway="Send Lee to the door";
    private const string ExtraCue="Lee stood beside the door.";
    private const string Words="“The velin plate has a white border.”";

    private static Project AudienceFixture(string focus="open",string? barrier=null,bool blocked=false,
        bool distant=false,decimal funds=2,bool screen=false)
    {
        var fixture=Fixture();
        var draft=fixture.Draft;
        var room=draft.Scenes[1];
        var anchor=room.Evidence[0];
        var extra=new StudioEvidence("door",ExtraCue);
        var source=fixture.Source with {Chapters=fixture.Source.Chapters.Select(c=>c.Number==2 ?
            c with {Paragraphs=[..c.Paragraphs,new("door",2,2,ExtraCue)]} : c).ToArray()};
        var rules=new List<CitedWorldRule<AttentionRule>>
        {
            new(new("assistant",Cue){SpeakerId="artist",Focus=focus,Barrier=barrier},"source",anchor)
        };
        if (blocked || distant) rules.Add(new(new("artist",Cue)
            {SpeakerId="assistant",Barrier=blocked ? "wall" : null,Distance=distant ? "far" : "near"},"source",anchor));
        if (screen) rules.Add(new(new("assistant",Cue){SpeakerId="portrait",Barrier="wall"},"source",anchor));
        draft.Cast.Add(new("steward","Lee",[],"The attendant.","","",[extra]));
        draft.Situations.Add(new("fund","artist","Plate credits"){InitialValue=funds,Minimum=0,Maximum=2});
        draft.Scenes[1]=room with
        {
            Present=[..room.Present,"steward"],Passage=Cue+" "+ExtraCue,Evidence=[anchor,extra],
            Participants=[..room.Participants,new("steward",true,null,[extra]) {HearsSpeech=true}],
            Choices=[..room.Choices,
                new(SendAway,"Kim pointed to the door.","",null,null,"",""){Local=true},
                new(Addressed,"Jules said, "+Words,"",null,null,"","")
                {
                    Local=true,Hearing=new([new("artist",Words,new("assistant",Cue))
                        {Topic="velin",Overhearers=[new("portrait",Cue)]}])
                },
                new(Unnoticed,"Jules said, "+Words,"",null,null,"","")
                {
                    Local=true,Hearing=new([new("artist",Words,new("portrait",Cue))
                        {Topic="velin",Overhearers=[new("assistant",Cue)]}])
                },
                new(Statement,"Sam said, "+Words,"",null,null,"","")
                {
                    Local=true,Hearing=new([new("assistant",Words,new("portrait",Cue))
                        {Topic="velin",Overhearers=[new("artist",Cue){Fragment="white border"}]}])
                }],
            World=room.World! with
            {
                Social=new() {Attention=rules},
                Reality=new(new(){Encounters=[new("depart","steward","exit","Lee went through the door.")
                    {ActionId=SendAway}]},"source",extra)
            }
        };
        return fixture with {Source=source};
    }

    private static AudienceRow Sam(string condition,string tactic="reveal") =>
        new(){ObserverId="assistant",Condition=condition,Tactic=tactic,Cue=Cue};

    private static DevelopmentPlan CompanyPlan(bool hold,params AudienceRow[] audience)=>
        new ResponseDevelopmentForm
        {
            Enabled=true,CounterTrait=Counter,Shift=2,Topic="velin",Order=2,Cue=Cue,Delay=3,
            RecallOrder=4,RecallCue=Return,
            Pursue=new(){Action=Proceed,Label=Use,Outcome="Kim noted the second plate."},
            Reconsider=new(){Action=Hold,Label=Recall,Outcome="Kim noted the time of the last sitting."},
            Reveal=new(){Action=AudienceReveal,Label=CopySheet,Outcome="Kim copied the contact number.",Minutes=2,
                Account="fund",Amount=1,Trust=1},
            Divert=new(){Action=AudienceDivert,Label=MarkWall,Outcome="Kim sketched the angle.",AfterShift=-2},
            Audience=new() { HoldByDefault=hold,Conditions=[..audience] }
        }.Plan()!;

    private static async Task AudienceBehaviourAsync()
    {
        static PublishedBook Compile(Project project,DevelopmentPlan plan)
        {
            var approved=Approve(project,plan);
            var restored=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.SerializeToUtf8Bytes(approved))!;
            project.Review.Validate(restored);
            var package=EditionCompiler.Rehearse(restored,project.Source,Roles);
            Check.That(package.Book.FormatVersion==BookEdition.PerceptionFormat,"the audience policy requires format 54");
            return new(package.Book,package.Guide,"audience",new Dictionary<string,string>());
        }
        static async Task<SavedRun> Decide(PublishedBook edition,params string[] steps)
        {
            var waiting=await Play(edition,Open(edition),Signal);
            var prepared=Reload(await Play(edition,waiting,steps));
            return Reload(await Play(edition,prepared,Delay));
        }
        static bool Shows(SavedRun run,string text)=>run.Moments[^1].Text.Contains(text,StringComparison.Ordinal);
        static bool Saw(SavedRun run,string text)=>run.State.CharacterMemories.Any(m=>m.CharacterId=="assistant" &&
            m.SubjectId=="artist" && m.Kind=="event-observation" && m.Item==text);
        static decimal Funds(SavedRun run)=>Situations.Last(run.State,"fund")!.Value!.Value;

        var visible=CompanyPlan(false,Sam("watching"));
        var open=Compile(AudienceFixture(),visible);
        var deliberate=await Decide(open);
        var concealed=Compile(AudienceFixture("concealed"),visible);
        var secret=await Decide(concealed);
        var oneWay=await Decide(Compile(AudienceFixture(blocked:true),visible));
        Check.That(Shows(deliberate,AudienceReveal) && Saw(deliberate,AudienceReveal) && Funds(deliberate)==1 &&
            SocialDynamics.Attitude(deliberate.State,"portrait","artist").Trust==1,
            "open attention makes a costed disclosure possible and the witness sees it");
        Check.That(Shows(secret,Proceed) && Saw(secret,Proceed) && Funds(secret)==2 &&
            Shows(oneWay,Proceed) && Saw(oneWay,Proceed),
            "an unremarked or one-way gaze can witness the real act without steering it");
        var requiresWitness=visible with {Context=new(){Power=new("audience","assistant",Cue)}};
        var unrecognized=await Decide(Compile(AudienceFixture("concealed"),requiresWitness));
        Check.That(Shows(unrecognized,Hold) && Saw(unrecognized,Hold),
            "an unseen witness cannot count as a public source of authority");
        var risk=CompanyPlan(false,Sam("watching"),Sam("earshot","divert"));
        var nearby=Compile(AudienceFixture(),risk);
        var glass=Compile(AudienceFixture(barrier:"glass"),risk);
        var audible=await Decide(nearby);
        var silent=await Decide(glass);
        Check.That(Shows(audible,AudienceDivert) && Shows(silent,AudienceReveal) && Saw(silent,AudienceReveal),
            "an ordinary voice could carry to the visible bystander only without the glass");
        var speechRisk=await Decide(Compile(AudienceFixture("concealed"),risk));
        Check.That(Shows(speechRisk,AudienceDivert),
            "a visible person remains within earshot even when deliberately concealing visual attention");
        var after=await Play(nearby,audible,Leave,Trigger);
        Check.That(Shows(after,Other),"the witnessed diversion changes a later competing response");
        var personal=Reload(await Play(nearby,after,Later));
        Check.That(Can(nearby,personal,MarkWall) && !Can(nearby,personal,CopySheet) &&
            !Can(nearby,await Play(nearby,personal,MarkWall),MarkWall),
            "the later decision follows the actual diversion and can be taken once");
        var menu=StoryEngine.Suggest(nearby.Book,personal.State).Single(a=>a.Label==MarkWall);
        var selected=await PreviewNavigation.AdvanceAsync(nearby,personal,menu.Id,null,()=>null);
        var typed=await Play(nearby,personal,MarkWall);
        Check.That(selected.Moments[^1].Text==typed.Moments[^1].Text &&
            selected.State.Turns[^1].OfferRevision==typed.State.Turns[^1].OfferRevision,
            "menu and typed follow-ups reproduce the same witnessed decision");
        var exposed=await Play(open,deliberate,Leave,Later);
        Check.That(Can(open,exposed,CopySheet) && !Can(open,exposed,MarkWall),
            "a disclosure earns a different personal choice");
        var group=CompanyPlan(false,Sam("watching"),
            new(){ObserverId="steward",Condition="present",Tactic="hold",Cue=ExtraCue});
        var people=Compile(AudienceFixture(),group);
        var privateRoom=await Decide(people,SendAway);
        var fork=ReaderLibrary.ForkSnapshot(privateRoom,1);
        var stayed=await Play(people,fork,Delay);
        Check.That(Shows(stayed,Hold) && Funds(stayed)==2 && Shows(privateRoom,AudienceReveal) &&
            Funds(privateRoom)==1,"one specific person leaving changes the decision and a fork restores the original company");
        var familiar=CompanyPlan(true,Sam("aware"));
        var told=Compile(AudienceFixture(),familiar);
        var heard=await Decide(told,Statement);
        var partial=await Decide(Compile(AudienceFixture(distant:true),familiar),Statement);
        Check.That(Shows(await Decide(told),Hold) && Shows(heard,AudienceReveal) && Shows(partial,Hold) &&
            partial.State.CharacterMemories.Any(m=>m.CharacterId=="artist" && m.Kind=="speech-fragment"),
            "only a complete account about this topic gives the actor evidence of the other person's familiarity");
        var direct=await Decide(told,Addressed);
        var overheard=await Decide(told,Unnoticed);
        Check.That(Shows(direct,AudienceReveal) && Shows(overheard,Hold) &&
            overheard.State.CharacterMemories.Any(m=>m.CharacterId=="assistant" && m.Kind=="overheard-speech"),
            "addressing the person establishes an expectation, while secret overhearing never informs the speaker");
        var through=await Decide(Compile(AudienceFixture(screen:true),visible));
        Check.That(Shows(through,AudienceReveal) && Saw(through,AudienceReveal),
            "a witness who can see the acting person still sees the outcome when the viewpoint is screened");
        var refused=await Decide(open,Decline);
        var poor=await Decide(Compile(AudienceFixture(funds:0),visible));
        Check.That(Shows(refused,Hold) && Funds(refused)==2 && Shows(poor,Hold) && Funds(poor)==0,
            "an audience never overrides refusal or pays an unaffordable cost");
        var waiting=await Play(open,Open(open),Signal);
        SavedRun Unknown(string viewer)=>waiting with {State=waiting.State with
        {
            ExperienceHistory=[new(1,0,waiting.State.SceneId,viewer,"person","identity","hidden","Stranger")
                {SubjectId="assistant"}]
        }};
        Check.That(Shows(await Play(open,Unknown("artist"),Delay),Proceed) &&
            Shows(await Play(open,Unknown("portrait"),Delay),AudienceReveal),
            "the actor's recognition of the observer is independent of the viewpoint's recognition");
        Check.Throws<InvalidDataException>(()=>Compile(AudienceFixture(),CompanyPlan(false,Sam("watching"),Sam("watching","hold"))),
            "an observer cannot have two contradictory instructions for the same condition");
        Check.Throws<BookValidationException>(()=>Compile(AudienceFixture(),CompanyPlan(false,
            new AudienceRow{ObserverId="steward",Condition="present",Tactic="divert",Cue=Cue})),
            "a general scene quotation cannot silently substitute a different person");
        Check.Throws<BookValidationException>(()=>ResponseIndex.Bind(open.Book,open.Book.Responses!,BookEdition.SubtextFormat),
            "earlier editions cannot silently opt into audience tactics");
        var edited=Approve(AudienceFixture(),visible);
        var room=edited.Scenes[1];
        var social=room.World!.Social!;
        var focus=social.Attention!.Single();
        edited.Scenes[1]=room with {World=room.World with {Social=social with
            {Attention=[focus with {Rule=focus.Rule with {Focus="concealed"}}]}}};
        Check.Throws<InvalidDataException>(()=>ResponseReview.Compile(edited),
            "a changed sightline requires the audience policy to be reviewed again");
        Console.WriteLine("Passed named audiences, concealed observation, earshot, topic familiarity, departures, cost, refusal, forks and later choices.");
    }
}
