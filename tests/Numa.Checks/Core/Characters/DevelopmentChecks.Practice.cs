using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class DevelopmentChecks
{
    private const string Rate="The exercise counts once per rehearsal. After five idle minutes a step is lost, but one remains.";
    private const string Hall="Pell stands beside Ira. Rain on the roof obscures speech. "+Rate;
    private const string Practice="Beat the fenrel";
    private const string Words="The velin rises.";
    private const string Movement="Ira lifts the baton.";
    private const string Line="“"+Words+"”";
    private const string Leave="Go to the next rehearsal";
    private const string Lead="Conduct the entrance";
    private const string Ask="Ask Pell to begin";
    private const string Ready="Ira trusts her count.";
    private const string Advice="I know when to begin.";

    private static AdaptedScene Rehearsal(int chapter,string encounter)
    {
        var proof=new StudioEvidence("part"+chapter,Hall);
        const string rain="Rain on the roof obscures speech.";
        const string listener="Pell stands beside Ira.";
        static SceneChoice Local(string title,string outcome) => new(title,outcome,"",null,null,"","") { Local=true };
        CitedWorldRule<DevelopmentTrack> Track(string subject,string kind,string upper,string? after=null,
            string? observer=null,string? sense=null,int threshold=2) =>
            new(new(subject,kind,"No change yet in the "+subject+".",upper)
            {
                ActorId=observer,Threshold=threshold,Experiences=[new(Practice,1)],
                Adaptation=new(0,5,1,Rate) { Encounter=encounter,Sense=sense,Cue=sense=="hearing" ? Words : Movement },
                After=after==null ? [] : [after]
            },"source",proof);
        var trial=Local(Practice,Movement+" Ira says, "+Line) with
        {
            Hearing=new([new("ira",Line,new("pell",listener) { Fragment="velin" })]) { Sight=Movement }
        };
        return new(chapter,chapter,"ira","Session "+chapter,"Stage",Hall,["pell"],[],[proof],[],
            [trial,Local(Ask,"Ira gestures to Pell."),Local(Lead,"Ira sets the tempo."),
             new(Leave,"They pack the stands.","",null,null,"","")])
        {
            Participants=[new("pell",true,null,[proof]) { HearsSpeech=true,CanConverse=true }],
            World=new()
            {
                Development=[Track("pulse","confidence",Ready,Lead),Track("count","habit",Habit,threshold:3),
                    Track("entrance","expectation",Expectation,observer:"pell",sense:"hearing"),
                    Track("baton","expectation","Pell knows the gesture.",observer:"pell",sense:"sight")],
                Social=new()
                {
                    Attention=[new(new("pell",rain) {SpeakerId="ira",Noise=["rain"]},"source",new(proof.ParagraphId,rain))],
                    Conversations=[new(new("sing","rehearsal",[new("pell","ira","say",Advice)])
                        { ActionId=Ask,AfterDevelopment="entrance" },"inferred",proof)]
                }
            }
        };
    }

    private static async Task DistinctPracticeAsync()
    {
        var source=new ImportedBook("Sessions.md",new string('a',64),4,Enumerable.Range(1,4).Select(n=>
            new ImportedChapter(n,"Session "+n,[new("part"+n,n,n,Hall)])).ToArray(),[]);
        var scenes=new List<AdaptedScene> {Rehearsal(1,"market"),Rehearsal(2,"market"),
            Rehearsal(3,"river"),Rehearsal(4,"evening")};
        var proof=scenes[0].Evidence;
        var draft=new StudioDraft(new("Today","Stage",["A concert."],[],proof),
            [new("ira","Ira",[],"Conductor.","","",proof),new("pell","Pell",[],"Player.","","",proof)],scenes);
        var issues=EditionCompiler.Check(draft,source,["ira"]);
        Check.That(issues.Count==0,string.Join(" ",issues));
        var package=EditionCompiler.Rehearse(draft,source,["ira"]);
        var book=package.Book;
        var start=package.StartReading(book.Scenarios.Single().Id);
        Reading Act(Reading state,string name)=>EditionPlaytest.Restore(StoryEngine.Apply(book,state,
            StoryEngine.ResolveCustom(book,state,name) ?? throw new InvalidOperationException(name)));
        bool Can(Reading state)=>StoryEngine.ResolveCustom(book,state,Lead)!=null;
        bool Replies(Reading state)=>SocialDynamics.Transcript(Act(state,Ask))?.Detail?.Contains(Advice)==true;
        Reading Wait(Reading state,int minutes)=>PhysicalItems.Wait(book,state,"wait "+minutes+" minutes")!.Value.State;
        var one=Act(start,Practice);
        for (int i=0;i<4;i++) _=StoryEngine.Suggest(book,one);
        var repeated=Act(Act(Act(one,Practice),Leave),Practice);
        var next=Act(repeated,Leave);
        var two=Act(next,Practice);
        var third=Act(Act(two,Leave),Practice);
        Check.That(book.FormatVersion==BookEdition.AdaptationFormat && one.DevelopmentHistory.Count==4 &&
            one.DevelopmentHistory.SequenceEqual(repeated.DevelopmentHistory) && !Can(repeated) && !Replies(repeated) &&
            Can(two) && Replies(two) && CharacterGrowth.Visible(book,book.FindScene(two.SceneId)!,two).Contains(Ready) &&
            !CharacterGrowth.Visible(book,book.FindScene(two.SceneId)!,two).Contains(Habit) &&
            CharacterGrowth.Visible(book,book.FindScene(third.SceneId)!,third).Contains(Habit) &&
            third.Turns.All(turn=>turn.Participation==null) && third.ExperienceHistory.All(e=>e.Kind!="identity") &&
            third.SocialHistory.All(s=>s.Attitude==null),
            "one occasion cannot become multiple rehearsals by requesting menus, replaying a command or moving within it");
        var lapsed=Wait(two,5);
        var retrained=Act(Act(lapsed,Leave),Practice);
        var audited=StoryAudit.Check(book,Act(lapsed,Leave),retrained);
        Check.That(Can(Wait(two,4)) && !Can(lapsed) && !Can(Act(lapsed,Practice)) && !Replies(lapsed) &&
            Can(retrained) && retrained.DevelopmentHistory.Last(d=>d.Key=="pulse") is
                { Previous:2,AfterInactivity:1,Level:2,PractisedAt:5,Encounter:"evening" } &&
            audited.Turns[^1].Audit!.Changes.Any(c=>c.Kind=="development" && c.Subject=="pulse" && c.Effect=="1 → 2"),
            "an earned level relaxes before practice, retaining the prior ledger and the actual change at the next rehearsal");
        var rain=StoryEnvironment.Change(book,next,new("Rain","The stage is wet.","Rain begins.","rain",null,
            next.Revision+1) { Kind="rain" }).State;
        var partial=Act(rain,Practice);
        var later=StoryEnvironment.Change(book,partial,null).State;
        var clear=Act(later,Practice);
        Check.That(Can(partial) && !Replies(later) && Replies(clear) &&
            partial.CharacterMemories.Any(m=>m.CharacterId=="pell" && m.Kind=="speech-fragment" && m.Item=="velin") &&
            partial.DevelopmentHistory.Count(d=>d.Key=="entrance")==1 &&
            partial.DevelopmentHistory.Count(d=>d.Key=="baton")==2 &&
            clear.DevelopmentHistory.Count(d=>d.Key=="baton")==2 &&
            !CharacterGrowth.Visible(book,book.FindScene(clear.SceneId)!,clear).Contains(Expectation),
            "a visual receipt plus a fragment cannot establish the spoken cue, but the observer can hear a later attempt");
        var lost=two with { CharacterMemories=two.CharacterMemories.Where(m=>m.Revision!=two.Revision ||
            m.Kind!="heard-from").ToList() };
        var changed=two with { Turns=[..two.Turns.Take(two.Revision-1),two.Turns[^1] with { Passage="No rehearsal." }] };
        var future=next with { DevelopmentHistory=two.DevelopmentHistory };
        var missingFirst=two with { CharacterMemories=two.CharacterMemories.Where(m=>m.Revision!=1 ||
            m.Kind!="heard-from").ToList() };
        var noFirst=two with { DevelopmentHistory=two.DevelopmentHistory.Where(d=>d.Revision!=1).ToList() };
        Check.That(!Replies(lost) && !Replies(missingFirst) && !Can(noFirst) && !Can(changed) && !Can(future),
            "missing reception, changed outcomes and future practice cannot meet a present condition");
        var first=scenes[0];
        var world=first.World!;
        var track=world.Development![0];
        var invalid=first with { World=world with { Development=[track with
            {Rule=track.Rule with { Adaptation=track.Rule.Adaptation! with { Cue="A line from tomorrow." } }},
            ..world.Development.Skip(1)] } };
        Check.That(EditionCompiler.Check(draft with { Scenes=[invalid,..scenes.Skip(1)] },source,["ira"]).Count>0,
            "the editor rejects an outcome that does not contain the cited cue");
        await DevelopmentReaderAsync(book);
        PracticeHistory();
        Console.WriteLine("Passed distinct practice, retention, hearing versus sight, history isolation, journal and saved forks.");
    }

    private static async Task DevelopmentReaderAsync(BookEdition book)
    {
        var temp=Directory.CreateTempSubdirectory("numa-development-receipts-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("conductor"),writer,menus);
            var start=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            Task<ReadingView> Act(ReadingView v,string label)=>reader.CustomAsync(v.Id,v.Revision,label,v.SubmissionId);
            var first=await Act(start,Practice);
            var middle=await Act(await Act(first,Leave),Leave);
            var second=await Act(middle,Practice);
            var saved=await reader.GetAsync(second.Id);
            var lead=await Act(saved,Lead);
            var fork=await reader.ForkAsync(lead.Id,middle.Revision);
            await Check.ThrowsAsync<InvalidOperationException>(()=>Act(fork,Lead),"a fork cannot borrow the later rehearsal");
            Check.That(saved.KnownFacts.Contains(Ready) && !saved.KnownFacts.Contains(Expectation) &&
                !fork.KnownFacts.Contains(Ready) && reader.ReviewDecisions(lead).Trace(5).Steps.Any(s=>s.Turn==4) &&
                provider.Calls==0,"the offline reader and journal use only this person's own rehearsals");
        }
        finally { temp.Delete(true); }
    }

    private static void PracticeHistory()
    {
        const string alternative="A different routine.";
        static Scene At(string id,string? history,string learned)=>new()
        {
            Id=id,Title="Rehearsal",Chapter=1,Location="The quay",ViewpointName="Ira",HistoryScope=history,
            Passage="Ira practises.",
            World=new() { Development=[new("pulse","ability","Ira waits.",learned)
                { Experiences=[new("try",1)],After=["lead"] }] },
            Actions=[new() { Id="try",Label="Try",Passage="Ira tries." },
                new() { Id="lead",Label="Lead",Passage="Ira leads." },
                new() { Id="go",Label="Proceed",Passage="Ira leaves.",To=history==null ? "branch" : "end" }]
        };
        var book=new BookEdition
        {
            Id="practice",Title="The quay",Author="Writer",Edition="1.0",Cover="cover.png",Description="A rehearsal.",
            NarrativeStyle=new() { Perspective="Third person",Tense="Present",Tone="Quiet" },IncidentalPolicy=new(),
            FormatVersion=BookEdition.AdaptationFormat,StartScene="a",
            Scenes=[At("a",null,Taught),At("branch","another",alternative),new()
                { Id="end",Title="Home",Location="Home",Chapter=2,HistoryScope="another",Passage="The end.",Ending=true }]
        };
        var initial=StoryEngine.Apply(book,StoryEngine.Start(book),"try");
        var branch=StoryEngine.Apply(book,initial,"go");
        var actual=StoryEngine.Apply(book,branch,"try");
        Check.That(StoryEngine.ResolveCustom(book,initial,"Lead")=="lead" &&
            StoryEngine.ResolveCustom(book,branch,"Lead")==null && StoryEngine.ResolveCustom(book,actual,"Lead")=="lead" &&
            actual.DevelopmentHistory[^1].Previous==0 &&
            !CharacterGrowth.Visible(book,book.Scenes[1],branch).Contains(Taught),
            "an identically named skill in a separate reviewed history requires its own practice");
    }
}
