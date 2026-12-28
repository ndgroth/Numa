using System.Text.Json;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class RelationshipDevelopmentChecks
{
    private const string Draw="An unfinished commission still matters to the artist.";
    private const string Resistance="The ringing recalls a private loss.";
    private const string Attend="Jules traced the narrow border with a finger.";
    private const string Redirect="Jules straightened the tray of empty frames.";
    private const string RecordBorder="Measure the border in the proof";
    private const string CheckFrames="Check the tray against the invoice";
    private const string AskMarker="Read the note about the older marker";
    private const string Phrase="Set aside the older marker.";

    private static Project AttentionProject(string? barrier=null,bool fragment=false,string? watch=null,int funds=2)
    {
        var fixture=ExpectationProject();
        var rooms=fixture.Draft.Scenes;
        var bell=rooms[1];
        bell.Choices[0]=bell.Choices[0] with {Outcome="Kim raised the brass marker. A thin bell rang as she set it down."};
        if (barrier!=null)
            rooms[1]=bell with {World=new()
            {
                Social=new() {Attention=[new(new("artist",bell.Passage)
                    {SpeakerId="portrait",Barrier=barrier},"source",bell.Evidence[0])]}
            }};
        var spoken=rooms[4];
        spoken.Choices.Add(new(AskMarker,"Kim said, “"+Phrase+"”","",null,null,"","")
        {
            Hearing=new([new("portrait","“"+Phrase+"”",new("assistant",spoken.Passage))
                {Overhearers=[new("artist",spoken.Passage){Fragment="older marker"}]}])
        });
        if (fragment)
            rooms[4]=spoken with {World=new()
            {
                Social=new() {Attention=[new(new("artist",spoken.Passage)
                    {SpeakerId="portrait",Distance="far"},"source",spoken.Evidence[0])]}
            }};
        if (watch!=null)
            rooms[6]=rooms[6] with {World=new()
            {
                Social=new() {Attention=[new(new("assistant",Cue)
                    {SpeakerId="artist",Focus=watch},"source",rooms[6].Evidence[0])]}
            }};
        fixture.Draft.Situations.Add(new("fund","artist","Plate credits"){InitialValue=funds,Minimum=0,Maximum=2});
        return fixture;
    }

    private static DevelopmentPlan Sensitivity(Project fixture,bool conceal=false)
    {
        var sites=fixture.Review.Sites(fixture.Draft,fixture.Profile).ToList();
        SensoryRow Detail(string action,string sense,string cue,int pull,int aversion,int? earlier=null,string? change=null)=>
            new(){Site=sites.FindIndex(s=>s.Label==action),Sense=sense,Cue=cue,Pull=pull,Avoidance=aversion,
                EarlierRow=earlier,Adaptation=change};
        return new ResponseDevelopmentForm
        {
            Enabled=true,CounterTrait=Counter,Shift=2,Topic="velin",Order=7,Cue=Cue,Delay=3,
            RecallOrder=10,RecallCue=Return,
            Pursue=new(){Action=Proceed,Label=Use,Outcome="Kim noted the second plate."},
            Reconsider=new(){Action=Hold,Label=Recall,Outcome="Kim noted the time of the last sitting."},
            Attend=new(){Action=Attend,Label=RecordBorder,Outcome="Kim wrote down the width.",Minutes=2,
                Account="fund",Amount=1,Trust=1},
            Redirect=new(){Action=Redirect,Label=CheckFrames,Outcome="Kim counted the frames.",AfterShift=-2},
            Attention=new()
            {
                Enabled=true,Meaning=Draw,Concern=Resistance,Threshold=2,RetentionMinutes=8,
                HideFrom=conceal ? "assistant" : null,WitnessCue=conceal ? Cue : null,
                Details=[
                    Detail(FirstMark,"sight","raised the brass marker",1,1),
                    Detail(FirstMark,"sound","A thin bell rang",1,2),
                    Detail(SecondMark,"sight","tied the cord",1,0,1,"anticipate"),
                    Detail(Doubt,"sight","contract face down",2,0,1,"habituate"),
                    Detail(AskMarker,"words",Phrase,3,0)]
            }
        }.Plan(n=>sites[n!.Value])!;
    }

    private static async Task CharacterAttentionAsync()
    {
        static PublishedBook Compile(Project fixture,DevelopmentPlan plan)
        {
            var approved=Approve(fixture,plan);
            var persisted=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.SerializeToUtf8Bytes(approved))!;
            fixture.Review.Validate(persisted);
            var package=EditionCompiler.Rehearse(persisted,fixture.Source,Roles);
            Check.That(package.Book.FormatVersion==BookEdition.AttentionFormat &&
                package.Book.EventRules.Count(e=>e.Initiative?.Relationship?.AttentionTactic!=null)==2,
                "format 55 publishes separate attention and redirection paths");
            return new(package.Book,package.Guide,"selective-attention",new Dictionary<string,string>());
        }
        static PublishedBook Variant(string? barrier=null,bool fragment=false,string? watch=null,int funds=2)
        {
            var fixture=AttentionProject(barrier,fragment,watch,funds);
            return Compile(fixture,Sensitivity(fixture,watch!=null));
        }
        static async Task<SavedRun> Decide(PublishedBook book,string first=LeaveAlone,string second=LeaveAlone,
            string third=LeaveAlone,string fourth=LeaveAlone,bool wait=false,bool refuse=false,string initial=Signal)
        {
            var noticed=Reload(await Play(book,Open(book),initial,first,second,third,fourth));
            if (wait) noticed=await Play(book,noticed,Linger);
            var there=await Play(book,noticed,LeaveAlone);
            if (refuse) there=await Play(book,there,Decline);
            return Reload(await Play(book,there,Delay));
        }
        static bool Shows(SavedRun run,string text)=>run.Moments[^1].Text.Contains(text,StringComparison.Ordinal);
        static decimal Funds(SavedRun run)=>Situations.Last(run.State,"fund")!.Value!.Value;
        var project=AttentionProject();
        var plan=Sensitivity(project);
        var open=Compile(project,plan);
        var glass=Variant("glass");
        var sounded=await Decide(open,FirstMark);
        var seen=await Decide(glass,FirstMark);
        var neither=await Decide(Variant("wall"),FirstMark);
        Check.That(Shows(sounded,Hold) && Shows(seen,Redirect) && Shows(neither,Proceed),
            "a stronger aversive sound wins in the open, the conflicting visual cue wins behind glass, a wall blocks both");
        var hearingOnly=AttentionProject();
        var signalRoom=hearingOnly.Draft.Scenes[1];
        hearingOnly.Draft.Scenes[1]=signalRoom with {World=new() {WitnessSenses=
            new Dictionary<string,CitedWorldRule<IReadOnlyList<string>>>
                {["artist"]=new(["hearing"],"source",signalRoom.Evidence[0])}}};
        var heard=await Decide(Compile(hearingOnly,Sensitivity(hearingOnly)),FirstMark);
        Check.That(Shows(heard,Hold) && heard.State.Turns[1].Response?.Perceived is [{Sense:"sound",Observer:"artist"}],
            "an ordinary sound can affect a character without a visual receipt");
        var anticipated=await Decide(glass,FirstMark,SecondMark);
        Check.That(Shows(anticipated,Attend) && Funds(anticipated)==1 &&
            Shows(await Decide(glass,second:SecondMark),Proceed) && Shows(await Decide(open,FirstMark,SecondMark),Hold),
            "only a selected earlier detail can heighten a later one, even when both were perceptible");
        Check.That(Shows(await Decide(glass,FirstMark,third:Doubt),Proceed) && Shows(await Decide(glass,third:Doubt),Attend),
            "familiarity lowers the later pull and retires the earlier reaction");
        Check.That(Shows(await Decide(glass,FirstMark,wait:true),Proceed),"attention fades with story minutes");
        var full=await Decide(open,fourth:AskMarker);
        var incomplete=await Decide(Variant(fragment:true),fourth:AskMarker);
        Check.That(Shows(full,Attend) && Shows(incomplete,Proceed) &&
            incomplete.State.CharacterMemories.Any(m=>m.CharacterId=="artist" && m.Kind=="speech-fragment"),
            "a heard fragment cannot stand for a complete line");
        var careful=await Decide(Variant(watch:"open"),third:Doubt);
        var unnoticed=await Decide(Variant(watch:"concealed"),third:Doubt);
        Check.That(Shows(careful,Redirect) && Shows(unnoticed,Attend) &&
            unnoticed.State.CharacterMemories.Any(m=>m.CharacterId=="assistant" && m.Item==Attend),
            "a recognised gaze prompts concealment, while an unnoticed witness can still see the act");
        var denied=await Decide(glass,FirstMark,SecondMark,refuse:true);
        var poor=await Decide(Variant(funds:0),third:Doubt);
        Check.That(Shows(denied,Hold) && Funds(denied)==2 && Shows(poor,Hold) && Funds(poor)==0,
            "attention grants neither permission nor resources");
        var skipped=await Decide(glass,FirstMark,SecondMark,initial:Skip);
        Check.That(skipped.State.Events.Count==0,"a detail cannot replace a missing initial exchange");
        var redirected=await Play(glass,seen,Leave,LeaveAlone,Trigger);
        var followed=await Play(glass,anticipated,Leave,LeaveAlone,Trigger);
        Check.That(Shows(redirected,Other) && Shows(followed,Changed),
            "the observable decision alters the later response on the same tendency");
        var record=Reload(await Play(glass,followed,Later));
        var other=await Play(glass,redirected,Later);
        Check.That(Can(glass,record,RecordBorder) && !Can(glass,record,CheckFrames) &&
            !Can(glass,other,RecordBorder) && Can(glass,other,CheckFrames),
            "each witnessed outcome earns its own later decision");
        var choice=StoryEngine.Suggest(glass.Book,record.State).Single(a=>a.Label==RecordBorder);
        var selected=await PreviewNavigation.AdvanceAsync(glass,record,choice.Id,null,()=>null);
        var typed=await Play(glass,record,RecordBorder);
        Check.That(selected.Moments[^1].Text==typed.Moments[^1].Text && typed.State.Minute==5 &&
            !Can(glass,Reload(typed),RecordBorder),"a normal typed or menu follow-up spends time and cannot repeat");
        var branch=ReaderLibrary.ForkSnapshot(typed,1);
        var unprimed=await Play(glass,branch,LeaveAlone,SecondMark,LeaveAlone,LeaveAlone,LeaveAlone,Delay);
        Check.That(Shows(unprimed,Proceed) && Funds(unprimed)==2,"a fork before the cue restores the earlier attention and funds");
        var json=JsonSerializer.Serialize(glass.Book)+JsonSerializer.Serialize(typed);
        Check.That(!json.Contains(Draw) && !json.Contains(Resistance) && !json.Contains(Aim),
            "the role's private interpretation remains in Studio");
        var attention=plan.Attention!;
        await IndependentAttentionAsync();
        DevelopmentPlan Replace(int i,AttentionEvidence revised)=>plan with
        {Attention=attention with {Details=attention.Details.Select((d,n)=>n==i ? revised : d).ToArray()}};
        Check.That(Shows(await Decide(Compile(project,Replace(1,attention.Details[1] with {Pull=3,Avoidance=0})),FirstMark),Attend),
            "the same sound has only the significance assigned in this actor's reviewed plan");
        Check.Throws<InvalidDataException>(()=>Compile(project,Replace(2,attention.Details[2] with {EarlierRow=4})),
            "a future scene cannot prime a sensory decision");
        Check.Throws<BookValidationException>(()=>Compile(project,Replace(4,attention.Details[4] with {Cue="older marker"})),
            "a fragment cannot be approved as a complete speech cue");
        Check.Throws<BookValidationException>(()=>ResponseIndex.Bind(open.Book,open.Book.Responses!,BookEdition.PerceptionFormat),
            "older books cannot silently activate the new paths");
        Check.Throws<InvalidDataException>(()=>Compile(project,plan with
            {Attention=attention with {Redirect=attention.Redirect with {Action=Resistance}}}),
            "private associations cannot be used as public actions");
        var edited=Approve(project,plan);
        var earlier=edited.Scenes[1];
        edited.Scenes[1]=earlier with {World=new(){Social=new(){Attention=[
            new(new("artist",earlier.Passage){SpeakerId="portrait",Barrier="glass"},"source",earlier.Evidence[0])]}}};
        Check.Throws<InvalidDataException>(()=>ResponseReview.Compile(edited),"a changed signal channel requires review");
        Console.WriteLine("Passed sensory competition, acquired anticipation, adaptation, complete speech, actor-specific significance, costs and later choices.");
    }

    private static async Task IndependentAttentionAsync()
    {
        const string ticket="Show Sam the studio ticket";
        const string turn="Sam cupped a hand around the bell.";
        var fixture=AttentionProject();
        var draft=fixture.Draft;
        var second=fixture.Profile with {ActorId="sam",Actor="Sam"};
        var review=new ResponseReview(new(1,[fixture.Profile,second],[]));
        draft.Scenes[0].Choices.Add(new(ticket,"Kim displayed the ticket.","",null,null,"",""){Local=true});
        draft=draft with {CastIdentities=new(1,[],[..draft.CastIdentities!.Roles,new("assistant","Sam","sam","bound")],[],[])};
        var both=fixture with {Draft=draft,Review=review};
        var approved=Approve(both,Sensitivity(both));
        var sites=review.Sites(approved,second);
        var start=sites.Single(s=>s.Label==ticket);
        var marker=sites.Single(s=>s.Label==FirstMark);
        DevelopmentOption Option(string act,string label)=>new(act,0,0,new(10,Return,label,"Kim made a note of it."));
        var plan=new DevelopmentPlan(Counter,2,"velin",7,Cue,3,
            Option("Sam put the tray down.","Note the tray"),Option("Sam shut the drawer.","Inspect the drawer"))
        {
            Attention=new("The assistant loves the sound of the bell.","The glare gives the assistant a headache.",2,8,
                [new(marker,"sight","raised the brass marker",0,2),new(marker,"sound","A thin bell rang",3,0)],
                Option(turn,"Measure the bell"),Option("Sam straightened the drawer liner.","Inspect the liner"))
        };
        approved=review.Approve(approved,second,start,start,null,null,Aim,"Sam examined the ticket.",null,false,development:plan);
        review.Validate(approved);
        var package=EditionCompiler.Rehearse(approved,fixture.Source,Roles);
        var book=new PublishedBook(package.Book,package.Guide,"observers",new Dictionary<string,string>());
        var entered=await Play(book,Open(book),ticket,Signal,FirstMark);
        var later=await Play(book,Reload(entered),LeaveAlone,LeaveAlone,LeaveAlone,LeaveAlone,Delay);
        Check.That(later.State.Events.Count(e=>e.Outcome==EventOutcome.Applied)==2 &&
            later.Moments[^1].Text.Contains(Hold) && later.Moments[^1].Text.Contains(turn),
            "two people can perceive the same bell and choose different real responses during one encounter");
    }
}
