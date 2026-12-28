using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    private const string Negotiate = "Agree to the two parts with Roy";
    private const string Pause = "Pause the session";
    private const string Resume = "Confirm the same terms with Roy";
    private const string First = "Record the prelude";
    private const string Final = "Record the coda";
    private const string Decline = "Decline the duet";
    private const string Honoured = "Leave the recorder off";
    private const string Ignored = "Challenge the recording";
    private const string PartnerStop = "Check on Roy";

    private static StudioDraft SequenceDraft(StudioDraft draft, bool veto = false, bool roles = false)
    {
        var first = roles ? "“As caller, I agree to the velin prelude and coda in the closed booth with Bea listening. One take only.”"
            : "“I agree to the velin prelude and coda in the closed booth with Bea listening.”";
        var second = roles ? "“As conductor, I agree. Azalea ends the session.”" : "“Yes, just those two parts.”";
        var again = roles ? "“As caller, I want to resume the velin in the closed booth. One take only.”" : "“I still want to record the velin in the closed booth.”";
        var confirm = roles ? "“As conductor, I agree to resume.”" : "“I agree to resume on those terms.”";
        var prelude = roles ? "“I agree that the conductor leads the prelude.”" : "“Yes, start the prelude.”";
        var coda = roles ? "“I agree that the caller leads the coda.”" : "“I agree to the coda.”";
        const string stop = "“Please stop here.”";
        var scene = draft.Scenes[0] with { Speech = [], Choices = [] };
        var fields = new Dictionary<string, StringValues>();
        int nextIndex = 0;
        void Decision(string label, string outcome, string kind, string evidence, string? reply = null,
            string? stage = null, int minutes = 0, bool partner = false)
        {
            var i = nextIndex++;
            fields[$"newAction{i}"] = label;
            fields[$"newOutcome{i}"] = outcome;
            void Set(string key, string? value) => fields[$"decision{i}.{key}"] = value;
            Set("edit","yes"); Set("source","0"); Set("partner",Booth.PartnerId);
            Set("activity",Booth.Activity); Set("circumstances",Booth.Circumstances);
            Set("kind",kind); Set("evidence",evidence); Set("answer",reply); Set("stage",stage);
            Set("stay","yes"); Set("attribute","yes"); Set("other",partner ? "yes" : null);
            Set("reviewed","yes"); Set("duration",minutes.ToString());
            if (kind == "agreed")
            {
                Set("minutes","6"); Set("stages","prelude\ncoda"); Set("witnesses","bea");
                if (roles)
                {
                    Set("roles","yes"); Set("selfRole","caller"); Set("partnerRole","conductor");
                    Set("stopSignal","Azalea"); Set("limit","One take only"); Set("intimate","yes"); Set("adults","yes");
                }
            }
            if (roles && kind=="voluntary") Set("leads",stage=="prelude" ? "conductor" : "caller");
        }
        Decision(Negotiate, $"Ina said, {first} Roy replied, {second}", "agreed", first, second);
        Decision(Withdraw, "Ina called off the recording.", "withdrawn", "called off");
        Decision(Pause, "Ina paused the recording.", "suspended", "paused the recording", minutes: 1);
        Decision(Resume, $"Ina said, {again} Roy replied, {confirm}", "resumed", again, confirm);
        Decision(First, $"Roy said, {prelude} They recorded the opening.", "voluntary", "recorded the opening", prelude, "prelude", 2);
        Decision(Final, $"Roy said, {coda} They finished the recording.", "voluntary", "finished the recording", coda, "coda", 3);
        Decision(Decline, "Ina refused to record.", "refused", "refused to record");
        Decision(Honoured, "Roy unplugged the recorder.", "honoured", "unplugged the recorder");
        Decision(Ignored, "Roy ignored the refusal.", "ignored", "ignored the refusal");
        if (roles) Decision("Ask how Roy is","Ina checked on Roy.","checked-in","checked on Roy");
        if (veto) Decision(PartnerStop, $"Roy replied, {stop}", "withdrawn", stop, stage: "coda", partner: true);
        var choices = new List<SceneChoice>();
        ParticipationEdit.Append(scene, choices, new FormCollection(fields));
        scene = scene with { Choices = choices };
        scene.Choices.Add(new(Leave, "Ina went home.", "", null, null, "", ""));
        scene.Choices.Add(new("Inspect the booth", "Ina looked around.", "", null, null, "", "") { Local = true });
        scene = scene with { Speech = ParticipationEdit.Speech(scene, scene.Choices, new FormCollection(fields)) };
        var later = draft.Scenes[1] with { Choices = [draft.Scenes[1].Choices[0]] };
        foreach (var kind in new[] { "completed", "honoured", "ignored", "withdrawn" })
            later.Choices.Add(new($"Review the {kind} entry", "Ina read her entry.", "", null, null, "", "")
                { ChoiceEvidence = Log, ParticipationRequires = new(Booth, kind) });
        return draft with { Scenes = [scene, later] };
    }

    internal static async Task RolesAsync()
    {
        var (source, original)=Fixture();
        var draft=SequenceDraft(original,roles:true);
        BookEdition Build(StudioDraft input) => EditionCompiler.Rehearse(input,source,["ina"]).Book;
        var book=Build(draft);
        var published=new PublishedBook(book,new(),"negotiated",new Dictionary<string,string>());
        var start=PreviewNavigation.Open(published,StoryEngine.Start(book,book.Scenarios.Single().Id));
        Check.That(book.FormatVersion==BookEdition.MotiveFormat && book.AdultReading,
            "an intimate agreement adopts the edition's adult confirmation threshold");
        Task<SavedRun> Type(SavedRun run,string label,string? person=null) =>
            PreviewNavigation.AdvanceAsync(published,run,null,label,()=>null,person);
        bool Leading(SavedRun run) => ParticipationRules.HoldsRole(book,book.FindScene(run.State.SceneId)!,run.State,
            "roy","velin","conductor",Opening);
        var agreement=await Type(start,Negotiate);
        var scene=book.FindScene(start.State.SceneId)!;
        Check.That(!Leading(start) && Leading(agreement) &&
            !ParticipationRules.HoldsRole(book,scene,agreement.State,"bea","velin","conductor",Opening) &&
            !ParticipationRules.HoldsRole(book,scene,agreement.State,"roy","talar","conductor",Opening) &&
            !ParticipationRules.HoldsRole(book,scene,agreement.State,"roy","velin","caller",Opening) &&
            !ParticipationRules.HoldsRole(book,scene,agreement.State,"roy","velin","conductor","open stage"),
            "only a current named participant can lead the exact activity");
        var pause=await Type(agreement,Pause);
        var resumed=await Type(pause,Resume);
        var first=await Type(resumed,First);
        Check.That(!Leading(pause) && Leading(resumed) && !Leading(first) &&
            first.State.Turns[^1].Participation?.Progress?.Roles?.Limit=="One take only",
            "pause suspends role powers, resumption reaffirms their limit, and the next step changes the lead");
        var typed=await Type(first,"azalea");
        var spoken=await Type(pause,"Azalea!","roy");
        var clicked=await PreviewNavigation.AdvanceAsync(published,agreement,
            agreement.Moments[^1].Menu!.Single(c=>c.Label==Withdraw).Id,null,()=>null);
        foreach (var stopped in new[]{typed,spoken,clicked})
        {
            Check.That(stopped.State.Turns[^1].Participation is {Kind:"withdrawn",SetBy:"ina",AgreementRevision:1} &&
                !Leading(stopped) && StoryEngine.ResolveCustom(book,stopped.State,Final)==null,
                "spoken, typed and clicked stops use the same withdrawal");
            var later=await Type(stopped,"Ask how Roy is");
            Check.That(later.State.Turns[^1].Participation is {Kind:"checked-in",Boundary:"withdrawn",SetBy:"ina"} &&
                StoryEngine.ResolveCustom(book,later.State,Resume)==null && !Leading(later),
                "a later check-in preserves the original boundary without renewing authority");
        }
        Check.That(StoryEngine.ResolveCustom(book,start.State,"Azalea")==null &&
            StoryEngine.ResolveCustom(book,first.State,"Ask how Roy is")==null,
            "stop phrases and check-ins cannot manufacture prior participation");
        StudioDraft Change(Func<SceneChoice, SceneChoice> edit) => draft with
        { Scenes=[draft.Scenes[0] with {Choices=draft.Scenes[0].Choices.Select(edit).ToList()},draft.Scenes[1]] };
        Check.Throws<BookValidationException>(()=>Build(Change(c=>c.Label==Final ?
            c with { Participation=c.Participation! with {Leads="conductor"} } : c)),
            "a stage cannot assign a different role than the one the partner named");
        Check.Throws<BookValidationException>(()=>Build(Change(c=>c.Label==Negotiate ?
            c with { Participation=c.Participation! with {Roles=c.Participation.Roles! with {Limit="every take"}} } : c)),
            "a new limit needs a new cited agreement");
        await RoleInitiativeAsync(draft);
        Console.WriteLine("Passed negotiated roles, named leads, intimate boundaries, stop phrases, check-ins and scheduled limits.");
    }

    private static async Task RoleInitiativeAsync(StudioDraft input)
    {
        const string signal="Ina raised a hand while Roy watched.";
        var source=new ImportedBook("velin.md",new string('c',64),3,
            [new(1,"Arrival",[new("arrival",1,1,signal)]),new(2,"Meeting",[new("p1",2,2,Opening)]),
             new(3,"Next day",[new("p2",3,3,Later)])],[]);
        var earlier=new StudioEvidence("arrival",signal);
        var first=new AdaptedScene(1,1,"ina","Arrival","Lobby",signal,["roy"],[],[earlier],[],
            [new("Raise a hand",signal,"",null,null,"","")])
            { Participants=[new("roy",true,null,[earlier])] };
        var second=input.Scenes[0] with { Order=2,Chapter=2, Choices=input.Scenes[0].Choices.Select(c=>
            c.Label is Negotiate or "Inspect the booth" ? c with { Minutes=1 } : c).ToList() };
        var draft=input with
        {
            Scenes=[first,second,input.Scenes[1] with {Order=3,Chapter=3}],
            CastIdentities=new(1,[],[new("ina","Ina","ina","bound"),new("roy","Roy","roy","bound")],[],[])
        };
        var record=new CastRelationship("roy","Roy","ina","Ina","First two visits",1,2,[1,2],
            new Dictionary<string,string> { ["lead"]="High",["restraint"]="Low" },"","","contact.md",
            new string('d',64),"Recital",null,null,null);
        var review=new ResponseReview(new(1,[record],[]));
        var trigger=review.Sites(draft,record).Single(s=>s.Order==1);
        const string lead="Roy lifted the baton.";
        const string wait="Roy left the baton on the stand.";
        var plan=new DevelopmentPlan("restraint",1,"velin",2,Opening[..Opening.IndexOf('.')],1,
            new(lead,0,0,new(3,Later,"Note the cue","Ina marked the conductor's cue.")),
            new(wait,0,0,new(3,Later,"Note the delay","Ina marked the delay.")))
            { Context = new() { Power=new("role","conductor","In the closed booth") } };
        draft=review.Approve(draft,record,trigger,trigger,null,null,"lead","Roy returned the signal.",
            null,false,development:plan);
        var book=EditionCompiler.Rehearse(draft,source,["ina"]).Book;
        var published=new PublishedBook(book,new(),"negotiated",new Dictionary<string,string>());
        var opening=PreviewNavigation.Open(published,StoryEngine.Start(book,book.Scenarios.Single().Id));
        Task<SavedRun> Type(SavedRun run,string label) =>
            PreviewNavigation.AdvanceAsync(published,run,null,label,()=>null);
        var ready=await Type(opening,"Raise a hand");
        var delegated=await Type(ready,Negotiate);
        var undecided=await Type(ready,"Inspect the booth");
        Check.That(delegated.Moments[^1].Text.Contains(lead) && undecided.Moments[^1].Text.Contains(wait) &&
            delegated.State.Turns[^1].Participation?.Progress is {Completed:0} &&
            StoryEngine.ResolveCustom(book,delegated.State,First)!=null &&
            StoryEngine.ResolveCustom(book,undecided.State,First)==null,
            "a negotiated role affects initiative without spending a voluntary stage or granting it to an observer");
    }

    private static async Task SequencesAsync()
    {
        var (source, original) = Fixture();
        var draft = SequenceDraft(original);
        BookEdition Build(StudioDraft input) => EditionCompiler.Rehearse(input, source, ["ina"]).Book;
        var book = Build(draft);
        Check.That(book.FormatVersion == BookEdition.ThematicFormat &&
            EditionCompiler.Check(draft, source, ["ina"]).Count == 0, "Studio binds reviewed sequences in format 47");
        StudioDraft Change(Func<SceneChoice, SceneChoice> edit) => draft with
        {
            Scenes = [draft.Scenes[0] with { Choices = draft.Scenes[0].Choices.Select(edit).ToList() }, draft.Scenes[1]]
        };
        Check.Throws<BookValidationException>(() => Build(Change(c => c.Label != First ? c :
            c with { Participation=c.Participation! with { Stage="extra" } })), "cannot add an unnegotiated step");
        Check.Throws<BookValidationException>(() => Build(Change(c => c.Label != Final ? c :
            c with { Participation=c.Participation! with { PartnerEvidence=null } })), "each step needs the partner's words");
        Check.Throws<BookValidationException>(() => Build(Change(c => c.Label == Pause ? c with { Participation=null } : c)),
            "a sequence always needs its own pause");
        var privateBook = Build(Change(c => c.Label != Negotiate ? c :
            c with { Participation=c.Participation! with { Witnesses=null } }));
        Check.That(StoryEngine.ResolveCustom(privateBook, StoryEngine.Start(privateBook,privateBook.Scenarios.Single().Id),Negotiate)==null,
            "an uninvited observer rules out a private agreement");
        var published = new PublishedBook(book, new(), "sequence", new Dictionary<string, string>());
        var start = PreviewNavigation.Open(published, StoryEngine.Start(book, book.Scenarios.Single().Id));
        Task<SavedRun> Type(SavedRun run, string label) => PreviewNavigation.AdvanceAsync(published, run, null, label, () => null);
        bool Can(SavedRun run, string label) => StoryEngine.ResolveCustom(book,run.State,label) != null;
        bool Offers(SavedRun run, string label) => run.Moments[^1].Menu is {Count:<=4} m && m.Any(c=>c.Label==label);
        var agreed = await Type(start, Negotiate);
        Check.That(!Can(start, First) && !Can(start, Honoured) && Offers(agreed, Withdraw) &&
            Offers(agreed, First) && Offers(agreed, Pause) && !Can(agreed, Final), "one stage at a time with pause and withdrawal");
        var opening = await Type(agreed, First);
        var suspended = await Type(opening, Pause);
        var reloaded = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(suspended))!;
        Check.That(Offers(opening, Withdraw) && Offers(opening, Final) && !Can(opening, First) && !Can(opening, Negotiate) &&
            Offers(reloaded, Withdraw) && Offers(reloaded, Resume) && !Can(reloaded, Final) &&
            reloaded.State.Turns[^1].Participation?.Progress is { Completed:1, Paused:true, Deadline:6 },
            "the paused recording retains its exact place and deadline on reload");
        var resumed = await Type(reloaded, Resume);
        var forged = agreed.State.Turns[0] with { Participation=agreed.State.Turns[0].Participation! with
            { Progress=new(1,2,6,false) } };
        Check.That(StoryEngine.ResolveCustom(book,agreed.State with { Turns=[forged] },Final)==null,
            "a stale or corrupted receipt cannot skip a stage");
        var completed = await Type(resumed, Final);
        Check.That(!Can(completed, First) && !Can(completed, Final) && !Can(completed, Withdraw) &&
            completed.State.Turns[^1].Participation is { AgreementRevision:1, Progress: { Completed:2, Total:2, Deadline:6 } } &&
            Can(await Type(completed, Leave),"Review the completed entry") && !Can(await Type(opening, Leave),"Review the completed entry"),
            "the completed sequence is distinct from doing just one part");
        Check.That(!Can(await Type(await Type(resumed, Pause), Resume), Final), "resuming never extends the original time limit");
        var cancelled = await Type(reloaded, Withdraw);
        Check.That(!Can(cancelled,Resume) && !Can(cancelled,Final) && Can(ReaderLibrary.ForkSnapshot(completed,2),Final) &&
            !Can(await Type(opening, "Inspect the booth"), Final), "stopping, branches and intervening turns are independent");
        var refused = await Type(start, Decline);
        var respected = await Type(refused, Honoured);
        var ignored = await Type(refused, Ignored);
        Check.That(Can(await Type(respected,Leave),"Review the honoured entry") && !Can(respected,Ignored) &&
            Can(await Type(ignored,Leave),"Review the ignored entry") && !Can(ignored,Honoured) &&
            ignored.State.Turns[^1].Participation is { Boundary:"refused", SetBy:"ina" },
            "respecting and ignoring a refusal have distinct consequences");
        var shifted = opening.State with { ExperienceHistory =
            [new(2,2,opening.State.SceneId,"roy","contact","identity","masked",null) { SubjectId="ina" },
             new(2,2,opening.State.SceneId,"roy","contact","identity","recognized",null) { SubjectId="ina" }] };
        Check.That(StoryEngine.ResolveCustom(book, shifted, Final) == null, "restoring an identity does not revive permission");
        var interrupted = opening.State with { ExperienceHistory =
            [new(2,2,opening.State.SceneId,"ina","call","encounter","interrupt",null) { SubjectId="bea" }] };
        Check.That(StoryEngine.ResolveCustom(book, interrupted, Final) == null, "a real interruption ends the sequence");
        var veto = Build(SequenceDraft(original, veto:true));
        var path = StoryEngine.Start(veto, veto.Scenarios.Single().Id);
        foreach (var label in new[] { Negotiate, First })
            path = StoryEngine.Apply(veto,path,StoryEngine.ResolveCustom(veto,path,label)!);
        Check.That(StoryEngine.ResolveCustom(veto,path,Final) == null &&
            StoryEngine.Suggest(veto,path).Any(a=>a.Label==PartnerStop), "a partner's own stop prevents continuation");
        var done = StoryEngine.Apply(veto, path, StoryEngine.ResolveCustom(veto,path,PartnerStop)!);
        Check.That(done.Turns[^1].Participation is { Boundary:"withdrawn", SetBy:"roy", AgreementRevision:1 },
            "the partner's withdrawal points back to the original terms");
        await SequenceJournalAsync(book);
        Console.WriteLine("Passed staged agreements, audience, interruptions, pause, mutual resumption, participant control and history.");
    }

    private static async Task SequenceJournalAsync(BookEdition book)
    {
        var temp=Directory.CreateTempSubdirectory("numa-sequence-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(temp.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            foreach(var label in new[] { Negotiate,First,Pause,Resume,Final })
            {
                view=await reader.CustomAsync(view.Id,view.Revision,label,view.SubmissionId);
                if (label==Pause) Check.That(view.Participation is { Paused:true, Completed:1 }, "only current progress is visible");
            }
            var trace=reader.ReviewDecisions(await reader.GetAsync(view.Id)).Trace(3);
            Check.That(view.Participation==null && trace.Steps.Select(s=>s.Turn).SequenceEqual([1,2,3,4,5]),
                "journal preserves all stages through pause and resumption");
        }
        finally { temp.Delete(true); }
    }
}
