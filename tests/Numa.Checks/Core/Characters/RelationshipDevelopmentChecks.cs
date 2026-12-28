using System.Text.Json;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class RelationshipDevelopmentChecks
{
    private const string Signal = "Show Jules the blue flag";
    private const string Skip = "Pack the flag away";
    private const string Delay = "Count three chimes";
    private const string Leave = "Walk to the gallery";
    private const string Decline = "Refuse a second portrait";
    private const string Trigger = "Raise the invitation";
    private const string Later = "Read the catalogue";
    private const string Proceed = "Jules placed another plate beside the camera.";
    private const string Hold = "Jules drew the curtain and covered the lens.";
    private const string Use = "Mark the spare plate in the register";
    private const string Recall = "Write down the moment the curtain closed";
    private const string Private = "Keep the editor's private assessment out of play.";
    private const string Aim = "proprietary-impulse";
    private const string Counter = "protective-restraint";
    private const string Cue = "The velin camera stood by the curtain. Sam watched Jules operate it.";
    private const string Return = "The studio register lay open on the desk.";
    private const string Original = "Jules held up the shutter release.";
    private const string Changed = "Jules took the invitation.";
    private const string Other = "Jules walked past without stopping.";
    private static readonly string[] Roles = ["portrait"];

    private sealed record Project(StudioDraft Draft, ImportedBook Source, ResponseReview Review, CastRelationship Profile);

    private static Project Fixture()
    {
        string[] lines = ["Jules watched Kim lift the blue flag.", Cue, "Jules watched Kim hold up the invitation.", Return];
        var source = new ImportedBook("portrait.md",new string('c',64),4,lines.Select((line,i) =>
            new ImportedChapter(i+1,$"Visit {i+1}", [new($"p{i+1}",i+1,i+1,line)])).ToArray(),[]);
        StudioEvidence Cite(int chapter) => new($"p{chapter}",lines[chapter-1]);
        static SceneChoice Choice(string label,string outcome,bool local=false) =>
            new(label,outcome,"",null,null,"","") { Local=local };
        AdaptedScene Scene(int chapter,List<SceneChoice> choices) =>
            new(chapter,chapter,"portrait",$"Visit {chapter}","Studio",lines[chapter-1],
                chapter<4 ? ["artist","assistant"] : [],[],[Cite(chapter)],[],choices)
            {
                Participants=chapter<4
                    ? [new("artist",true,null,[Cite(chapter)]) { HearsSpeech=true, CanConverse=true },
                       new("assistant",true,null,[Cite(chapter)]) { HearsSpeech=true, CanConverse=true }] : []
            };
        var opening=Scene(1,[Choice(Signal,"Kim held the flag aloft."),Choice(Skip,"Kim kept the flag in its box.")]);
        var studio=Scene(2,[
            Choice(Delay,"Kim heard the third chime.",true) with { Minutes=3 },
            Choice(Leave,"Kim went through the door."),
            Choice("Correct the signal","Kim lowered the blue flag.",true),
            Choice(Decline,"Kim refused the next sitting.",true) with
                { ChoiceEvidence=Cite(2), Participation=new(new("artist","velin","by the curtain"),"refused","refused the next sitting") },
            Choice("Describe the plate","Kim reported a fault.",true) with
                { Account=new("portrait","velin","The plate is broken.","observed") { HeardBy=["artist"] } },
            Choice("Ask the assistant to check","Sam gave a different answer.",true) with
                { Account=new("assistant","velin","The plate is not broken.","observed") { HeardBy=["artist"] } }
        ]) with
        {
            World=new() { Development=[new(new("steadiness","ability","Jules fumbles with the shutter.",
                "Jules handles the release with ease.") {ActorId="artist",Initial=1,Threshold=2},"source",Cite(2))] }
        };
        var gallery=Scene(3,[Choice(Trigger,"Kim lifted the invitation.",true),Choice(Later,"Kim turned to the catalogue."),
            Choice("Browse another room","Kim looked at the photographs.",true)]);
        var desk=Scene(4,[Choice("Shut the register","Kim shut the book.")]);
        var draft=new StudioDraft(new("A summer","Studio",["Use glass plates."],[],[Cite(1)]),
            [new("portrait","Kim",[],"The sitter.","","",[Cite(1)]),new("artist","Jules",[],"A photographer.","",Private,[Cite(1)]),
             new("assistant","Sam",[],"An assistant.","","",[Cite(1)])],[opening,studio,gallery,desk])
        {
            CastIdentities=new(1,[],[new("portrait","Kim","kim","bound"),new("artist","Jules","jules","bound")],[],[])
        };
        var profile=new CastRelationship("jules","Jules","kim","Kim","Visits 1 to 3",1,3,[1,2,3],
            new Dictionary<string,string> { [Aim]="Moderate", [Counter]="High" }, Private,"An unpublished possibility.",
            "cast/artist/profile.md",new string('1',64),"Practice",null,null,null);
        return new(draft,source,new(new(1,[profile],[])),profile);
    }

    private static DevelopmentPlan Proposal(int shift=2, int cost=0) => new ResponseDevelopmentForm
    {
        Enabled=true, CounterTrait=Counter, Shift=shift, Topic="velin", Order=2, Delay=3, Cue=Cue,
        RecallOrder=4, RecallCue=Return, Practice="steadiness",
        Pursue=new() { Action=Proceed, Cost=cost, Trust=-1, Label=Use, Outcome="Kim noted the second plate.", Minutes=5 },
        Reconsider=new() { Action=Hold, Cost=0, Trust=1, AfterShift=-2, Label=Recall, Outcome="Kim noted the time of the last sitting.",Minutes=2 }
    }.Plan()!;

    private static StudioDraft Approve(Project project, DevelopmentPlan next, int? expires=null)
    {
        var (draft,_,review,profile) = project;
        var sites=review.Sites(draft,profile);
        var trigger=sites.Single(s=>s.Label==Signal);
        var repair=sites.Single(s=>s.Label=="Correct the signal");
        var later=sites.Single(s=>s.Label==Trigger);
        draft=review.Approve(draft,profile,trigger,trigger,repair,null,Aim,Original,expires,false,development:next);
        draft=review.Approve(draft,profile,later,later,null,null,Aim,Changed,null,false);
        draft=review.Approve(draft,profile,later,later,null,null,Counter,Other,null,false);
        review.Validate(draft);
        return draft;
    }

    private static PublishedBook Build(Project project, DevelopmentPlan plan, int? expires=null)
    {
        var draft=Approve(project,plan,expires);
        var package=EditionCompiler.Rehearse(draft,project.Source,Roles);
        Check.That(package.Book.FormatVersion==BookEdition.ThematicDevelopmentFormat &&
            package.Book.EventRules.Count(e=>e.Initiative?.Relationship!=null)==2,"Studio compiled two competing motives");
        return new(package.Book,package.Guide,"portrait",new Dictionary<string,string>());
    }

    private static SavedRun Open(PublishedBook published) =>
        PreviewNavigation.Open(published, StoryEngine.Start(published.Book,published.Book.Scenarios.Single().Id));
    private static async Task<SavedRun> Play(PublishedBook book,SavedRun save,params string[] steps)
    {
        foreach (var label in steps) save=await PreviewNavigation.AdvanceAsync(book,save,null,label,()=>null);
        return save;
    }
    private static SavedRun Reload(SavedRun run) =>
        JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
    private static bool Can(PublishedBook book,SavedRun save,string action) =>
        StoryEngine.ResolveCustom(book.Book,save.State,action)!=null;

    internal static async Task RunAsync()
    {
        var project=Fixture();
        var plan=Proposal();
        var book=Build(project,plan);
        var start=Open(book);
        var waiting=Reload(await Play(book,start,Signal));
        Check.That(waiting.State.Events is [{Outcome:EventOutcome.Pending,EarlierResponse:1}] &&
            !waiting.Moments[^1].Text.Contains(Proceed),"a real witnessed reply starts a private delayed plan");
        var pause=waiting.Moments[^1].Menu!.Single(c=>c.Label=="Wait until the next decision");
        var stayed=await PreviewNavigation.AdvanceAsync(book,waiting,pause.Id,null,()=>null);
        Check.That(stayed.Moments[^1].Text.Contains(Proceed) && stayed.State.Minute==3,
            "a visible encounter offers time to watch without disclosing the decision");
        var direct=await Play(book,waiting,Delay);
        Check.That(direct.Moments[^1].Text.Contains(Proceed) && !direct.Moments[^1].Text.Contains(Hold) &&
            direct.State.DevelopmentHistory.Any(d=>d.ActorId=="artist" && d.Level==2) &&
            SocialDynamics.Attitude(direct.State,"portrait","artist").Trust==-1,
            "the actor carries out the stronger plan, practises and changes the sitter's trust");
        var returned=Reload(await Play(book,direct,Leave,Trigger,Later));
        Check.That(returned.Moments[^2].Text.Contains(Changed) && Can(book,returned,Use) && !Can(book,returned,Recall),
            "the witnessed tendency changes the later reply and earns only the remembered path");
        var acted=Reload(await Play(book,returned,Use));
        Check.That(!Can(book,acted,Use) && acted.State.Minute==8 && acted.State.Turns[^1].OfferRevision==2,
            "the private choice spends exactly its authored time and cannot repeat after reload");
        var lengthy=await Play(book,direct,Leave);
        lengthy=Reload(await Play(book,lengthy,[..Enumerable.Repeat("Browse another room",52)]));
        Check.That(Can(book,await Play(book,lengthy,Later),Use),
            "a long Studio preview keeps the evidence needed for a delayed personal choice");
        var skipped=await Play(book,start,Skip,Delay,Leave,Trigger,Later);
        Check.That(skipped.State.Events.Count==0 && skipped.Moments[^2].Text.Contains(Other) &&
            !Can(book,skipped,Use) && !Can(book,skipped,Recall),"skipping does not substitute hypothetical decisions");
        var refused=await Play(book,waiting,Decline,Delay);
        Check.That(refused.Moments[^1].Text.Contains(Hold) && !refused.Moments[^1].Text.Contains(Proceed) &&
            SocialDynamics.Attitude(refused.State,"portrait","artist").Trust==1 &&
            refused.State.DevelopmentHistory.Any(d=>d.ActorId=="artist" && d.Level==0),
            "a refusal changes the independent initiative without rewriting the earlier reply");
        var remembered=await Play(book,refused,Leave,Trigger,Later);
        Check.That(Can(book,remembered,Recall) && !Can(book,remembered,Use) &&
            remembered.Moments[^2].Text.Contains(Other),"the actor's changed approach alters a later response and the personal decision");
        string? Ask(SavedRun saved) => SocialDynamics.Transcript(CharacterDialogue.Speak(book.Book,saved.State,"artist",
            "What about the velin?",null).State)?.Response;
        Check.That(Ask(direct)=="clarifying" && Ask(refused)=="refused",
            "the same spoken question reflects the actual exchange without granting permission");
        var corrected=await Play(book,waiting,"Correct the signal",Delay,Leave,Trigger,Later);
        Check.That(corrected.State.Events.All(e=>e.Outcome==EventOutcome.Cancelled) &&
            corrected.Moments[^2].Text.Contains(Other) && !Can(book,corrected,Use),"a witnessed correction cancels the cause");
        var contradictory=await Play(book,waiting,"Describe the plate","Ask the assistant to check",Delay);
        Check.That(contradictory.Moments[^1].Text.Contains(Hold),"competing accounts heard by the actor favour reconsideration");
        var costly=Build(project,Proposal(cost:3));
        Check.That((await Play(costly,Open(costly),Signal,Delay)).Moments[^1].Text.Contains(Hold),
            "an expensive path loses to its feasible alternative");
        var reversed=Build(project,Proposal(shift:-2));
        Check.That((await Play(reversed,Open(reversed),Signal,Delay)).Moments[^1].Text.Contains(Hold),
            "a weakening experience is distinct from reinforcement");
        var expired=Build(project,plan,3);
        Check.That((await Play(expired,Open(expired),Signal,Delay)).State.Events.All(e=>e.Outcome==EventOutcome.Cancelled),
            "an expired exchange cannot support a later plan");
        var gone=await Play(book,waiting,Leave,Later);
        Check.That(!Can(book,gone,Use) && !Can(book,gone,Recall),"leaving before the due minute prevents the act");
        var fork=ReaderLibrary.ForkSnapshot(acted,1);
        Check.That((await Play(book,fork,Decline,Delay)).Moments[^1].Text.Contains(Hold),
            "a fork reconsiders at the original deadline, without inheriting the later act");
        var publicData=JsonSerializer.Serialize(book.Book)+JsonSerializer.Serialize(acted);
        Check.That(!publicData.Contains(Private) && !publicData.Contains(Aim) && !publicData.Contains(Counter),
            "the edition and reading contain no private cast language");
        Check.Throws<InvalidDataException>(()=>Approve(project,plan with {CounterTrait=Aim}),"an independent counterweight is required");
        Check.Throws<InvalidDataException>(()=>Approve(project,plan with {Pursue=plan.Pursue with {Action=Private}}),
            "private profile text cannot become an observable response");
        await JournalAsync(book.Book);
        Console.WriteLine("Passed directed tendencies, competing independent initiatives, costs, conflicting reports, corrections, boundaries, later choices and journal reload.");
    }

    private static async Task JournalAsync(BookEdition book)
    {
        var temp=Directory.CreateTempSubdirectory("numa-development-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            foreach(var label in new[] { Signal,Delay,Leave,Later,Use })
                view=await reader.CustomAsync(view.Id,view.Revision,label,view.SubmissionId);
            var restored=await reader.GetAsync(view.Id);
            var trace=reader.ReviewDecisions(restored).Trace(5);
            Check.That(restored.History[^1].EarlierChoiceTurn==2 && trace.Steps.Select(s=>s.Turn).SequenceEqual([1,2,5]),
                "the reader links only the actual response, visible initiative and personal decision");
        }
        finally { temp.Delete(true); }
    }
}
