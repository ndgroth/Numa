using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class AmbitionImportChecks
{
    private const string Scarcity="The press had room for one more job.";
    private const string Map="Mara stood first, ready to print the ferry map.";
    private const string Notices="Orin hoped to print the harvest notices before sunset.";
    private const string Return="The press stood silent under a bare bulb.";
    private const string Private="PRIVATE editorial background";
    private const string FirstAim="Mara wants to protect her place as the ferry printer.";
    private const string SecondAim="Orin wants the farmers to hear about the harvest fair in time.";
    private const string Elsewhere="Liv heard the cart rattle across the courtyard.";
    private const string FirstTrace="The ferry map hung drying beside the press.";
    private const string SecondTrace="A harvest notice lay face up on the press.";

    private static (ImportedBook Source,StudioDraft Draft,string Actor) Create()
    {
        string[] lines=["Liv watched the press. "+Scarcity+" "+Map+" "+Notices+" Both printers watched Liv.",
            "Liv returned to the press at dusk. "+Return,Elsewhere];
        string[] titles=["The last job","Drying time","The cart"];
        var chapters=lines.Select((line,i)=>new ImportedChapter(i+1,titles[i],
            [new("folio-"+i,i+1,i+1,line)])).ToArray();
        var source=new ImportedBook("Print shop.md",ManuscriptCast.Hash(chapters),chapters.Length,chapters,[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The last job","Writer","1912",["Liv"]));
        var host=draft.Cast.Single(c=>c.Name=="Liv");
        var cast=draft.Cast.Where(c=>c.Id==host.Id || c.Id==FullBookCompiler.BaselineId).ToList();
        var proof=lines.Select((text,i)=>new StudioEvidence("folio-"+i,text)).ToArray();
        cast.Add(new("printer-h","Mara",[],"A printer by the quay.",Private,Private,[proof[0]]));
        cast.Add(new("printer-w","Orin",[],"A printer from the valley.",Private,Private,[proof[0]]));
        var scenes=draft.Scenes.Where(s=>s.Viewpoint==FullBookCompiler.BaselineId).ToList();
        foreach (var (i,text) in lines.Index())
        {
            List<string> present=i==0 ? ["printer-h","printer-w"] : [];
            scenes.Add(new(10*(i+1),i+1,host.Id,titles[i],i==2?"Courtyard":"Print shop",text,present,[],[proof[i]],[],
                [new("Continue as Liv","The moment passes.","",null,null,"","")])
            {
                SourceContext=text,PlaceId=i==2?"outer-yard":"press-room",
                Participants=present.Select(p=>new SceneParticipant(p,true,null,[proof[i]])
                    { CanConverse=true,HearsSpeech=true }).ToList()
            });
        }
        var windows=StudioSource.Windows(source).Count();
        var reading=new LiteraryReading(1,source.Sha256,windows,windows,lines.Sum(s=>s.Length),
            [new(1,proof[0],"motive","source",Private,["Mara","Orin"],"Mara",3)]) { EmptyWindows=windows-1 };
        return (source,draft with { Scenes=scenes,Cast=cast,Literary=reading },host.Id);
    }

    internal static async Task<(ImportedBook Source,StudioDraft Draft,string Actor)> PrepareAsync(string folder)
    {
        var (source,draft,actor)=Create();
        var editor=new Editor();
        var prepared=await AmbitionReview.PrepareAsync(draft,source,[actor],editor,folder,null,default);
        Check.That(editor.Writes==1 && editor.Reviews==1 &&
            prepared.Ambitions is { Version:1,Plans:[{ Viewpoint:var role,Chapter:1,Order:10,
                LaterChapter:2,LaterOrder:20,Delay:3,First.ActorId:"printer-h",Second.ActorId:"printer-w" }] } &&
            role==actor && AmbitionReview.Problems(prepared,source).Count==0,
            $"a source-backed conflict and its later trace survive approval and rehearsal ({editor.Writes} proposals, {editor.Reviews} reviews)");
        return (source,prepared,actor);
    }

    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-ambitions-");
        try
        {
            var folder=temp.FullName;
            var (source,prepared,actor)=await PrepareAsync(folder);
            var baseline=Create().Draft;
            var approved=prepared.Ambitions!;
            var cached=await AmbitionReview.PrepareAsync(baseline,source,[actor],StudioModelCalls.CacheOnly,folder,null,default);
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(prepared,StudioModelCalls.Options),
                StudioModelCalls.Options)!;
            Check.That(cached.Ambitions?.Fingerprint==approved.Fingerprint &&
                AmbitionReview.Problems(saved,source).Count==0 && EditionCompiler.Check(saved,source,[actor]).Count==0,
                "both approvals survive an offline resume and round trip of the editorial draft");
            var idle=new Editor();
            Check.That(await AmbitionReview.PrepareAsync(saved,source,[actor],idle,folder,null,default)==saved &&
                idle.Writes+idle.Reviews==0,"resuming the approved study needs no new requests");

            var directory=Path.Combine(folder,"edition");
            EditionCompiler.Write(directory,"the-press","1.0","The last job","Writer",saved,source,[actor]);
            var package=StoryPackage.Load(directory);
            var book=package.Book;
            var json=JsonSerializer.Serialize(book);
            Check.That(book.FormatVersion==BookEdition.AmbitionFormat &&
                !json.Contains(Private) && !json.Contains(FirstAim) && !json.Contains(SecondAim) &&
                json.Contains(FirstTrace) && json.Contains(SecondTrace),
                "playable traces survive publication while the private aims and cast notes stay in Studio");
            var reading=package.StartReading($"as-{actor}");
            var scene=book.FindScene(reading.SceneId)!;
            Check.That(scene.PlaceId=="press-room" && scene.People.Count(p=>p.ObservesActions)==2,
                "both printing rivals can actually see a reader's signal");
            foreach (var original in baseline.Scenes.Where(s=>s.Viewpoint==actor).OrderBy(s=>s.Order))
            {
                var current=book.FindScene(reading.SceneId)!;
                Check.That(current.Passage==original.Passage && current.Chapter==original.Chapter,
                    "the competition leaves each source passage readable");
                reading=EditionPlaytest.Restore(StoryEngine.Apply(book,reading,
                    StoryEngine.Available(book,reading).Single(ReadingControls.Continue).Id));
            }
            Check.That(book.FindScene(reading.SceneId)!.Ending,"the reader can finish without backing either rival");

            var unreviewed=JsonSerializer.SerializeToElement(baseline,StudioModelCalls.Options);
            var legacy=unreviewed.Deserialize<StudioDraft>(StudioModelCalls.Options)!;
            Check.That(!unreviewed.TryGetProperty("ambitions",out _) && legacy.Ambitions==null &&
                AmbitionReview.Problems(legacy,source).Count==0 &&
                EditionCompiler.Rehearse(legacy,source,[actor]).Book.FormatVersion<book.FormatVersion,
                "drafts without ambitions retain their original format and remain playable");

            var plan=approved.Plans.Single();
            var altered=prepared with { Ambitions=approved with { Plans=[plan with { Delay=4 }] } };
            var renamed=prepared with { Ambitions=approved with { Plans=[plan with
                { First=plan.First with { ActorId=plan.Second.ActorId } }] } };
            ImportedBook Changed(int chapter) => source with { Chapters=source.Chapters.Select(c=>c.Number==chapter ? c with
                { Paragraphs=[c.Paragraphs.Single() with { Text="Liv found the shop deserted." }] } : c).ToArray() };
            Check.That(AmbitionReview.Problems(altered,source).Count!=0 &&
                AmbitionReview.Problems(renamed,source).Count!=0 &&
                AmbitionReview.Problems(prepared,Changed(1)).Count!=0 &&
                AmbitionReview.Problems(prepared,Changed(2)).Count!=0 &&
                AmbitionReview.Problems(prepared,source with { Sha256="different" }).Count!=0,
                "approval binds actor, timing and both original citations, including a changed passage with the old hash");
            await RefusalsAsync(baseline,source,actor,folder);
            Console.WriteLine("Passed practical ambitions, source integrity, private aims, review fallback, capacity and offline replay.");
        }
        finally { temp.Delete(true); }
    }

    private static async Task RefusalsAsync(StudioDraft baseline,ImportedBook source,string actor,string folder)
    {
        foreach (var mode in new[]{"decline","wrong-actor","delay","invented","private","copied","malformed",
            "conflict","veto","dependent","counterfeit","identity","absent"})
        {
            var editor=new Editor(mode);
            var directory=Path.Combine(folder,mode);
            var result=await AmbitionReview.PrepareAsync(baseline,source,[actor],editor,directory,null,default);
            var calls=editor.Writes+editor.Reviews;
            var again=await AmbitionReview.PrepareAsync(baseline,source,[actor],editor,directory,null,default);
            Check.That(result.Ambitions is not { Plans.Count:>0 } && again.Ambitions is not { Plans.Count:>0 } &&
                editor.Writes==1 && calls==editor.Writes+editor.Reviews &&
                editor.Reviews==(mode is "veto" or "dependent" or "counterfeit" or "identity" or "absent"?1:0),
                "declined or unsafe work is withheld without repeated requests ("+mode+")");
        }

        StudioDraft Replace(int chapter,Func<AdaptedScene,AdaptedScene> edit) => baseline with
        {
            Scenes=baseline.Scenes.Select(s=>s.Viewpoint==actor && s.Chapter==chapter?edit(s):s).ToList()
        };
        var full=baseline with { EventRules=Enumerable.Range(0,BookEdition.EventRuleLimit-5)
            .Select(i=>new StoryEventRule("existing-"+i,null,"printer-h","site","Earlier work.")).ToList() };
        foreach (var limited in new[]{full,Replace(1,s=>s with { Present=[],Participants=[] }),
            Replace(2,s=>s with { PlaceId="other-site",Location="Other workshop" }),
            baseline with { IncludesCompleteSource=false },baseline with { Literary=null }})
        {
            var editor=new Editor();
            var result=await AmbitionReview.PrepareAsync(limited,source,[actor],editor,Path.Combine(folder,"limited"),null,default);
            Check.That(result.Ambitions is not { Plans.Count:>0 } && editor.Writes+editor.Reviews==0,
                "insufficient rule capacity, local evidence or source coverage consumes no model budget");
        }

        using var stop=new CancellationTokenSource();
        var cancel=new Editor(stop:stop);
        await Check.ThrowsAsync<OperationCanceledException>(()=>AmbitionReview.PrepareAsync(baseline,source,[actor],
            cancel,Path.Combine(folder,"cancel"),null,stop.Token),"cancel between proposal and review");
        Check.That(cancel.Writes==1 && cancel.Reviews==0,"a cancelled proposal never reaches the critic");
    }

    private sealed class Editor(string mode="",CancellationTokenSource? stop=null) : IStoryProvider
    {
        public bool Enabled=>true;
        public int Writes,Reviews;

        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            token.ThrowIfCancellationRequested();
            var json=JsonSerializer.Serialize(input,JsonSerializerOptions.Web);
            Check.That(maxTokens is >0 and <=4096 && !json.Contains(Private) && !json.Contains("printer-h") &&
                !json.Contains("printer-w") && !json.Contains(Elsewhere),
                "only bounded local source and proposal evidence reach the writer and critic");
            if (prompt.StartsWith("NUMA_PRACTICAL_AMBITION_REVIEW",StringComparison.Ordinal))
            {
                Reviews++;
                if (mode=="absent") return Task.FromResult<JsonElement?>(null);
                return Reply(new
                {
                    first="Mara",second=mode=="identity"?"Mara":"Orin",resource="press",
                    firstPurpose=mode=="counterfeit"?"an invented reason":"ready to print the ferry map",
                    secondPurpose="print the harvest notices",opportunity="one more job",continuity="silent under a bare bulb",
                    scarce=true,priority=true,independent=mode!="dependent",credible=true,observable=true,
                    distinct=true,@private=true,compatible=true,approved=mode!="veto"
                });
            }

            Writes++;
            Check.That(prompt.StartsWith("NUMA_PRACTICAL_AMBITION",StringComparison.Ordinal) &&
                json.Contains("Mara") && json.Contains("Orin") && json.Contains(Scarcity) && json.Contains(Return),
                "the writer receives both print shop encounters");
            stop?.Cancel();
            token.ThrowIfCancellationRequested();
            if (mode=="decline") return Reply(new { plan=(object?)null });
            if (mode=="malformed") return Reply(new { plan=new { wrong=true } });
            var first=new
            {
                actor="Mara",evidence=Map,aim=FirstAim,
                encourage=new PreparedTurn("Signal Mara to begin",["Nod to Mara"],"Liv raised a thumb toward Mara."),
                claim="Mara lowered the platen over the ferry map.",
                assist="Mara stepped aside to make room for Orin at the press.",
                withdraw="Mara let her hands fall and left the lever alone.",
                trace=mode switch { "private"=>FirstAim,"copied"=>Return,_=>FirstTrace },
                followup=new PreparedTurn("Check the ferry route",["Read the ferry map"],
                    "Liv traced the thin dotted line between the two quays.")
            };
            var second=new
            {
                actor=mode=="wrong-actor"?"Mara":"Orin",evidence=Notices,aim=SecondAim,
                encourage=new PreparedTurn("Encourage Orin",["Wave to Orin"],"Liv gave Orin a quick nod."),
                claim="Orin pulled the press handle down over the harvest notices.",
                assist="Orin cleared a space for Mara beside the handle.",
                withdraw="Orin took a step back from the press.",
                trace=SecondTrace,
                followup=new PreparedTurn(mode=="conflict"?"Continue as Liv":"Check the fair date",
                    ["Read the harvest notice"],"Liv read the date beneath the sheaf of wheat.")
            };
            return Reply(new { plan=new { resource="press",scarcity=mode=="invented"?"The press had broken.":Scarcity,
                @return=Return,first,second,delay=mode=="delay"?0:3 } });
        }

        private static Task<JsonElement?> Reply(object answer) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(answer,JsonSerializerOptions.Web));
    }
}
