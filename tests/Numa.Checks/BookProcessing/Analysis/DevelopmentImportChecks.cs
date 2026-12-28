using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class DevelopmentImportChecks
{
    private const string Panel="The west panel had space for just one mural.";
    private const string Kite="Petra had first choice to paint her red kite.";
    private const string Swan="Milo wanted to paint his white swan.";
    private const string Paint="The west panel caught the evening light.";
    private const string Niche="The east niche could hold a single mosaic.";
    private const string Sun="Petra had first choice to set a tile sunburst.";
    private const string Moon="Milo hoped to lay a silver moon.";
    private const string Fair="Petra liked to give another artist a turn after a win and try tiles after a loss.";
    private const string Share="Milo made way for others after a success and tried a fresh design after a setback.";
    private const string Tiles="The east niche stood open to the morning sun.";
    private const string Elsewhere="Gia walked home along the riverbank.";
    private const string Private="Private background from the cast study.";

    private static (ImportedBook Source,StudioDraft Draft,string Actor) Create()
    {
        string[] lines=[$"Gia entered the arcade. {Panel} {Kite} {Swan} Both painters watched Gia.",
            $"Gia returned to the arcade. {Paint}",
            $"Gia stepped into the gallery. {Niche} {Sun} {Moon} {Fair} {Share} Both artists watched Gia.",
            $"Gia returned to the gallery. {Tiles}",Elsewhere];
        string[] titles=["Pigment","Evening","Glass","Morning","Home"];
        var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,titles[i],
            [new("leaf-"+(i+1),i+1,i+1,line)])).ToArray();
        var source=new ImportedBook("Artists.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The artists","Writer","",["Gia"]));
        var host=draft.Cast.Single(c=>c.Name=="Gia");
        var cast=draft.Cast.Where(c=>c.Id==host.Id || c.Id==FullBookCompiler.BaselineId).ToList();
        var proof=lines.Select((text,i)=>new StudioEvidence("leaf-"+(i+1),text)).ToArray();
        cast.Add(new("artisan-p","Petra",[],"A painter and mosaicist.",Private,Private,[proof[0]]));
        cast.Add(new("artisan-m","Milo",[],"An artist at the arcade.",Private,Private,[proof[0]]));
        var scenes=draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList();
        foreach (var (i,text) in lines.Index())
        {
            List<string> present=i is 0 or 2 ? ["artisan-p","artisan-m"] : [];
            var place=i switch { <2=>"Arcade",<4=>"Gallery",_=>"Riverbank" };
            scenes.Add(new(10*(i+1),i+1,host.Id,titles[i],place,text,present,[],[proof[i]],[],
                [new("Continue as Gia","The moment passes.","",null,null,"","")])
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
        Check.That(editor is { Writes:2,Reviews:2,Changes:1,Judgements:1 } &&
            prepared.Ambitions is { Version:2,Plans:[{ Chapter:1,LaterChapter:2 },{ Chapter:3,LaterChapter:4 }],
                Development:{ First.ActorId:"artisan-p",Second.ActorId:"artisan-m" } } &&
            AmbitionReview.Problems(prepared,source).Count==0,
            $"two reviewed opportunities support a change for each artist ({editor.Writes} proposals, " +
            $"{editor.Reviews} reviews, {editor.Changes} links, {editor.Judgements} judgements, " +
            $"{prepared.Ambitions?.Plans.Count ?? 0} retained encounters)");
        return (source,prepared,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-development-");
        try
        {
            var folder=temp.FullName;
            var (source,prepared,actor)=await PrepareAsync(folder);
            var initial=Create().Draft;
            // A compact citation can stop in the middle of a visible sentence.
            var focus=initial.Scenes.Single(s=>s.Viewpoint==actor && s.Order==10);
            int cut=focus.Passage.IndexOf(Swan,StringComparison.Ordinal)+11;
            var prefix=focus.Evidence.Single() with { Quote=focus.Passage[..cut] };
            var clipped=focus with { Evidence=[prefix],Participants=focus.Participants.Select(p=>p with
                { Evidence=[prefix] }).ToList() };
            var shortened=initial with { Scenes=initial.Scenes.Select(s=>s==focus?clipped:s).ToList() };
            var restored=await AmbitionReview.PrepareAsync(shortened,source,[actor],new Editor(),
                Path.Combine(folder,"short"),null,default);
            Check.That(restored.Ambitions?.Plans[0].Second.Evidence.Quote==Swan,
                "a citation ending before the second purpose can use the rest of the same visible source sentence");
            var study=prepared.Ambitions!;
            var change=study.Development!;
            var cached=await AmbitionReview.PrepareAsync(initial,source,[actor],StudioModelCalls.CacheOnly,folder,null,default);
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(prepared,StudioModelCalls.Options),
                StudioModelCalls.Options)!;
            Check.That(cached.Ambitions?.Fingerprint==study.Fingerprint && saved.Ambitions?.Development==change &&
                EditionCompiler.Check(saved,source,[actor]).Count==0,
                "offline preparation and a saved draft retain both reviewed changes");

            var path=Path.Combine(folder,"edition");
            EditionCompiler.Write(path,"artists","1.0","The artists","Writer",saved,source,[actor]);
            var package=StoryPackage.Load(path);
            var book=package.Book;
            var json=JsonSerializer.Serialize(book);
            Check.That(book.FormatVersion>BookEdition.AmbitionFormat && !json.Contains(Private) &&
                new[]{change.First,change.Second}.All(c=>!json.Contains(c.AfterSuccess) && !json.Contains(c.AfterSetback)) &&
                study.Plans.SelectMany(p=>new[]{p.First,p.Second}).All(s=>!json.Contains(s.Aim) && json.Contains(s.Trace)),
                "the edition contains all four possible traces and keeps the artists' private interpretations in Studio");
            var reading=package.StartReading($"as-{actor}");
            foreach (var scene in initial.Scenes.Where(s=>s.Viewpoint==actor).OrderBy(s=>s.Order))
            {
                Check.That(book.FindScene(reading.SceneId)!.Passage==scene.Passage,
                    "the source remains intact through both encounters");
                reading=EditionPlaytest.Restore(StoryEngine.Apply(book,reading,
                    StoryEngine.Available(book,reading).Single(ReadingControls.Continue).Id));
            }
            Check.That(book.FindScene(reading.SceneId)!.Ending,"readers may skip both decisions and still finish");

            var unlinked=AmbitionReview.Bind(source,study.Plans);
            var changed=study with { Development=change with { First=change.First with { AfterSetback="An edited reason." } } };
            var swapped=AmbitionReview.Bind(source,study.Plans,new(change.Second,change.First));
            var wrongSite=AmbitionReview.Bind(source,study.Plans,change with
                { First=change.First with { Evidence=study.Plans[0].First.Evidence } });
            var reversed=AmbitionReview.Bind(source,study.Plans.Reverse().ToArray(),change);
            var exposed=AmbitionReview.Bind(source,study.Plans,change with
                { First=change.First with { AfterSuccess=study.Plans[1].First.Assist } });
            Check.That(new[]{unlinked,changed,swapped,wrongSite,reversed,exposed}.All(invalid=>
                AmbitionReview.Problems(saved with { Ambitions=invalid },source).Count>0),
                "approval binds the actors, chronology, citations and private explanations across both encounters");
            var stale=source with { Chapters=source.Chapters.Select(c=>c.Number==3 ? c with
                { Paragraphs=[c.Paragraphs.Single() with { Text="Gia found no artists in the gallery." }] } : c).ToArray() };
            Check.That(AmbitionReview.Problems(saved,stale).Count>0,"later evidence must survive even with an unchanged hash");

            foreach (var mode in new[]{"decline","invented","veto","misquoted","unsupported","empty","aimOnly","missingResponse"})
            {
                var editor=new Editor(mode);
                var location=Path.Combine(folder,mode);
                var result=await AmbitionReview.PrepareAsync(initial,source,[actor],editor,location,null,default);
                var retry=await AmbitionReview.PrepareAsync(initial,source,[actor],editor,location,null,default);
                Check.That(editor is { Writes:2,Reviews:2,Changes:1 } &&
                    editor.Judgements==(mode is "decline" or "invented" ? 0 : 1) &&
                    result.Ambitions is { Version:1,Development:null,Plans:[{ Chapter:1 }] } &&
                    retry.Ambitions?.Fingerprint==result.Ambitions.Fingerprint &&
                    AmbitionReview.Problems(result,source).Count==0 &&
                    EditionCompiler.Rehearse(result,source,[actor]).Book.FormatVersion==BookEdition.AmbitionFormat,
                    $"a rejected link preserves the first encounter and its earlier format ({mode})");
            }
            Console.WriteLine("Passed character development import, independent review, fallback, private evidence and offline replay.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class Editor(string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        public int Writes,Reviews,Changes,Judgements;

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            var json=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(maxTokens is >0 and <=4096 && !json.Contains(Private) && !json.Contains(Elsewhere) &&
                !json.Contains("artisan-p") && !json.Contains("artisan-m"),
                "the reviewer sees bounded local evidence without cast notes, actor keys or unrelated chapters");
            if (prompt.StartsWith("NUMA_CHARACTER_DEVELOPMENT_REVIEW",StringComparison.Ordinal))
            {
                Judgements++;
                if (mode=="empty") return Task.FromResult<JsonElement?>(null);
                return Reply(new
                {
                    first="Petra",second="Milo",firstEarlier="paint her red kite",secondEarlier="paint his white swan",
                    firstSuccess=mode=="aimOnly"?"first choice to set a tile sunburst":"give another artist a turn after a win",
                    firstSetback="try tiles after a loss",secondSuccess="made way for others after a success",
                    secondSetback=mode=="missingResponse"?"":"tried a fresh design after a setback",
                    firstLater=mode=="misquoted"?"repair a window":"try tiles after a loss",
                    secondLater="a fresh design after a setback",distinct=true,success=true,setback=mode!="unsupported",
                    independent=true,compatible=true,approved=mode!="veto"
                });
            }
            if (prompt.StartsWith("NUMA_CHARACTER_DEVELOPMENT",StringComparison.Ordinal))
            {
                Changes++;
                Check.That(json.Contains(Kite) && json.Contains(Swan) && json.Contains(Fair) && json.Contains(Share),
                    "the writer receives both participants' earlier aims and later motives");
                if (mode=="decline") return Reply(new { development=(object?)null });
                var first=new
                {
                    actor="Petra",evidence=mode=="invented"?"Petra put away her tools.":Fair,
                    afterSuccess="Petra could make room for a different artist after completing her mural.",
                    afterSetback="Petra could try to leave her mark in glass instead of paint."
                };
                var second=new
                {
                    actor="Milo",evidence=Share,
                    afterSuccess="Milo could let Petra show her work after exhibiting the swan.",
                    afterSetback="Milo could switch to a lunar motif after missing the wall."
                };
                return Reply(new { development=new { first,second } });
            }
            var panel=json.Contains(Panel);
            Check.That(panel!=json.Contains(Niche),"each opportunity is reviewed on its own evidence");
            if (prompt.StartsWith("NUMA_PRACTICAL_AMBITION_REVIEW",StringComparison.Ordinal))
            {
                Reviews++;
                return Reply(new
                {
                    first="Petra",second="Milo",resource=panel?"west panel":"east niche",
                    firstPurpose=panel?"paint her red kite":"set a tile sunburst",
                    secondPurpose=panel?"paint his white swan":"lay a silver moon",
                    opportunity=panel?"just one mural":"a single mosaic",
                    continuity=panel?"caught the evening light":"open to the morning sun",
                    scarce=true,priority=true,independent=true,credible=true,observable=true,
                    distinct=true,@private=true,compatible=true,approved=true
                });
            }
            Writes++;
            Check.That(prompt.StartsWith("NUMA_PRACTICAL_AMBITION",StringComparison.Ordinal),"unexpected request");
            return panel ? Mural() : Mosaic();
        }

        private static Task<JsonElement?> Mural()
        {
            var first=new
            {
                actor="Petra",evidence=Kite,aim="Petra wants a bright kite over the arcade.",
                encourage=new PreparedTurn("Nod to Petra",["Signal Petra"],"Gia nodded to Petra."),
                claim="Petra painted a scarlet kite on the panel.",
                assist="Petra stood aside to give Milo the wall.",
                withdraw="Petra lowered her brush.",
                trace="A red kite with a looping tail flew across the panel.",
                followup=new PreparedTurn("Follow the kite tail",["Trace the red loop"],"Gia followed the loop up to the spar.")
            };
            var second=new
            {
                actor="Milo",evidence=Swan,aim="Milo wants the wall to show a bird in flight.",
                encourage=new PreparedTurn("Wave to Milo",["Encourage Milo"],"Gia waved to Milo."),
                claim="Milo painted a white swan on the plaster.",
                assist="Milo cleared the way for Petra to paint.",
                withdraw="Milo stepped back from the wall.",
                trace="A white swan spread its wings across the panel.",
                followup=new PreparedTurn("Count the feathers",["Study the swan"],"Gia counted seven long white feathers.")
            };
            return Reply(new { plan=new { resource="west panel",scarcity=Panel,@return=Paint,first,second,delay=2 } });
        }

        private static Task<JsonElement?> Mosaic()
        {
            var first=new
            {
                actor="Petra",evidence=Sun,aim="Petra wants a blazing sun in the gallery.",
                encourage=new PreparedTurn("Smile at Petra",["Back Petra"],"Gia smiled at Petra."),
                claim="Petra set a sunburst of yellow tiles in the niche.",
                assist="Petra made room for Milo at the niche.",
                withdraw="Petra turned away from the tiles.",
                trace="A yellow sunburst filled the niche.",
                followup=new PreparedTurn("Count the sunbeams",["Examine the rays"],"Gia counted twelve rays of gold.")
            };
            var second=new
            {
                actor="Milo",evidence=Moon,aim="Milo wants the alcove to hold a moonlit sky.",
                encourage=new PreparedTurn("Beckon to Milo",["Greet Milo"],"Gia beckoned to Milo."),
                claim="Milo laid a moon of silver glass in the niche.",
                assist="Milo left the alcove clear for Petra.",
                withdraw="Milo folded his arms.",
                trace="A silver moon shone from the niche.",
                followup=new PreparedTurn("Inspect the moon",["Study the crescent"],"Gia noticed a notch in the silver arc.")
            };
            return Reply(new { plan=new { resource="east niche",scarcity=Niche,@return=Tiles,first,second,delay=2 } });
        }

        private static Task<JsonElement?> Reply(object answer) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer,JsonSerializerOptions.Web));
    }
}
