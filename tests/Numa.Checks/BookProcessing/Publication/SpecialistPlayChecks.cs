using Numa.BookStudio;
using Numa.Core;
using System.Text.Json;

namespace Numa.Checks;

internal static class SpecialistPlayChecks
{
    private const string Clerk="clerk-l";
    private const string Pilot="pilot-g";
    private const string Private="PRIVATE reasoning about whether the lists should be accessible.";
    private const string Rival="The clerk may be too busy to hear another request.";
    private const string Reason="Both encounters explicitly show Lina choosing to end the discussion.";

    internal static (ImportedBook Source,StudioDraft Draft,string Actor) Create()
    {
        string[] lines=[
            "Cora asked Lina about the cargo, and Lina replied to Cora but refused to discuss the freight list.",
            "Cora saw a lorry waiting beside the warehouse gate.",
            "Cora spoke to Lina, and Lina answered Cora briefly before refusing any further questions about the cargo.",
            "Cora asked Glen about the tide, and Glen replied to Cora by the landing."];
        var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,$"Day {i+1}",
            [new("quay-"+(i+1),i+1,i+1,line)])).ToArray();
        var source=new ImportedBook("Landing.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The landing","Writer","",["Cora"]));
        var host=draft.Cast.Single(c=>c.Name=="Cora");
        var cast=draft.Cast.Where(c=>c.Id==host.Id || c.Id==FullBookCompiler.BaselineId).ToList();
        var proof=lines.Select((text,i)=>new StudioEvidence("quay-"+(i+1),text)).ToArray();
        cast.Add(new(Clerk,"Lina",[],"A clerk.","","",[proof[0]]));
        cast.Add(new(Pilot,"Glen",[],"A pilot.","","",[proof[3]]));
        var scenes=draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList();
        foreach (var (i,text) in lines.Index())
        {
            List<string> present=i switch { 0 or 2=>[Clerk],3=>[Pilot],_=>[] };
            scenes.Add(new(10*(i+1),i+1,host.Id,chapters[i].Title,"Port",text,present,[],[proof[i]],[],
                [new("Continue as Cora","The moment passes.","",null,null,"","")])
            {
                SourceContext=text,
                Participants=present.Select(p=>new SceneParticipant(p,true,null,[proof[i]])
                    { CanConverse=true,HearsSpeech=true }).ToList()
            });
        }
        var windows=StudioSource.Windows(source).Count();
        var literary=new LiteraryReading(1,source.Sha256,windows,windows,lines.Sum(s=>s.Length),[])
            { EmptyWindows=windows };
        return (source,draft with { Scenes=scenes,Cast=cast,Literary=literary },host.Id);
    }

    private static SpecialistFinding Finding(StudioDraft draft,string reader)
    {
        StudioEvidence Cite(int chapter)=>draft.Scenes.Single(s=>s.Viewpoint==reader && s.Chapter==chapter).Evidence.Single();
        return new("relationships",reader,Clerk,10,30,1,3,Cite(1),Cite(3),Private,Rival,"supported",Reason,"distance");
    }

    internal static (ImportedBook Source,StudioDraft Draft,string Actor) Prepare()
    {
        var (source,draft,actor)=Create();
        var idea=Finding(draft,actor);
        var input=draft with {Specialists=LiterarySpecialists.Bind(source,[idea],1,0,0)};
        Check.That(LiterarySpecialists.Valid(input,source),"a local speaker and the two moments are grounded");
        var revised=SpecialistPlay.Rehearse(input,source,[actor],default);
        Check.That(revised.Specialists?.Findings is [{Tendency:"distance"}],
            "the later independent response changes in actual play without changing the offered question");
        return (source,revised,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-specialist-response-");
        try
        {
            var (source,draft,actor)=Prepare();
            var idea=draft.Specialists!.Findings.Single();
            var baseline=draft with {Specialists=null};
            var ordinary=EditionCompiler.Rehearse(baseline,source,[actor]);
            var saved=JsonSerializer.Deserialize<StudioDraft>(
                JsonSerializer.SerializeToUtf8Bytes(draft,StudioWorkspace.Json),StudioWorkspace.Json)!;
            var target=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(target,"quay","1.0","The quay","Writer",saved,source,[actor]);
            var edition=StoryPackage.Load(target);
            var book=edition.Book;
            var json=await File.ReadAllTextAsync(Path.Combine(target,"book.json"));
            Check.That(SpecialistPlay.Applied(edition,saved,idea) &&
                !json.Contains(Private) && !json.Contains(Rival) && !json.Contains(Reason) &&
                book.Scenes.Where(s=>s.ResponsePolicies!=null).All(s=>s.ViewpointId==actor && s.Chapter==3),
                "only a local response policy crosses into the edition, never private analysis or earlier scenes");

            Reading Start(StoryPackage package)=>package.StartReading($"as-{actor}");
            Reading Next(StoryPackage package,Reading state)=>EditionPlaytest.Restore(StoryEngine.Apply(package.Book,state,
                StoryEngine.Available(package.Book,state).Single(ReadingControls.Continue).Id));
            StoryAction Ask(StoryPackage package,Reading state,string speaker)=>StoryEngine.Available(package.Book,state)
                .Single(m=>m.Interaction?.Target==speaker);
            Reading Reply(StoryPackage package,Reading state,string speaker)=>
                EditionPlaytest.Restore(StoryEngine.Apply(package.Book,state,Ask(package,state,speaker).Id));

            var opening=Start(edition);
            var initial=Reply(edition,opening,Clerk);
            Check.That(SocialDynamics.Transcript(initial)?.Detail==SocialDynamics.Transcript(Reply(ordinary,Start(ordinary),Clerk))?.Detail,
                "a later interpretation cannot influence the earlier encounter");
            var at=Next(edition,Next(edition,opening));
            var original=Next(ordinary,Next(ordinary,Start(ordinary)));
            var first=Ask(edition,at,Clerk);
            var plain=Ask(ordinary,original,Clerk);
            var played=Reply(edition,at,Clerk);
            var spoken=EditionPlaytest.Restore(CharacterDialogue.Speak(book,at,Clerk,first.Interaction!.Words,null).State);
            var refusal=SocialDynamics.Transcript(played);
            Check.That(first.Label==plain.Label && first.Passage==plain.Passage &&
                refusal is { DeliberateReply:true,ActorId:Clerk,Response:"refused" } &&
                refusal.Detail==SocialDynamics.Transcript(spoken)?.Detail &&
                refusal.Detail!=SocialDynamics.Transcript(Reply(ordinary,original,Clerk))?.Detail &&
                played.Facts.SequenceEqual(at.Facts) && played.SituationHistory.SequenceEqual(at.SituationHistory),
                "offered and typed speech earn the same independently chosen refusal after reload");
            var gone=Next(edition,at);
            Check.That(!gone.CharacterMemories.Any(m=>m.CharacterId==Clerk && m.Kind=="heard-from") &&
                SocialDynamics.Transcript(Reply(edition,gone,Pilot))?.Detail==
                SocialDynamics.Transcript(Reply(ordinary,Next(ordinary,original),Pilot))?.Detail,
                "skipping the exchange leaves no hearing receipt and an unrelated speaker retains the original response");

            var quiet=baseline with
            {
                Scenes=baseline.Scenes.Select(s=>s.Viewpoint==actor && s.Chapter==3 ? s with
                    { Participants=s.Participants.Select(p=>p with {HearsSpeech=false}).ToList() } : s).ToList()
            };
            var cannotHear=SpecialistPlay.Rehearse(quiet with {Specialists=draft.Specialists},source,[actor],default);
            Check.That(cannotHear.Specialists?.Findings is [{Tendency:null,Decision:"supported"}],
                "a valid editorial finding stays private when the contact cannot hear");
            var competing=idea with { Area="psychology",Tendency="support",
                Interpretation="The clerk may want to help Cora with a separate issue." };
            var conflict=baseline with {Specialists=LiterarySpecialists.Bind(source,[idea,competing],2,0,0)};
            var kept=SpecialistPlay.Rehearse(conflict,source,[actor],default);
            Check.That(kept.Specialists?.Findings.Count==2 && kept.Specialists.Findings.All(f=>f.Tendency==null),
                "two conflicting local aims cannot force a new response");
            var scan=new DirectionTarget(actor,"Cora","consistency",3,30,idea.Later,1,10,idea.Earlier);
            var caution=new DirectionFinding(1,"change",Private,Rival,"asked Lina about the cargo",
                "refusing any further questions","ambiguous",Reason);
            var challenged=draft with {Direction=LiteraryDirection.Bind(source,[scan],[caution],1)};
            Check.That(LiteraryDirection.Valid(challenged,source) &&
                SpecialistPlay.Rehearse(challenged,source,[actor],default).Specialists?.Findings is [{Tendency:null}],
                "an unresolved consistency check cannot be bypassed through a second specialist");
            var scene=draft.Scenes.Single(s=>s.Viewpoint==actor && s.Chapter==3);
            var prior=new CharacterFinding(3,"intention","source","A pre-existing personal intention.",
                actor,true,idea.Later,null){Aim="verify"};
            var cast=draft.Cast.Select(c=>c.Id==Clerk ? c with { Study=new(2,1,1,[prior]) }:c).ToDictionary(c=>c.Id);
            Check.That(SpecialistPlay.Policies(scene,cast,SpecialistPlay.Index(draft,source)) is [{Aim:"verify"}],
                "a reviewed character policy takes precedence");
            var modified=source with {Chapters=source.Chapters.Select(ch=>ch.Number==1 ?
                ch with {Paragraphs=[ch.Paragraphs.Single() with {Text="Cora boarded a ship."}]}:ch).ToArray()};
            Check.That(!LiterarySpecialists.Valid(draft,modified) && SpecialistPlay.Index(draft,modified)==null &&
                !SpecialistPlay.Applied(ordinary,draft,idea),
                "a stale citation or unchecked edition cannot claim the new response");
            Check.Throws<OperationCanceledException>(()=>SpecialistPlay.Rehearse(draft,source,[actor],new(true)),
                "cancellation precedes any simulation");
            Console.WriteLine("Passed specialist behavior, local speech, competing aims, publication privacy, skip and reload.");
        }
        finally { temp.Delete(true); }
    }
}
