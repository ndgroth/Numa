using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    internal static async Task SocialPerceptionAsync()
    {
        const string cue="Roy stood by the mirror";
        const string page="Ina opened the studio log the following day. Roy stood by the mirror, a finger on his cuff.";
        const string feeling="She was embarrassed about the space she had left for the last verse.";
        const string other="He might have been checking how the sleeve hung.";
        const string watched="Notice where they are looking", quiet="Study the gesture quietly";
        const string change="Close the register", gesture="Set the velin edge upright";
        const string shown="set the velin edge upright";
        var (source,baseDraft)=PrivateFixture();
        source=source with {Chapters=source.Chapters.Select(c=>c.Number==3 ?
            c with {Paragraphs=[new("s3",3,3,page)]} : c).ToArray()};
        var evidence=new StudioEvidence("s3",page);
        var room=new AdaptedScene(3,3,"ina","The mirror","Office",page,[],[],[evidence],[],
            [new(change,"Ina closed the register.","",null,null,"",""),
             new(gesture,"Ina set the velin edge upright.","",null,null,"",""){Local=true},baseDraft.Scenes[2].Choices[0]]);
        var original=baseDraft with {PrivateDecisions=null,Scenes=[baseDraft.Scenes[0],baseDraft.Scenes[1],room,baseDraft.Scenes[3]]};
        Dictionary<string,Microsoft.Extensions.Primitives.StringValues> fields=new()
        {
            ["audience.apply"]="yes",["audience.observer"]="roy",["audience.citation"]="0",
            ["audience.quote"]=cue,["audience.sight"]="yes",["audience.hearing"]="no",["audience.focus"]="open"
        };
        Check.Throws<InvalidDataException>(()=>SceneAudienceEdit.Apply(original,room,new FormCollection(fields)),
            "a mention alone does not establish physical presence");
        fields["audience.present"]="yes";
        fields["hearing.mode"]="sight";
        fields["hearing.choice"]="1";
        fields["hearing.sight"]=shown;
        var withAudience=await EditPrivateSceneAsync(original,source,2,fields);
        Check.That(withAudience.Form.Contains("Who can see and hear?") && withAudience.Reopened.Contains("Roy") &&
            withAudience.Book.Scenes.Single(s=>s.Chapter==3 && s.ViewpointId=="ina").People.Single() is
                { Id:"roy",ObservesActions:true,HearsSpeech:false },"a reviewed citation supplies a specific visual observer");
        Check.That(withAudience.Book.Scenes.SelectMany(s=>s.Actions).Single(a=>a.Label==gesture) is
            {Audible:false,Hearing:{Sight:shown,Lines.Count:0}},"a silent gesture keeps its own visual evidence");
        StudioDraft SetViewer(string focus)
        {
            fields["audience.focus"]=focus;
            var updated=SceneAudienceEdit.Apply(original,room,new FormCollection(fields));
            updated=HearingEdit.Apply(updated,original.Cast,new FormCollection(fields));
            return original with {Scenes=[original.Scenes[0],original.Scenes[1],updated,original.Scenes[3]]};
        }
        var open=SetViewer("open");
        var hidden=SetViewer("concealed");
        Dictionary<string,Microsoft.Extensions.Primitives.StringValues> moment=new()
        {
            ["inner.kind"]="watched",["inner.subject"]="roy",["inner.cue"]=cue,["inner.feeling"]=feeling,
            ["inner.otherReading"]=other,["inner.thought"]="He could see where her pen had stopped.",
            ["inner.hope"]="Perhaps he had missed the figures.",["inner.fear"]="He would ask about the missing verse.",
            ["inner.source"]="3",["inner.act"]="1"
        };
        var saved=await EditPrivateSceneAsync(open,source,2,moment);
        Check.That(saved.Book.FormatVersion==BookEdition.PerceptionFormat && saved.Reopened.Contains(feeling) &&
            saved.Reopened.Contains(other),"the scene editor keeps the viewpoint's reaction separate from an alternative");
        StudioDraft WithMoment(StudioDraft input,string kind)
        {
            moment["inner.kind"]=kind;
            return PrivateDecisionEdit.Apply(input,2,new FormCollection(moment));
        }
        PublishedBook Compile(StudioDraft draft)
        {
            var package=EditionCompiler.Rehearse(draft,source,["ina"]);
            return new(package.Book,package.Guide,"mirror",new Dictionary<string,string>());
        }
        var edition=Compile(WithMoment(open,"watched"));
        var book=edition.Book;
        static async Task<SavedRun> Reach(PublishedBook title)
        {
            var run=PreviewNavigation.Open(title,StoryEngine.Start(title.Book,title.Book.Scenarios.Single().Id));
            foreach(var label in new[]{Attend,Leave})
                run=await PreviewNavigation.AdvanceAsync(title,run,null,label,()=>null);
            return run;
        }
        static bool Can(PublishedBook title,SavedRun run,string label)=>StoryEngine.ResolveCustom(title.Book,run.State,label)!=null;
        static async Task<SavedRun> Play(PublishedBook title,SavedRun run,string label)
        {
            var result=await PreviewNavigation.AdvanceAsync(title,run,null,label,()=>null);
            return JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(result))!;
        }
        var active=await Reach(edition);
        Check.That(Can(edition,active,watched) && !Can(edition,active,change) && Can(edition,active,ReturnVisit),
            "open scrutiny is noticeable but the change of course is optional");
        var aware=await Play(edition,active,watched);
        Check.That(InteriorNote.For(edition,aware,3) is { Reaction:feeling,Alternative:other } &&
            aware.State.Minute==active.State.Minute && Can(edition,aware,change) &&
            !JsonSerializer.Serialize(aware).Contains(feeling) && aware.State.CharacterMemories.Count==active.State.CharacterMemories.Count,
            "embarrassment remains private and unlocks an actual option");
        var adjusted=await Play(edition,aware,change);
        Check.That(adjusted.State.Turns[^1].Interior?.EarlierRevision==3 &&
            !Can(edition,ReaderLibrary.ForkSnapshot(adjusted,2),change),"a fork can omit the observation");
        var masked=active.State with { ExperienceHistory=[new(2,0,active.State.SceneId,"ina","person","identity",
            "hidden","Stranger"){SubjectId="roy"}] };
        Check.That(StoryEngine.ResolveCustom(book,masked,watched)==null,"no awareness of a named gaze without recognition");
        Check.Throws<BookValidationException>(()=>Compile(WithMoment(hidden,"watched")),
            "a concealed focus cannot grant awareness simply because it exists");
        var discreet=Compile(WithMoment(hidden,"study"));
        var unseen=await Reach(discreet);
        var scene=discreet.Scene(unseen.State.SceneId);
        Check.That(!Attention.NoticesWatching(scene,unseen.State,"ina","roy") &&
            Can(discreet,unseen,quiet) && !Can(discreet,unseen,watched),"quiet study does not expose a concealed observer");
        var nod=await Play(discreet,unseen,gesture);
        Check.That(nod.State.CharacterMemories.Any(m=>m.CharacterId=="roy" && m.Kind=="witnessed-action" && m.Item==shown) &&
            !Can(discreet,nod,change),"a concealed observer can actually see the nod without signaling awareness");
        var considered=await Play(discreet,unseen,quiet);
        Check.That(Can(discreet,considered,change) && !considered.State.Turns.Last().Passage.Contains(feeling),
            "studying a gesture privately can affect a decision independently of being watched");

        var focus=open.Scenes[2].World!.Social!.Attention!.Single();
        var closed=focus with {Rule=focus.Rule with {Barrier="door"}};
        var behind=open.Scenes[2] with {World=new() {Social=new(){Attention=[closed]}},
            Participants=[open.Scenes[2].Participants[0] with {HearsSpeech=true}]};
        var byEar=Compile(open with {Scenes=[open.Scenes[0],open.Scenes[1],behind,open.Scenes[3]]});
        var missed=await Play(byEar,await Reach(byEar),gesture);
        Check.That(!missed.State.CharacterMemories.Any(m=>m.CharacterId=="roy" && m.Revision==missed.State.Revision),
            "a silent act behind a door never produces a hearing receipt");
        const string words="“Will the velin arrive today?”";
        var question=room with {Choices=[new("Ask about the velin",words+" Ina asked.","",null,null,"",""),
            room.Choices[^1]],Speech=[new("ina",words)]};
        var trialBook=Compile(original with {Scenes=[original.Scenes[0],original.Scenes[1],question,original.Scenes[3]]});
        var visit=await Reach(trialBook);
        var origin=trialBook.Scene(visit.State.SceneId);
        var asked=origin.Actions.Single(a=>a.Label=="Ask about the velin");
        var previous=JsonSerializer.Serialize(visit);
        Check.That(origin.RehearseListener(trialBook.Book,visit.State,asked,"roy",cue,words,null) is
            {HeardWords:true,SawGesture:false} && origin.People.Count==0 && previous==JsonSerializer.Serialize(visit),
            "an exact attributed line can be tried without adding a bystander to the edition or the save");
        Check.That(origin.RehearseListener(trialBook.Book,visit.State,asked,"roy",cue,"“Another question?”",null)==null &&
            origin.RehearseListener(trialBook.Book,visit.State,asked,"roy",cue,words,"arrive today")==null &&
            origin.RehearseListener(trialBook.Book,visit.State,asked,"absent-role",cue,words,null)==null,
            "refuse invented speech, speech passed as a gesture and unidentified recipients");
        var reverse=new CitedWorldRule<AttentionRule>(new("ina",cue){SpeakerId="roy",Barrier="wall"},"source",focus.Evidence);
        var obscured=open.Scenes[2] with {World=new() {Social=new(){Attention=[focus,reverse]}}};
        var blocked=Compile(WithMoment(open with {Scenes=[open.Scenes[0],open.Scenes[1],obscured,open.Scenes[3]]},"watched"));
        var oneWay=await Reach(blocked);
        Check.That(!Can(blocked,oneWay,watched) &&
            (await Play(blocked,oneWay,gesture)).State.CharacterMemories.Any(m=>m.CharacterId=="roy" && m.Kind=="witnessed-action"),
            "a one-way view does not reveal who is watching");
        fields["audience.quote"]="An unsupported claim.";
        Check.Throws<InvalidDataException>(()=>SceneAudienceEdit.Apply(original,room,new FormCollection(fields)),
            "stale evidence cannot supply a missing observer");
        var root=Directory.CreateTempSubdirectory("numa-awareness-");
        try
        {
            var catalog=await SocialDynamicsChecks.CouncilCatalogAsync(root.FullName,book);
            using var provider=new ProviderStub();
            using var http=new HttpClient(provider);
            var (writer,menus)=ProviderStub.Services(http,false);
            var reader=new ReaderLibrary(catalog,new MemoryStore(),new TestIdentity("session"),writer,menus);
            var view=await reader.StartAsync(book.Id,book.Scenarios.Single().Id);
            foreach (var label in new[]{Attend,Leave,watched})
                view=await reader.CustomAsync(view.Id,view.Revision,label,view.SubmissionId);
            view=await reader.GetAsync(view.Id);
            Check.That(view.Interior?.Reaction==feeling && !JsonSerializer.Serialize(view).Contains(feeling),
                "the private reaction returns only to the owning viewpoint");
            view=await reader.CustomAsync(view.Id,view.Revision,change,view.SubmissionId);
            var journal=reader.ReviewDecisions(await reader.GetAsync(view.Id));
            Check.That(journal.Trace(4).Steps.Any(s=>s.Turn==3),"the actual decision links back to awareness");
        }
        finally {root.Delete(true);}
        Console.WriteLine("Passed social perception, open and concealed attention, body language, embarrassment, one-way sightlines, private journal and forks.");
    }
}
