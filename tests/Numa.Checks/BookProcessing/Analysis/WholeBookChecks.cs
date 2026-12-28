using Numa.BookStudio;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class WholeBookChecks
{
    internal static async Task RunAsync()
    {
        await NarrativeConnectionChecks.RunAsync();
        static CastSighting Sighting(string quote)=>new("pilgrim",1,quote,"Traveler","A passing traveler.");
        Check.That(ManuscriptCast.PossessionOnly(Sighting("the pilgrim’s wool cloak")) &&
            ManuscriptCast.PossessionOnly(Sighting("our pilgrim's map")) &&
            !ManuscriptCast.PossessionOnly(Sighting("The pilgrim claimed the map.")) &&
            !ManuscriptCast.PossessionOnly(Sighting("The pilgrim’s guide asked the pilgrim a question.")),
            "A bare possessive does not make an absent owner an active viewpoint.");
        var temp = Directory.CreateTempSubdirectory("numa-whole-");
        try
        {
            var lines = new[] { "Kez drew a circle on the lid.", "Kez promised to leave the last box sealed.",
                "Pia said nobody had moved it.", "Kez found the circle on the underside." };
            var source = new ImportedBook("Box.md","source-test",4,lines.Select((line,i) =>
                new ImportedChapter(i+1,"The box",[new($"id-{i}",i,i,line)])).ToArray(),[]);
            var reading = new LiteraryReading(1,source.Sha256,4,4,lines.Sum(l => l.Length),
                source.Chapters.Select(c => new LiteraryObservation(c.Number,new(c.Paragraphs[0].Id,c.Paragraphs[0].Text),
                    "event","source","The sealed box.",[],null,1)).ToArray());
            Task<LiteraryReading> Read(IStoryProvider provider,string cache) =>
                WholeBookAnalysis.AssessAsync(source,reading,provider,cache,null,default);
            var judge = new Editor();
            var examined = await Read(judge,temp.FullName);
            var book = examined.WholeBook!;
            Check.That(judge.Calls == 5 && book is { Proposals:4,Rejected:2,Unverified:0,Findings.Count:4 } &&
                book.Findings[0] is { Category:"motif",Decision:"supported",Revised:true,Challenge.ParagraphId:"id-2" } &&
                book.Findings[1].Decision == "ambiguous" && book.Findings[2].Decision == "withheld" &&
                book.Findings[3].Decision == "ambiguous" && WholeBookAnalysis.Valid(book,source) &&
                LiteraryAnalysis.Problems(examined,source).Count == 0,
                $"Independent review and correction should preserve uncertainty. Calls {judge.Calls}, " +
                $"proposed {book.Proposals}, rejected {book.Rejected}, incomplete {book.Unverified}, " +
                $"results {string.Join(',',book.Findings.Select(f => f.Decision))}.");
            Check.That(examined.Observations.Select(o => o.Importance).SequenceEqual([3,1,1,3]) &&
                examined.Observations.All(o => !o.Summary.Contains("private")) &&
                examined.Reviews.Count == 0,"Only supported source passages gain retrieval priority.");
            Check.That(LiteraryAnalysis.Problems(examined with {Observations=[examined.Observations[0] with
                {Basis="inference"},..examined.Observations.Skip(1)]},source).Count!=0,
                "Changing the status of an observation invalidates a saved chapter map even at the same count.");
            var key = new WholeBookBenchmark.Key(1,source.Sha256,[
                new("motif","id-0","id-3",true),new("conflict","id-1","id-2",true),
                new("reliability","id-2","id-3",false),new("theme","id-0","id-2",false)]);
            var score = WholeBookBenchmark.Score(source,book,key);
            Check.That(score is { Direct:1, Ambiguous:1, Expected:2, Controls:2, FalseLinks:0,
                ContestedControls:0, Unlabelled:1 },"Blind scoring separates exact matches, ambiguity and negative controls.");
            Check.Throws<InvalidDataException>(() => WholeBookBenchmark.Score(source,book,key with { SourceHash="wrong" }),
                "A key cannot migrate to a new manuscript.");
            Check.Throws<InvalidDataException>(() => WholeBookBenchmark.Score(source,book,
                key with { Expectations=[..key.Expectations,key.Expectations[0]] }),"A duplicate cannot inflate agreement.");
            var restored = await Read(StudioModelCalls.CacheOnly,temp.FullName);
            Check.That(JsonSerializer.Serialize(examined) == JsonSerializer.Serialize(restored),
                "A complete whole-book analysis can reopen from validated private checkpoints.");
            var limited = new Editor { Omit=true };
            var resumed = await Read(limited,temp.CreateSubdirectory("missing").FullName);
            Check.That(limited.Calls == 4 && resumed.WholeBook is { Findings.Count:4,Rejected:2 } &&
                resumed.WholeBook.Findings[0].Decision == "withheld",
                "Only omitted verdicts receive another check. Explicit refusals stand.");
            var lengthy = new Editor { Long=true };
            var compact = await Read(lengthy,temp.CreateSubdirectory("compact").FullName);
            Check.That(lengthy.Calls == 4 && compact.WholeBook is { Rejected:1,Proposals:1,Findings:[{ Category:"theme" }] },
                "A malformed batch triggers one compact reread from the original passages and an independent judgment.");
            Check.That(!WholeBookAnalysis.Valid(book with { SourceHash="another" },source) &&
                !WholeBookAnalysis.Valid(book with { Evidence=book.Evidence.Reverse().ToArray() },source) &&
                !WholeBookAnalysis.Valid(book with { Findings=[book.Findings[0] with { Earlier=new("id-0","Invented") }] },source)
                && !WholeBookAnalysis.Valid(book with { Findings=[book.Findings[0] with { Challenge=book.Evidence[0] }] },source),
                "A different edition, reordered passages and false citations cannot authorize a whole-book interpretation.");
            var broken = new Editor { Fail=true };
            var folder = temp.CreateSubdirectory("partial").FullName;
            var partial = await Read(broken,folder);
            Check.That(broken.Calls == 3 && partial.WholeBook is { Unverified:1,Findings.Count:0 } &&
                partial.Observations.All(o => o.Importance == 1) &&
                (await Read(StudioModelCalls.CacheOnly,folder)).WholeBook!.Unverified == 1,
                "A malformed judgment is explicitly unverified, reusable and has no editorial effect.");
            await Check.ThrowsAsync<OperationCanceledException>(() => WholeBookAnalysis.AssessAsync(source,reading,
                judge,temp.FullName,null,new(true)),"Cancellation precedes cached or paid work.");
            var many = Enumerable.Range(1,100).Select(i => new ImportedChapter(i,"Watch",[new($"n{i}",i,i,$"Day {i}.")])).ToArray();
            var large = source with { Chapters=many };
            var review = await WholeBookAnalysis.AssessAsync(large,new LiteraryReading(1,large.Sha256,100,100,
                many.Sum(c => c.Paragraphs[0].Text.Length),[]),new Editor { Empty=true },temp.FullName,null,default);
            Check.That(review.WholeBook is { EvidenceCount:100,RepresentedChapters:100,Proposals:0,
                Hierarchy:{Panels:4,Chapters.Count:100} map } sampled &&
                sampled.Evidence.First().ParagraphId == "n1" && sampled.Evidence.Last().ParagraphId == "n100" &&
                map.Sequences.First().ParagraphIds.Count==36 && map.Sequences.All(p=>p.ParagraphIds.Count<=36) &&
                map.Chapters.All(c=>c is {Sampled:true,Supported:0,Ambiguous:0,Observations:0}) &&
                WholeBookAnalysis.Valid(sampled,large) && !WholeBookAnalysis.Valid(sampled with
                    {Hierarchy=map with {Depth="advanced"}},large),
                "The global sample stays bounded. Gap reviews cover every chapter without claiming comprehension.");
            var bigger=large with {Chapters=Enumerable.Range(1,370).Select(i=>new ImportedChapter(i,"Watch",
                [new($"m{i}",i,i,$"Day {i}.")])).ToArray()};
            var blank=new LiteraryReading(1,bigger.Sha256,370,370,
                bigger.Chapters.Sum(c=>c.Paragraphs[0].Text.Length),[]);
            var capped=await WholeBookAnalysis.AssessAsync(bigger,blank,new Editor {Empty=true},temp.FullName,null,default);
            var deep=await WholeBookAnalysis.AssessAsync(bigger,blank,new Editor {Empty=true},temp.FullName,null,default,"comprehensive");
            Check.That(capped.WholeBook is {Hierarchy:{Panels:4,Chapters.Count:370},RepresentedChapters:126} &&
                deep.WholeBook is {Hierarchy.Panels:13,RepresentedChapters:370} full && WholeBookAnalysis.Valid(full,bigger),
                "A longer manuscript keeps every chapter on file and scales model review independently.");
            RetrieveRelated();
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed independent whole-book readings, counterevidence, source safety, resume and coverage limits.");
    }

    private static void RetrieveRelated()
    {
        string[] lines=["Linn hid the vellum.", "She checked the lock.", "Goats bleated.",
            "The warden denied seeing anything.", "Oro finally unrolled the map."];
        var source=new ImportedBook("vault","vault",4,[new(1,"A",[new("a",1,1,lines[0]),new("b",1,1,lines[1])]),
            new(2,"B",[new("c",2,2,lines[2])]),new(3,"C",[new("d",3,3,lines[3])]),
            new(80,"D",[new("e",4,4,lines[4])])],[]);
        var reading=new LiteraryReading(1,"vault",4,4,lines.Sum(l=>l.Length),[
            new(1,new("a",lines[0]),"clue","source","Hidden chart",["Linn"],"Linn",2),
            new(3,new("d",lines[3]),"belief","source","Report about the chart",[],null,2),
            new(80,new("e",lines[4]),"revelation","source","An old chart",["Oro"],"Oro",3)]);
        var index=new ManuscriptIndex(source,reading,default,[new("x","Linn",["Oro"],"","","",[])]);
        var matches=index.Related(new("e",lines[4]));
        Check.That(matches.Any(e=>e.ParagraphId=="a") && matches.Any(e=>e.ParagraphId=="d") &&
            matches.Any(e=>e.ParagraphId=="b") && matches.All(e=>lines.Contains(e.Quote) && e.ParagraphId!="c") &&
            index.Related(new("a","invented")).Count==0 && reading.Observations.Count==3,
            "Names, a possible continuation and semantic cues retrieve source text only. They grant no observations.");
    }

    private sealed class Editor : IStoryProvider
    {
        public bool Enabled => true;
        public bool Fail { get; init; }
        public bool Empty { get; init; }
        public bool Omit { get; init; }
        public bool Long { get; init; }
        public int Calls { get; private set; }
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,
            CancellationToken cancellationToken=default)
        {
            Calls++;
            var data = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.StartsWith("NUMA_TEXTUAL_EVIDENCE"))
            {
                Calls--;
                var claims = data.GetProperty("claims").Deserialize<EditorialEvidenceChecks.Claim[]>(StudioModelCalls.Options)!;
                var checks = claims.Select(c => new { c.Id,check=new EditorialEvidence(c.Earlier,c.Later,"The mark has different uses.",
                    true,true,true,true,true,true,true,"Both passages support this reading.") });
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { checks },JsonSerializerOptions.Web));
            }
            object Proposal(string category,int earlier,int later) =>
                new { category,earlier,later,interpretation="A private claim.",alternative="Another reading." };
            object Verdict(int id,string decision,int challenge=0) =>
                new { id,decision,challenge,reason="A check against the passage." };
            object response;
            if (Long)
            {
                if (Calls == 1) response = new { findings=new[] { new { category="motif",earlier=1,later=4,
                    interpretation=new string('x',380),alternative="A different lid." } } };
                else if (Calls == 2) response = new { findings=Array.Empty<object>() };
                else if (Calls == 3)
                {
                    Check.That(data.GetProperty("categories").GetArrayLength()==4 && !data.ToString().Contains("xxxx"),
                        "A deliberately empty perspective stays empty and invalid text is discarded.");
                    response = new { findings=new[] { Proposal("theme",1,4) } };
                }
                else response = new { verdicts=new[] { Verdict(1,"supported") } };
            }
            else if (instruction.StartsWith("NUMA_WHOLE_BOOK"))
            {
                Check.That(!data.ToString().Contains("private"),"A second editor does not receive the first reading.");
                response = new { findings=Empty ? Array.Empty<object>() : data.GetProperty("categories")[0].GetString() == "theme"
                    ? new[] { Proposal("motif",1,4),Proposal("intent",2,4),Proposal("theme",3,1),Proposal("conflict",1,2) }
                    : new[] { Proposal("reliability",3,4),Proposal("conflict",2,3) } };
            }
            else if (instruction.StartsWith("NUMA_WHOLE_REVISION"))
            {
                Check.That(data.GetProperty("changes").GetArrayLength()==1,"Withheld claims are never submitted for approval again.");
                response = new { revisions=new[] { new { id=1,interpretation="The circle changes meaning.",alternative="A different lid." } } };
            }
            else if (Fail) return Task.FromResult<JsonElement?>(null);
            else if (Omit)
            {
                var ids = data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToArray();
                if (Calls == 3) response = new { verdicts=new[] { Verdict(1,"withheld") } };
                else
                {
                    Check.That(Calls == 4 && ids.SequenceEqual([2,3,4]),"A refused finding was not resubmitted.");
                    response = new { verdicts=ids.Select(i => Verdict(i,"ambiguous")).ToArray() };
                }
            }
            else response = new { verdicts=data.GetProperty("revised").GetBoolean()
                ? new[] { Verdict(1,"supported",3) } : new[] { Verdict(1,"revise",3),Verdict(2,"supported"),
                    Verdict(3,"withheld"),Verdict(4,"ambiguous") } };
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(response,JsonSerializerOptions.Web));
        }
    }
}
