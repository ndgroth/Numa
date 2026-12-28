using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class EditorialTrial
{
    private static async Task<ThemeExample[]> BlindPairsAsync(bool wide=false)
    {
        List<ThemeExample> result=[];
        var seen=new HashSet<string>();
        static string Normal(string text,string actor)=>StudioSource.Key(text.Replace(actor,"person",StringComparison.Ordinal));
        foreach (var old in await ThemeExamplesAsync())
            foreach (var p in old.Source.Chapters.SelectMany(c=>c.Paragraphs))
                seen.Add(Normal(p.Text,old.Subject));
        var files=new List<string>{"theme-blind-a.txt","theme-blind-b.txt"};
        if (wide) files.AddRange(["theme-wide-a.txt","theme-wide-b.txt"]);
        foreach (var file in files)
        {
            var lines=await File.ReadAllLinesAsync(Program.Fixture("specialist-readers",file));
            foreach (var (index,line) in lines.Index())
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string id=$"{file} line {index+1}";
                if (line.Split('|') is not [var area,var verdict,var subject,var first,var marked] ||
                    verdict is not ("supports" or "counters" or "open") ||
                    marked.Split('[',']') is not [var before,var cue,var after])
                    throw new InvalidDataException($"Malformed blind reference at {id}.");
                var last=before+cue+after;
                Check.That(StudioSource.Short(subject,80) && PerspectiveEvidence.UniqueCue(last,cue) &&
                    !first.Contains(cue,StringComparison.Ordinal),$"expected later evidence at {id}");
                foreach (var text in new[]{first,last})
                    Check.That(LiteraryCue.Anchored(text,text) && BookProjectImporter.ContainsPhrase(text,subject) &&
                        FullBookCompiler.Sentences(text).Length==1 && seen.Add(Normal(text,subject)),
                        $"require distinct single-sentence passages and their cited subject at {id}");
                var chapters=new ImportedChapter[]{new(1,"Earlier",[new("p1",1,1,first)]),new(2,"Later",[new("p2",2,2,last)])};
                var source=new ImportedBook("reading.md",ManuscriptCast.Hash(chapters),2,chapters,[]);
                var draft=new StudioDraft(new("","",[],[],[]),[],[]) {IncludesCompleteSource=true,
                    Literary=new(1,source.Sha256,2,2,first.Length+last.Length,[]){ EmptyWindows=2 }};
                result.Add(new(area,verdict,subject,source,draft){ExpectedCue=cue,Location=id});
            }
        }
        foreach (var topic in LiterarySpecialists.ThemeAreas)
        {
            int count=topic.Id switch {"authority" or "cruelty" or "boundaries"=>60,
                "vice" or "adaptation" or "symbolism"=>40,_=>50};
            var bucket=result.Take(500).Where(r=>r.Area==topic.Id).ToArray();
            Check.That(bucket.Length==count && bucket.GroupBy(r=>r.Label).Count()==3 &&
                bucket.GroupBy(r=>r.Label).All(g=>g.Count()>=count/5),$"balanced references for {topic.Label}");
            if (wide)
            {
                var test=result.Skip(500).Where(r=>r.Area==topic.Id).ToArray();
                Check.That(test.Length==150 && test.GroupBy(r=>r.Label).All(g=>g.Count()==50),
                    $"balanced genre holdout for {topic.Label}");
            }
        }
        Check.That(result.Count==(wide ? 2000 : 500),"the blind reference has the expected number of separate examples");
        return result.ToArray();
    }

    private sealed class StructuralReader : IStoryProvider
    {
        public bool Enabled=>true;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            Check.That(!data.GetRawText().Contains("theme-blind-") && !data.TryGetProperty("label",out _) &&
                !data.TryGetProperty("expected",out _) && !data.TryGetProperty("answer",out _),
                "the held-out label and file stay outside the model request");
            var assessment=new {answer="unknown",subject="",earlier=1,later=1,basis="uncertain"};
            const string first="The two passages do not settle the question.";
            const string second="Another account could fit the same observations.";
            return Task.FromResult<JsonElement?>(task==StoryTask.Prose
                ? JsonSerializer.SerializeToElement(new {assessment,interpretation=first,alternative=second,request="none"})
                : JsonSerializer.SerializeToElement(new {assessment,reason="The competing interpretation remains possible."}));
        }
    }

    private static ThemeExample[][] BlindSamples(ThemeExample[] pairs) =>
        pairs.GroupBy(p=>(p.Area,p.Label)).SelectMany(g=>g.OrderBy(p=>p.Source.Sha256,StringComparer.Ordinal).Index())
            .GroupBy(row=>row.Index).OrderBy(g=>g.Key).Select(g=>g.Select(row=>row.Item)
                .OrderBy(item=>item.Source.Sha256,StringComparer.Ordinal).ToArray()).ToArray();

    internal static async Task BlindThemesAsync(string? writerName=null,string? reviewerName=null,int sampleNumber=1,
        string[]? areas=null)
    {
        var pairs=await BlindPairsAsync();
        var samples=BlindSamples(pairs);
        Check.That(samples[0].Length==30 && samples.SelectMany(s=>s).DistinctBy(p=>p.Source.Sha256).Count()==pairs.Length &&
            samples.All(s=>s.Length<=30 && s.DistinctBy(p=>(p.Area,p.Label)).Count()==s.Length),
            "the disjoint samples cover the entire reference set without repeating an example");
        Console.WriteLine("Synthetic evaluation · proposed keys without author approval · 500 distinct pairs");
        if (writerName!=null && reviewerName!=null)
        {
            // Choose one case in each topic and answer stratum before calling either model.
            // Only raw passages and the discipline are supplied to the production comparison.
            if (sampleNumber<1 || sampleNumber>samples.Length)
                throw new InvalidDataException($"Choose a sample between 1 and {samples.Length}.");
            var sample=samples[sampleNumber-1];
            Console.WriteLine($"Sample {sampleNumber} of {samples.Length} · "+ManuscriptCast.Hash(sample.Select(x=>x.Source.Sha256)));
            await ThemeEvidenceAsync(writerName,reviewerName,areas ?? [],sample);
            return;
        }
        var directory=Directory.CreateTempSubdirectory("numa-blind-themes-");
        try
        {
            var stub=new StructuralReader();
            int retrieved=0,expanded=0,extra=0,extraExpanded=0,noName=0,offTopic=0;
            var all=LiterarySpecialists.ThemeAreas.Select(t=>t.Id).ToArray();
            foreach (var row in pairs)
            {
                var candidates=LiterarySpecialists.ThemeTargets(row.Source,[],all,default);
                if (!candidates.Any(t=>t.Area==row.Area))
                {
                    if (!LiterarySpecialists.PrintedNames(row.Target.Pair.Earlier.Quote)
                        .Intersect(LiterarySpecialists.PrintedNames(row.Target.Pair.Later.Quote)).Any()) noName++;
                    if (candidates.Count>0) offTopic++;
                }
                foreach (var target in candidates)
                    if (target.Area==row.Area)
                    {
                        retrieved++;
                        if (target.Pair.QuestionMatch) expanded++;
                    }
                    else
                    {
                        extra++;
                        if (target.Pair.QuestionMatch) extraExpanded++;
                    }
                var draft=await LiterarySpecialists.ReviewTargetsAsync(row.Draft,row.Source,stub,directory.FullName,
                    null,default,[row.Area],[row.Target]);
                var saved=JsonSerializer.Deserialize<SpecialistStudy>(
                    JsonSerializer.SerializeToUtf8Bytes(draft.ThemeStudy,StudioWorkspace.Json),StudioWorkspace.Json);
                Check.That(saved?.Findings is [{ Decision:"ambiguous",SourceOnly:true,Tendency:null,
                    Assessment.Proposal.EarlierCue:not null,Assessment.Review.EarlierCue:not null }] &&
                    LiterarySpecialists.ThemesValid(row.Draft with {ThemeStudy=saved},row.Source),
                    $"private comparisons survive validation and reload at {row.Location}");
            }
            Console.WriteLine($"500/500 forced pairs checked structurally · {retrieved}/500 nominated from text alone · no inference");
            Console.WriteLine($"Question terms recovered {expanded} · other unlabelled disciplines {extra}/4500 " +
                $"including {extraExpanded} from question terms");
            Console.WriteLine($"Misses {pairs.Length-retrieved} · {noName} without a recognised recurring name · " +
                $"{offTopic} nominated only for other disciplines");
            Console.WriteLine($"Disjoint samples {samples.Length} · first sample "+ManuscriptCast.Hash(samples[0].Select(x=>x.Source.Sha256)));
        }
        finally {directory.Delete(true);}
    }
}
