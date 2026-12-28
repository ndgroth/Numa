using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class ContinuationChecks
{
    private static readonly PreparedTurn NoteTime=Turn("Mark the interval","Count the seconds","There were seven beats between flashes.");
    private static readonly PreparedTurn CompareTime=Turn("Compare the interval","Test the count","The gap had shrunk by a beat.");
    private const string ChangedArrival="The seven beats Tavi had counted came back with the glint of the glass.";

    internal static async Task LongAsync(string? localModel=null)
    {
        var length=localModel==null ? 105 : 10;
        var consequence=localModel==null ? 94 : 9;
        var temp=Directory.CreateTempSubdirectory("numa-long-history-");
        try
        {
            string Text(int n)=>n switch
            {
                <=4 => Lines[n-1],
                _ when n==consequence => "Tavi copied the eastern arrival onto the shipping chart.",
                97 => "Tavi saw that the walk to the gallery took six minutes.",
                _ when n==length => Lines[^1],
                _ => $"Tavi looked at the notch beside lamp number {n}."
            };
            var source=new ImportedBook("Lamp.md","long",length,Enumerable.Range(1,length).Select(n=>
                new ImportedChapter(n,$"Watch {n}",[new($"page-{n}",n,n,Text(n))])).ToArray(),[]);
            StudioEvidence Proof(int n)=>new($"page-{n}",Text(n));
            ManuscriptThread Link(int a,int b)=>new($"watch-{a}-{b}","service","The watcher",
                [new(a,$"The watch at {a}",Proof(a)),new(b,$"The record at {b}",Proof(b))]);
            List<ManuscriptThread> threads=[Link(1,3),Link(3,4),Link(4,consequence)];
            var observations=source.Chapters.Select(c=>new LiteraryObservation(c.Number,Proof(c.Number),"event",
                "source",Private,["Tavi"],"Tavi",2)).ToArray();
            var reading=new LiteraryReading(1,source.Sha256,length,length,observations.Sum(o=>o.Evidence.Quote.Length),observations)
            {
                Reviews=threads.Select(t=>new DevelopmentReview(t.Id,"arc","Checked",t.Beats[0].Evidence,
                    t.Beats[1].Evidence,"consequence",Private)).ToArray()
            };
            // Exercise the same cited attribution as a complete import, including
            // a later activity the offline speech/action pattern doesn't know.
            var writer=new LongWriter();
            var cast=await ManuscriptCast.ReadAsync(source,null,writer,Path.Combine(temp.FullName,"cast"));
            var draft=FullBookCompiler.CreateDraft(source,new("The keeper","Author","1911",["Tavi"])
                { Threads=threads },analysis:cast) with { Literary=reading };
            var role=draft.Cast.Single(c=>c.Name=="Tavi").Id;
            draft=draft with { Scenes=draft.Scenes.Select(s=>s.Viewpoint!=role ? s : s with
            {
                Location=s.Chapter>=98?"Tower gallery":"Tower",PlaceId=s.Chapter>=98?"gallery":"torch",Title=$"Tower watch {s.Chapter}",
                Passage=Text(s.Chapter),Evidence=[Proof(s.Chapter)],Present=[],Participants=[],
                World=s.Chapter==97 ? new CitedSceneWorld{Routes=[new(new SpatialRoute("Reach the gallery",6),"source",Proof(97))]} : s.World,
                Choices=s.Chapter==97 ? [new("Reach the gallery","Tavi followed the path.","",null,null,"","")] : s.Choices,
                InterventionAfter=null,InterventionQuote=null,Speech=[],Possessions=[],SituationChanges=null
            }).ToList() };
            var initial=await AlternativeHistories.PrepareAsync(draft,source,writer,temp.FullName,null,default);
            if (localModel!=null)
            {
                using var http=LiteraryAudit.LocalClient();
                var installed=await OllamaStoryEmbeddings.InstalledAsync(http,localModel);
                var local=new LiteraryAudit.LocalAnalysis(http,installed.Name);
                Console.WriteLine($"Local reconstruction only, fixed ten-section story and approved premise, {installed.Name}.");
                var created=await AlternativeHistories.ContinueAsync(initial,source,local,temp.FullName,null,default);
                var folder=Path.Combine(temp.FullName,"local");
                EditionCompiler.Write(folder,"tower","1.0","The keeper","Author",created,source,[role]);
                var checkedBook=await EditionPlaytest.RunAsync(StoryPackage.Load(folder),created,source:source);
                var trial=checkedBook.Histories!;
                Console.WriteLine($"{trial.PlannedSections} planned, {trial.UnresolvedSections} omitted, {trial.Preserved} retained, " +
                    $"{trial.Replaced} replaced, {trial.DistinctEndings} endings. {created.Histories!.InvalidContinuations} invalid extensions.");
                Check.That(trial.Verified==1,"the original alternative must remain playable even after an unsuccessful generation");
                return;
            }
            var interrupted=new LongWriter { StopAt=3 };
            await Check.ThrowsAsync<AiCreditsException>(()=>AlternativeHistories.ContinueAsync(initial,source,interrupted,
                temp.FullName,null,default),"stop at the credit limit without replacing the existing route");
            var prepared=await AlternativeHistories.ContinueAsync(initial,source,writer,temp.FullName,null,default);
            var path=prepared.Histories!.Paths.Single();
            var route=path.Continuation!;
            Check.That(prepared.Histories.Version==3 && route is { Encounters.Count:103,
                Reconstruction:{ Version:1, Chapters.Count:103, ReviewedBatches:18, UnverifiedBatches:0 }} &&
                interrupted.Batches==3 && writer.Batches==16 && writer.ReceivedEarlierDecision &&
                route.Encounters.Count(e=>e.Treatment=="replace")==2 && route.Encounters[0].Chapter==2 &&
                route.Encounters[^1].Chapter==length && route.Encounters[1].Choice?.ConsequenceChapter==94,
                $"complete timeline is checked once per group, preserving already reviewed groups on retry. " +
                $"Version {prepared.Histories.Version}, {route?.Encounters.Count} encounters, " +
                $"{route?.Reconstruction?.ReviewedBatches} reviewed, {route?.Reconstruction?.UnverifiedBatches} bad, " +
                $"{prepared.Histories.InvalidContinuations} failed continuations, {interrupted.Batches}+{writer.Batches} calls, pending={writer.ReceivedEarlierDecision}");
            var cached=await AlternativeHistories.ContinueAsync(initial,source,StudioModelCalls.CacheOnly,temp.FullName,null,default);
            Check.That(cached.Histories!.Paths.Single().Continuation!.Fingerprint==route!.Fingerprint,
                "unchanged reconstructed encounters resume without another provider request");
            var serialized=JsonSerializer.SerializeToUtf8Bytes(prepared,StudioWorkspace.Json);
            var reopened=JsonSerializer.Deserialize<StudioDraft>(serialized,StudioWorkspace.Json)!;
            Check.That(AlternativeHistories.Problems(reopened,source).Count==0,"a saved v3 reconstruction preserves its evidence");
            var tampered=prepared with { Histories=prepared.Histories with
            {
                Paths=[path with { Continuation=route with
                {
                    Encounters=route.Encounters.Select(e=>e.Choice==null ? e :
                        e with { Choice=e.Choice with { ConsequenceChapter=60 } }).ToArray()
                }}]
            }};
            Check.That(AlternativeHistories.Problems(tampered,source).Count>0,"a forged payoff cannot move to another section");
            var stale=prepared with { Scenes=prepared.Scenes.Select(s=>s.Viewpoint==role && s.Chapter==60
                ? s with { Passage="A different night." } : s).ToList() };
            Check.That(AlternativeHistories.Problems(stale,source).Count>0,"a changed source encounter invalidates the plan");
            var weak=await AlternativeHistories.ContinueAsync(initial,source,new LongWriter{RejectAt=94},
                Path.Combine(temp.FullName,"weak"),null,default);
            Check.That(weak.Histories!.Paths.Single().Continuation is { Reconstruction.UnverifiedBatches:1 } partial &&
                partial.Encounters.All(e=>e.Choice==null && e.Chapter!=94) && partial.Encounters[^1].Chapter==92,
                "a refused group loses its pending choice and cannot move the reader through its missing journey");
            var gap=await AlternativeHistories.ContinueAsync(initial,source,new LongWriter{RejectAt=60},
                Path.Combine(temp.FullName,"gap"),null,default);
            Check.That(gap.Histories!.Paths.Single().Continuation is { Reconstruction.UnverifiedBatches:1 } sparse &&
                sparse.Encounters.All(e=>e.Chapter!=60) && sparse.Encounters[^1].Chapter==length &&
                sparse.Encounters.Any(e=>e.Choice?.ConsequenceChapter==94),
                "a rejected independent group cannot erase an approved open choice or block a supported journey");
            var limitedWriter=new LongWriter();
            var limited=await AlternativeHistories.ContinueAsync(initial,source,limitedWriter,
                Path.Combine(temp.FullName,"limited"),null,default,12);
            Check.That(limitedWriter.Batches==2 && limited.Histories!.Paths.Single().Continuation is
                { Encounters.Count:12, Reconstruction: { Chapters.Count:103, SectionLimit:12 } } capped &&
                capped.Encounters.All(e=>e.Choice==null) && AlternativeHistories.Problems(limited,source).Count==0,
                "a server budget limits writing, records the full assessment and excludes unreachable delayed decisions");
            var blocked=await AlternativeHistories.ContinueAsync(initial,source,new LongWriter{RejectAll=true},
                Path.Combine(temp.FullName,"blocked"),null,default,12);
            Check.That(blocked.Histories is { UnusedSections:103,UnusedBatches:2 } &&
                blocked.Histories.Paths.Single().Continuation==null && AlternativeHistories.Problems(blocked,source).Count==0,
                "a rejected reconstruction leaves the reviewed shorter history and does not erase the coverage gap");
            var directory=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"night-watch","1.0","The keeper","Author",prepared,source,[role]);
            var package=StoryPackage.Load(directory);
            var book=package.Book;
            Check.That(book.FormatVersion==BookEdition.LiteraryFormat && book.Scenes.Any(s=>s.LiteraryCues.Count>0) &&
                book.Scenes.Where(s=>s.HistoryScope!=null).All(s=>!s.Passage.Contains(Text(94)) && !s.Passage.Contains(Text(4)) &&
                    s.LiteraryCues.Count==0 && s.LiteraryLinks.Count==0) &&
                !File.ReadAllText(Path.Combine(directory,"book.json")).Contains(Private),"scope contains no prevented prose or private notes");
            var report=await EditionPlaytest.RunAsync(package,prepared,source:source);
            var scope=EditionCompiler.HistoryKey(path);
            var walk=book.Scenes.Single(s=>s.HistoryScope==scope && s.Chapter==97);
            Check.That(walk.Actions.Single(a=>a.To!=null).Minutes==7 &&
                book.Scenes.Where(s=>s.HistoryScope==scope && s.Chapter>=98).All(s=>s.PlaceId=="gallery"),
                "reconstructed travel adds its exact time once and carries the destination through the endings");
            Check.That(report.Histories is { Verified:1,Continued:1,Preserved:101,Replaced:2,PlannedSections:103,
                TestedLinks:1,UnresolvedSections:0,DistinctEndings:5 },"the long import is verified both with and without its decision");
            await LongHistoryComparisonChecks.RunAsync(prepared,source,directory,report);
            var origin=book.Scenes.Single(s=>s.Actions.Any(a=>a.Label==path.Story.Prepare.Label));
            var unrelated=origin.Actions.Single(a=>a.Label==path.Story.Prepare.Label).Add.Single();
            var response=book.Scenes.Single(s=>s.HistoryScope==scope && s.Chapter==94).Actions
                .Single(a=>a.Label==CompareTime.Label);
            response.Requires.Add(unrelated);
            var test=new HistoryPlaytest(prepared);
            var visit=new AgencyPlaytest(package).HistoryVisits(origin,default).First();
            test.Observe(visit,StoryEngine.Available(book,visit));
            Check.That(test.Run(book,default) is { Reached:1,Verified:0,TestedLinks:0 },
                "a payoff tied to unrelated preparation fails when the reader takes the long decision alone");
            Console.WriteLine("Passed 105 sections, 90-section payoff, withdrawal and resume across the original and changed histories.");
        }
        finally { temp.Delete(true); }
    }

    private sealed class LongWriter : IStoryProvider
    {
        public bool Enabled => true;
        public int Batches,StopAt,RejectAt;
        public bool RejectAll;
        public bool ReceivedEarlierDecision;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (prompt.Contains("NUMA_CAST_PASS"))
                return Reply(new { people=new[]{new CastSighting("Tavi",1,
                    data.GetProperty("paragraphs")[0].GetProperty("text").GetString()!,"Keeper","Tavi watches the channel.")} });
            if(prompt.Contains("NUMA_ALTERNATIVE_HISTORY_V1"))
                return Reply(new {story=data.GetProperty("from").GetInt32()==1 ? Story : null});
            if(prompt.Contains("NUMA_ALTERNATIVE_HISTORY_REVIEW_V1"))
                return Reply(new {causal=true,possible=true,localKnowledge=true,distinct=true,compatible=true,language=true});
            Check.That(!data.ToString().Contains(Private) && data.GetRawText().Length<90000 && maxTokens<=4096,
                "the writer and reviewer have a bounded input without private interpretations");
            if (prompt.Contains("NUMA_RECONSTRUCT_CHAPTERS"))
            {
                if (++Batches==StopAt) throw new AiCreditsException("Test limit");
                var steps=new List<object>();
                foreach (var section in data.GetProperty("sections").EnumerateArray())
                {
                    var n=section.GetProperty("chapter").GetInt32();
                    if(n==94) ReceivedEarlierDecision=data.GetProperty("pending").EnumerateArray()
                        .Any(p=>p.GetProperty("chapter").GetInt32()==4);
                    var replace=n is 4 or 94;
                    steps.Add(new
                    {
                        chapter=n,title=replace ? $"A blank at {n}" : null,
                        passage=n==4 ? Rewritten : n==94 ? "The chart showed only the time of the last signal." : null,
                        forward=Turn($"Continue watch {n}",$"Check station {n}",$"The lamp clicked at position {n}."),
                        investigate=n==2 ? Examine : null, decision=n==4 ? NoteTime : null,
                        payoff=n==94 ? new { fromChapter=4, consequence=ChangedArrival,followup=CompareTime } : null,
                        minutes=1
                    });
                }
                return Reply(new {steps});
            }
            if (prompt.Contains("NUMA_RECONSTRUCT_ENDING"))
                return Reply(new {ending=new { carryOn=More,closing="The log lay open at the foot of the stairs.",
                    settle=new CitedEnding("Finish the entry","Tavi signed at the bottom.","The handover","The tower door clicked shut."),
                    recall=Recall }});
            Check.That(prompt.Contains("NUMA_RECONSTRUCTION_CRITIC"),"only independently judged passages can extend a history");
            var reject=data.TryGetProperty("steps",out var group) &&
                group.EnumerateArray().Any(s=>s.GetProperty("chapter").GetInt32()==RejectAt);
            return Reply(new {chronology=true,independent=!reject && !RejectAll,consistent=true,cited=true,safe=true,earned=true});
        }
        private static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(
            JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
