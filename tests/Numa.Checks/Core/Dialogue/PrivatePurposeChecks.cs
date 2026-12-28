using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    private const string AimLabel="Set a private aim", GuardLabel="Consider what they noticed";
    private const string AimText="She wanted to find out who could read the back of the card.";
    private const string SurfaceText="She wanted to check the tuning mark.";
    private const string DoubtText="Perhaps Roy had recognised the figures on the back.";
    private const string OtherReading="He might simply have been looking at the clock.";
    private const string AdaptLabel="Turn the card face down", SignText="Roy looked at the clock twice.";

    internal static async Task PrivatePurposeAsync()
    {
        var (source,draft)=PrivateFixture();
        const string page=Later+" "+SignText;
        var cite=new StudioEvidence("s3",page);
        source=source with {Chapters=source.Chapters.Select(c=>c.Number==3 ?
            c with {Paragraphs=[new("s3",3,3,page)]} : c).ToArray()};
        var third=new AdaptedScene(3,3,"ina","The clock","Office",page,["roy"],[],[cite],[],
            [new(AdaptLabel,"Ina turned the card face down.","",null,null,"",""),draft.Scenes[2].Choices[0]])
            { Participants=[new("roy",true,null,[cite])] };
        draft=draft with {PrivateDecisions=null,Scenes=[draft.Scenes[0],draft.Scenes[1],third,draft.Scenes[3]]};
        Dictionary<string,Microsoft.Extensions.Primitives.StringValues> purpose=new()
        {
            ["inner.kind"]="intended",["inner.cue"]="closed booth",["inner.desire"]=AimText,
            ["inner.hope"]="Someone might look up.",["inner.fear"]="It could cost her the session.",
            ["inner.thought"]="She had a second use for the card.",["inner.gesture"]="lifted the tuning card",
            ["inner.impression"]=SurfaceText,["inner.move"]="1"
        };
        Dictionary<string,Microsoft.Extensions.Primitives.StringValues> suspicion=new()
        {
            ["inner.kind"]="guarded",["inner.cue"]=SignText,["inner.earlier"]="2",["inner.person"]="roy",
            ["inner.thought"]=DoubtText,["inner.alternative"]=OtherReading,["inner.hope"]="He might have missed the last line.",
            ["inner.fear"]="He might already know.",["inner.act"]="1",["inner.source"]="3"
        };
        var savedAim=await EditPrivateSceneAsync(draft,source,1,purpose);
        Check.That(savedAim.Form.Contains("inner.gesture") && savedAim.Reopened.Contains(SurfaceText) &&
            savedAim.Book.Scenes.Any(s=>s.Interior?.Purpose?.Impression==SurfaceText),
            "the real editor preserves the intended impression and public action");
        draft=PrivateDecisionEdit.Apply(draft,1,new FormCollection(purpose));
        var savedSuspicion=await EditPrivateSceneAsync(draft,source,2,suspicion);
        Check.That(savedSuspicion.Form.Contains("inner.alternative") && savedSuspicion.Reopened.Contains(OtherReading) &&
            savedSuspicion.Book.Scenes.Any(s=>s.Interior?.Suspicion?.Alternative==OtherReading),
            "the real editor preserves the possible misreading without overwriting the first decision");
        draft=PrivateDecisionEdit.Apply(draft,2,new FormCollection(suspicion));
        draft=PrivateDecisionEdit.Apply(draft,3,new FormCollection(new()
        {
            ["inner.kind"]="",["inner.act"]="1",["inner.source"]="2"
        }));
        PublishedBook Compile(StudioDraft input)
        {
            var package=EditionCompiler.Rehearse(input,source,["ina"]);
            return new(package.Book,package.Guide,"velin",new Dictionary<string,string>());
        }
        var published=Compile(draft);
        var book=published.Book;
        Check.That(book.FormatVersion==BookEdition.SubtextFormat,"subtext requires a new package contract");
        static SavedRun OpenBook(PublishedBook edition)=>PreviewNavigation.Open(edition,
            StoryEngine.Start(edition.Book,edition.Book.Scenarios.Single().Id));
        static async Task<SavedRun> Play(PublishedBook edition,SavedRun run,params string[] steps)
        {
            foreach(var step in steps) run=await PreviewNavigation.AdvanceAsync(edition,run,null,step,()=>null);
            return JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(run))!;
        }
        bool Can(SavedRun run,string label)=>StoryEngine.ResolveCustom(book,run.State,label)!=null;
        var before=await Play(published,OpenBook(published),Attend);
        var plan=await Play(published,before,AimLabel);
        var deliberate=await Play(published,plan,Gesture);
        var ordinary=await Play(published,before,Gesture);
        static string[] Saw(SavedRun run)=>run.State.CharacterMemories
            .Where(m=>m.CharacterId=="roy" && m.Kind=="witnessed-action").Select(m=>m.Item).ToArray();
        Check.That(Can(before,Gesture) && Can(plan,Gesture) && !Can(ordinary,AimLabel),"a plan cannot be formed retroactively");
        Check.That(InteriorNote.For(published,plan,2) is {Impression:SurfaceText,Desire:AimText},"only the viewpoint sees the intended impression");
        Check.That(plan.State.Minute==before.State.Minute && plan.State.CharacterMemories.Count==before.State.CharacterMemories.Count,
            "setting an aim has no public cost or effect");
        Check.That(deliberate.State.Turns[^1].Passage==ordinary.State.Turns[^1].Passage,"the gesture is identical");
        Check.That(Saw(ordinary).Length==1 && Saw(ordinary).SequenceEqual(Saw(deliberate)),
            "the very same gesture can have different purposes without transferring a thought");
        var encounter=await Play(published,deliberate,Leave);
        var innocent=await Play(published,ordinary,Leave);
        var abandoned=await Play(published,plan,Leave);
        Check.That(Can(encounter,GuardLabel) && !Can(innocent,GuardLabel) && !Can(abandoned,GuardLabel) &&
            !Can(encounter,AdaptLabel) && Can(encounter,ReturnVisit),"action and prior intention are both necessary");
        Check.That(Can(await Play(published,encounter,ReturnVisit),Collect) &&
            !Can(await Play(published,abandoned,ReturnVisit),Collect) && !Can(await Play(published,innocent,ReturnVisit),Collect),
            "the purpose alone cannot replace carrying it out");
        await Check.ThrowsAsync<InvalidOperationException>(()=>Play(published,innocent,AdaptLabel),
            "typing an unearned choice does not make it available");
        var considered=await Play(published,encounter,GuardLabel);
        var note=InteriorNote.For(published,considered,5);
        Check.That(note is {EarlierTurn:2,PublicTurn:3,PublicCue:"lifted the tuning card",Alternative:OtherReading} &&
            Can(considered,AdaptLabel) && StoryEngine.Suggest(book,considered.State).Any(a=>a.Label==AdaptLabel) &&
            considered.State.CharacterBeliefs.SequenceEqual(encounter.State.CharacterBeliefs) &&
            !JsonSerializer.Serialize(considered).Contains(AimText) && !JsonSerializer.Serialize(considered).Contains(DoubtText),
            "suspicion makes a new tactic possible and grants nobody knowledge");
        var adapted=await Play(published,considered,AdaptLabel);
        var fork=ReaderLibrary.ForkSnapshot(adapted,1);
        Check.That(!Can(await Play(published,fork,Gesture,Leave),GuardLabel),
            "forking before the private aim erases the unplayed meaning");
        var wrong=considered.State with {Turns=[..considered.State.Turns.Take(4),
            considered.State.Turns[^1] with {Interior=considered.State.Turns[^1].Interior! with {PublicRevision=4}}]};
        Check.That(StoryEngine.ResolveCustom(book,wrong,AdaptLabel)==null,"a substituted action receipt cannot support suspicion");
        var masked=encounter.State with {ExperienceHistory=[new(4,0,encounter.State.SceneId,"ina","person","identity",
            "hidden","Stranger"){SubjectId="roy"}]};
        Check.That(StoryEngine.ResolveCustom(book,masked,GuardLabel)==null,"the observer must be identifiable now");
        PublishedBook Obscure(int index,string actor,string viewer)
        {
            var scene=draft.Scenes[index];
            var evidence=scene.Evidence[0];
            var changed=scene with {World=new()
            {
                Social=new() {Attention=[new(new(viewer,evidence.Quote){SpeakerId=actor,Barrier="wall"},"source",evidence)]}
            }};
            return Compile(draft with { Scenes=draft.Scenes.Select((s,i)=>i==index ? changed : s).ToList() });
        }
        var missed=Obscure(1,"ina","roy");
        var mistaken=await Play(missed,OpenBook(missed),Attend,AimLabel,Gesture,Leave,GuardLabel);
        Check.That(Saw(mistaken).Length==0 && StoryEngine.ResolveCustom(missed.Book,mistaken.State,AdaptLabel)!=null,
            "a person can wrongly suspect detection even though the earlier gesture was unseen");
        var hidden=Obscure(2,"roy","ina");
        var blocked=await Play(hidden,OpenBook(hidden),Attend,AimLabel,Gesture,Leave);
        Check.That(StoryEngine.ResolveCustom(hidden.Book,blocked.State,GuardLabel)==null,
            "a hidden later reaction cannot supply the visible sign");
        suspicion["inner.alternative"]=DoubtText;
        Check.Throws<BookValidationException>(()=>Compile(PrivateDecisionEdit.Apply(draft,2,new FormCollection(suspicion))),
            "a suspicion needs another reading");
        purpose["inner.gesture"]="a different gesture";
        Check.Throws<BookValidationException>(()=>Compile(PrivateDecisionEdit.Apply(draft,1,new FormCollection(purpose))),
            "the intended public gesture has to match the actual words");
        var root=Directory.CreateTempSubdirectory("numa-purpose-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(root.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            view=await reader.CustomAsync(view.Id,view.Revision,Attend,view.SubmissionId);
            Check.That(view.PrivateAim is {Aim:AimText,Impression:SurfaceText,Gesture:Gesture} &&
                !JsonSerializer.Serialize(view).Contains(AimText),
                "the reader can review the reason before choosing without saving it as an observation");
            foreach (var label in new[]{AimLabel,Gesture,Leave,GuardLabel})
                view=await reader.CustomAsync(view.Id,view.Revision,label,view.SubmissionId);
            view=await reader.GetAsync(view.Id);
            Check.That(view.PrivateAim==null && view.Interior is {Thought:DoubtText,Alternative:OtherReading} &&
                !JsonSerializer.Serialize(view).Contains(DoubtText),"only the personal reading sees the interpretation");
            view=await reader.CustomAsync(view.Id,view.Revision,AdaptLabel,view.SubmissionId);
            var journal=reader.ReviewDecisions(await reader.GetAsync(view.Id));
            var trace=journal.Trace(6).Steps;
            Check.That(new[]{2,3,5,6}.All(n=>trace.Any(step=>step.Turn==n)),"journal traces the private aim, real act, suspicion and adjustment");
        }
        finally {root.Delete(true);}
        Console.WriteLine("Passed private purpose, outward action, competing explanation, mistaken suspicion, sightlines, adaptation, journal and fork.");
    }
}
