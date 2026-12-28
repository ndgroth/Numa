using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class CircleImportChecks
{
    private const string Vat="The dye vat could take just one more length of cloth.";
    private const string Banner="Tessa had first choice to dye a saffron banner.";
    private const string Pennant="Omar hoped to dye a crimson pennant.";
    private const string Drain="Juno checked the drain below the dye vat for a splash of colour.";
    private const string Table="The cutting table had room for one final pattern.";
    private const string Vent="Lina had first choice to cut a round vent.";
    private const string Patch="Tessa needed to cut a triangular patch.";
    private const string Report="Omar would tell Lina if Tessa made way for him at the dye vat.";
    private const string SharedAim="Tessa and Lina worked together to mend the village shelters.";
    private const string Confidence="Lina trusted Omar on matters of craft.";
    private const string Response="Lina liked to give her turn to anyone who had helped a neighbour.";
    private const string Scraps="Juno examined the cutting table for scraps of canvas.";
    private const string Elsewhere="Juno crossed the footbridge.";
    private const string Private="Private background from the tailoring guild.";
    private const string Interpretation="Word of an earlier kindness could persuade Lina to let Tessa finish the repair.";
    private const string Assist="Tessa stepped aside to let Omar use the dye vat.";

    private static (ImportedBook Source,StudioDraft Draft,string Actor) Create()
    {
        string[] lines=[$"Juno entered the dyehouse. {Vat} {Banner} {Pennant} Tessa and Omar watched Juno.",
            $"Juno returned to the dyehouse. {Drain}",
            $"Juno entered the loft. {Table} {Vent} {Patch} {Report} {SharedAim} {Confidence} {Response} Lina, Tessa and Omar watched Juno.",
            $"Juno returned to the loft. {Scraps}",Elsewhere];
        string[] titles=["Pigment","The drain","Canvas","Scraps","Crossing"];
        var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,titles[i],
            [new("thread-"+(i+1),i+1,i+1,line)])).ToArray();
        var source=new ImportedBook("Shelters.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The shelters","Writer","",["Juno"]));
        var host=draft.Cast.Single(c=>c.Name=="Juno");
        var cast=draft.Cast.Where(c=>c.Id==host.Id || c.Id==FullBookCompiler.BaselineId).ToList();
        var proof=lines.Select((text,i)=>new StudioEvidence("thread-"+(i+1),text)).ToArray();
        cast.Add(new("worker-t","Tessa",[],"A tailor.",Private,Private,[proof[0]]));
        cast.Add(new("worker-o","Omar",[],"A dyer.",Private,Private,[proof[0]]));
        cast.Add(new("worker-l","Lina",[],"A tent maker.",Private,Private,[proof[2]]));
        var scenes=draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList();
        foreach (var (i,text) in lines.Index())
        {
            List<string> present=i switch
            {
                0=>["worker-t","worker-o"],
                2=>["worker-l","worker-t","worker-o"],
                _=>[]
            };
            var place=i switch { <2=>"Dyehouse",<4=>"Loft",_=>"Footbridge" };
            scenes.Add(new(10*(i+1),i+1,host.Id,titles[i],place,text,present,[],[proof[i]],[],
                [new("Continue as Juno","The moment passes.","",null,null,"","")])
            {
                SourceContext=text,PlaceId=place.ToLowerInvariant(),
                Participants=present.Select(p=>new SceneParticipant(p,true,null,[proof[i]])
                    { CanConverse=true,HearsSpeech=true }).ToList()
            });
        }
        var windows=StudioSource.Windows(source).Count();
        var literary=new LiteraryReading(1,source.Sha256,windows,windows,lines.Sum(s=>s.Length),[])
            { EmptyWindows=windows };
        return (source,draft with { Scenes=scenes,Cast=cast,Literary=literary },host.Id);
    }

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=Create();
        var editor=new Editor();
        var prepared=await AmbitionReview.PrepareAsync(draft,source,[actor],editor,folder,null,default);
        Check.That(editor is { Writes:2,Reviews:2,Links:1,Judgements:1 } &&
            prepared.Ambitions is { Version:3,Development:null,
                Plans:[{ Chapter:1,LaterChapter:2 },{ Chapter:3,LaterChapter:4 }],
                Circle:{ HelperId:"worker-t",WitnessId:"worker-o",ListenerId:"worker-l",
                    Report.Quote:Report,SharedAim.Quote:SharedAim,Response.Quote:Response,Interpretation:Interpretation } } &&
            AmbitionReview.Problems(prepared,source).Count==0,
            $"two reviewed opportunities support a witnessed report ({editor.Writes} proposals, " +
            $"{editor.Reviews} reviews, {editor.Links} links, {editor.Judgements} judgements, " +
            $"{prepared.Ambitions?.Plans.Count ?? 0} retained encounters)");
        return (source,prepared,actor);
    }

    internal static async Task RunAsync()
    {
        Check.That(SourcePhrases.Location("Juno entered the loft — Omar would tell Lina if anyone came.")=="Loft" &&
            SourcePhrases.Location("Juno entered the loft if the door opened.")==null &&
            SourcePhrases.Location("If invited, Juno entered the loft — Omar would wait.")==null &&
            SourcePhrases.Location("Juno waited — Omar would enter the loft if invited.")==null &&
            SourcePhrases.Location("Juno imagined she entered the loft — Omar would wait if asked.")==null,
            "a separate future intention preserves only a definite arrival in the opening clause");
        var temp=Directory.CreateTempSubdirectory("numa-circle-");
        try
        {
            var folder=temp.FullName;
            var (source,prepared,actor)=await PrepareAsync(folder);
            var initial=Create().Draft;
            var study=prepared.Ambitions!;
            var circle=study.Circle!;
            var cached=await AmbitionReview.PrepareAsync(initial,source,[actor],StudioModelCalls.CacheOnly,folder,null,default);
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(prepared,StudioModelCalls.Options),
                StudioModelCalls.Options)!;
            Check.That(cached.Ambitions?.Fingerprint==study.Fingerprint && saved.Ambitions?.Circle==circle &&
                EditionCompiler.Check(saved,source,[actor]).Count==0,
                "the three roles, quotations and interpretation survive a saved draft and an offline resume");

            var path=Path.Combine(folder,"edition");
            EditionCompiler.Write(path,"shelters","1.0","The shelters","Writer",saved,source,[actor]);
            var package=StoryPackage.Load(path);
            var book=package.Book;
            var json=JsonSerializer.Serialize(book);
            Check.That(book.FormatVersion>BookEdition.DevelopmentFormat && !json.Contains(Private) &&
                !json.Contains(Interpretation) && json.Contains(Assist) &&
                study.Plans.SelectMany(p=>new[]{p.First,p.Second}).All(s=>!json.Contains(s.Aim) && json.Contains(s.Trace)),
                "all visible outcomes survive compilation without the editorial reasoning or cast notes");
            var reading=package.StartReading($"as-{actor}");
            foreach (var scene in initial.Scenes.Where(s=>s.Viewpoint==actor).OrderBy(s=>s.Order))
            {
                Check.That(book.FindScene(reading.SceneId)!.Passage==scene.Passage,
                    "the source passage remains available without the optional actions");
                reading=EditionPlaytest.Restore(StoryEngine.Apply(book,reading,
                    StoryEngine.Available(book,reading).Single(ReadingControls.Continue).Id));
            }
            Check.That(book.FindScene(reading.SceneId)!.Ending,"readers may skip both decisions and still finish");

            AmbitionStudy Rebind(SocialCircle link)=>AmbitionReview.Bind(source,study.Plans,circle:link);
            var invalid=new[]
            {
                AmbitionReview.Bind(source,study.Plans),
                study with { Circle=circle with { Interpretation="A different interpretation." } },
                Rebind(circle with { WitnessId=circle.ListenerId,ListenerId=circle.WitnessId }),
                Rebind(circle with { Interpretation=Assist }),
                Rebind(circle with { Report=study.Plans[0].Second.Evidence }),
                Rebind(circle with { Response=circle.SharedAim }),
                Rebind(circle with { SharedAim=circle.Report }),
                AmbitionReview.Bind(source,study.Plans.Reverse().ToArray(),circle:circle)
            };
            Check.That(invalid.All(s=>AmbitionReview.Problems(saved with { Ambitions=s },source).Count>0),
                "approval binds the direction, chronology, distinct evidence and interpretation");
            var stale=source with { Chapters=source.Chapters.Select(c=>c.Number==3 ? c with
                { Paragraphs=[c.Paragraphs.Single() with { Text="Juno found the loft empty." }] } : c).ToArray() };
            Check.That(AmbitionReview.Problems(saved,stale).Count>0,"edited source invalidates an unchanged fingerprint");
            var silent=saved with { Scenes=saved.Scenes.Select(s=>s.Viewpoint==actor && s.Chapter==3 ? s with
            {
                Participants=s.Participants.Select(p=>p.PersonId==circle.ListenerId ? p with { HearsSpeech=false } : p).ToList()
            } : s).ToList() };
            Check.That(AmbitionReview.Problems(silent,source).Count>0,"a changed listener cannot reuse old approval");
            var noExchange=new Editor();
            var muted=await AmbitionReview.PrepareAsync(silent with { Ambitions=null },source,[actor],noExchange,
                Path.Combine(folder,"cannot-hear"),null,default);
            Check.That(noExchange is { Links:0,Judgements:0 } && muted.Ambitions?.Circle==null,
                "a listener who cannot hear the report requires no extra editorial requests");

            foreach (var mode in new[]{"decline","invented","veto","misquoted","unsupported","empty","wrong-direction","name-only","no-trust","reuse"})
            {
                var editor=new Editor(mode);
                var location=Path.Combine(folder,mode);
                var result=await AmbitionReview.PrepareAsync(initial,source,[actor],editor,location,null,default);
                var retry=await AmbitionReview.PrepareAsync(initial,source,[actor],editor,location,null,default);
                Check.That(editor is { Writes:2,Reviews:2,Links:1 } &&
                    editor.Judgements==(mode is "decline" or "invented" ? 0 : 1) &&
                    result.Ambitions is { Version:1,Circle:null,Development:null,Plans:[{ Chapter:1 }] } &&
                    retry.Ambitions?.Fingerprint==result.Ambitions.Fingerprint &&
                    AmbitionReview.Problems(result,source).Count==0 &&
                    EditionCompiler.Rehearse(result,source,[actor]).Book.FormatVersion==BookEdition.AmbitionFormat,
                    $"a rejected social link preserves the earlier encounter and offline fallback ({mode})");
            }
            Console.WriteLine("Passed social circle import, direction, source checks, reviewer veto, privacy and offline replay.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Editor(string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        public int Writes,Reviews,Links,Judgements;

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            var json=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(maxTokens is >0 and <=4096 && !json.Contains(Private) && !json.Contains(Elsewhere) &&
                !json.Contains("worker-"),"review requests omit cast notes, actor keys and unrelated passages");
            if (prompt.StartsWith("NUMA_SOCIAL_CIRCLE_REVIEW",StringComparison.Ordinal))
            {
                Judgements++;
                if (mode=="empty") return Task.FromResult<JsonElement?>(null);
                return Reply(new
                {
                    helper="Tessa",witness=mode=="wrong-direction"?"Lina":"Omar",listener="Lina",
                    testimony=mode=="misquoted"?"made a promise":"tell Lina if Tessa made way for him",
                    objective=mode=="name-only"?"Lina":"mend the village shelters",
                    reaction="give her turn to anyone who had helped a neighbour",
                    confidence=mode switch { "no-trust"=>"","reuse"=>Report,_=>Confidence },
                    firsthand=true,voluntary=true,collective=mode!="unsupported",credible=true,compatible=true,approved=mode!="veto"
                });
            }
            if (prompt.StartsWith("NUMA_SOCIAL_CIRCLE",StringComparison.Ordinal))
            {
                Links++;
                Check.That(json.Contains(Report) && json.Contains(SharedAim) && json.Contains(Response),
                    "the three distinct cues for sharing, common purpose and possible support are visible");
                if (mode=="decline") return Reply(new { circle=(object?)null });
                return Reply(new { circle=new
                {
                    helper="Tessa",witness="Omar",listener="Lina",
                    report=mode=="invented"?"Omar promised to tell Lina about Tessa.":Report,
                    sharedAim=SharedAim,response=Response,interpretation=Interpretation
                } });
            }
            var dye=json.Contains(Vat);
            Check.That(dye!=json.Contains(Table),"each contest is considered from its own passage");
            if (prompt.StartsWith("NUMA_PRACTICAL_AMBITION_REVIEW",StringComparison.Ordinal))
            {
                Reviews++;
                return Reply(new
                {
                    first=dye?"Tessa":"Lina",second=dye?"Omar":"Tessa",resource=dye?"dye vat":"cutting table",
                    firstPurpose=dye?"dye a saffron banner":"cut a round vent",
                    secondPurpose=dye?"dye a crimson pennant":"cut a triangular patch",
                    opportunity=dye?"just one more length of cloth":"one final pattern",
                    continuity=dye?"a splash of colour":"scraps of canvas",
                    scarce=true,priority=true,independent=true,credible=true,observable=true,
                    distinct=true,@private=true,compatible=true,approved=true
                });
            }
            Writes++;
            Check.That(prompt.StartsWith("NUMA_PRACTICAL_AMBITION",StringComparison.Ordinal),"unexpected request");
            return dye ? Dyeing() : Cutting();
        }

        private static Task<JsonElement?> Dyeing()
        {
            var first=new
            {
                actor="Tessa",evidence=Banner,aim="Tessa wants a golden banner for her street.",
                encourage=new PreparedTurn("Nod to Tessa",["Signal Tessa"],"Juno nodded to Tessa."),
                claim="Tessa dipped the banner in saffron dye.",
                assist=Assist,withdraw="Tessa folded the length of cloth against her chest.",
                trace="A yellow streak ran across the lip of the drain.",
                followup=new PreparedTurn("Follow the yellow streak",["Trace the yellow line"],"Juno followed the streak to a tiny crack.")
            };
            var second=new
            {
                actor="Omar",evidence=Pennant,aim="Omar wants his pennant to stand out in the square.",
                encourage=new PreparedTurn("Wave to Omar",["Encourage Omar"],"Juno waved to Omar."),
                claim="Omar lowered his pennant into the crimson dye.",
                assist="Omar left the vat open for Tessa.",withdraw="Omar drew back from the vat.",
                trace="Crimson droplets spotted the drain cover.",
                followup=new PreparedTurn("Count the crimson drops",["Inspect the red spots"],"Juno counted five red drops.")
            };
            return Reply(new { plan=new { resource="dye vat",scarcity=Vat,@return=Drain,first,second,delay=2 } });
        }

        private static Task<JsonElement?> Cutting()
        {
            var first=new
            {
                actor="Lina",evidence=Vent,aim="Lina wants the tent to breathe in the summer heat.",
                encourage=new PreparedTurn("Beckon Lina",["Back Lina"],"Juno beckoned to Lina."),
                claim="Lina cut a circle from the canvas.",
                assist="Lina stood aside to give Tessa the table.",withdraw="Lina set down her shears.",
                trace="A round disc of canvas rested by the edge of the table.",
                followup=new PreparedTurn("Feel the disc",["Touch the round scrap"],"Juno felt the rough grain of the disc.")
            };
            var second=new
            {
                actor="Tessa",evidence=Patch,aim="Tessa wants to close the tear at the corner of the shelter.",
                encourage=new PreparedTurn("Smile at Tessa",["Support Tessa"],"Juno smiled at Tessa."),
                claim="Tessa cut a triangle of canvas on the table.",
                assist="Tessa made space for Lina at the table.",withdraw="Tessa rolled up the canvas.",
                trace="Two narrow canvas wedges lay against the table leg.",
                followup=new PreparedTurn("Compare the wedges",["Examine the pointed scraps"],"Juno saw that one wedge was twice as long.")
            };
            return Reply(new { plan=new { resource="cutting table",scarcity=Table,@return=Scraps,first,second,delay=2 } });
        }

        private static Task<JsonElement?> Reply(object answer) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer,JsonSerializerOptions.Web));
    }
}
