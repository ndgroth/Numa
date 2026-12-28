using Numa.BookStudio;
using Numa.Core;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Numa.Checks;

internal static class BenchmarkImportChecks
{
    internal static async Task RunAsync()
    {
        var temp=Directory.CreateTempSubdirectory("numa-reference-");
        try
        {
            var (source,draft,actor)=BenchmarkWorldChecks.Create();
            var (_,restored,_)=await BenchmarkWorldChecks.PrepareAsync(temp.FullName);
            var baseline=await EditionBenchmark.MeasureAsync(EditionCompiler.Rehearse(draft,source,[actor]));
            var standard=await EditionBenchmark.MeasureAsync(EditionCompiler.Rehearse(restored,source,[actor]));
            var comparison=BenchmarkReview.Compare(baseline,standard);
            var world=comparison.Single(r=>r.Subject.Area=="World completeness");
            Check.That(world.Difference<0 && world.Priority==1 && comparison.All(r=>r.Priority<=3) &&
                comparison.Where(r=>r.Subject.Total==0).All(r=>r.Difference==null && r.Priority==0) &&
                BenchmarkReview.Compare(standard,standard).All(r=>r.Priority==0) &&
                BenchmarkReview.Compare(baseline,null).All(r=>r.Reference==null && r.Difference==null),
                "only measurable gaps count, and a missing baseline does not invent a comparison");
            var result=await BenchmarkReview.PrepareAsync(draft,source,[actor],standard,StudioModelCalls.CacheOnly,
                temp.FullName,null,default);
            var approved=result.BenchmarkReview!;
            Check.That(approved is {Version:1,WorldAdditions:1,Repairs:1} &&
                approved.Before.Matches(EditionCompiler.Rehearse(draft,source,[actor])) &&
                approved.Priorities.Contains("World completeness") && BenchmarkReview.Valid(result,source),
                "a verified world gap directs a safe repair and preserves the earlier measurement");
            var saved=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.Serialize(result,StudioWorkspace.Json),
                StudioWorkspace.Json)!;
            var built=EditionCompiler.Rehearse(saved,source,[actor]);
            var report=await EditionPlaytest.RunAsync(built,saved,source:source);
            Check.That(BenchmarkReview.Valid(saved,source) && report.Benchmark!.Matches(built) &&
                report.Benchmark.Measures.SequenceEqual(standard.Measures) &&
                !JsonSerializer.Serialize(built.Book).Contains(approved.Fingerprint) &&
                !JsonSerializer.Serialize(approved).Contains("quadrant"),
                "the draft round trip preserves coverage and the public edition omits benchmark evidence");
            var changed=source with {Sha256="different"};
            Check.That(!BenchmarkReview.Valid(result,changed) &&
                !BenchmarkReview.Valid(result with { BenchmarkReview=approved with {Revisited=2} },source) &&
                !BenchmarkReview.Valid(result with { Scenes=draft.Scenes },source) &&
                !BenchmarkReview.Valid(result with { BenchmarkReview=approved with {Reference=baseline} },source),
                "source, totals, benchmark and scene changes invalidate the history");
            var untouched=await BenchmarkReview.PrepareAsync(draft,source,[actor],baseline,StudioModelCalls.CacheOnly,
                temp.FullName,null,default);
            Check.That(untouched.BenchmarkReview is {WorldAdditions:0,Priorities.Count:0} &&
                untouched.Scenes.SequenceEqual(draft.Scenes),"matching the benchmark never forces an unnecessary edit");
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
                { ["Numa:Studio:PlaytestBook"]="playtest",["Numa:Benchmark:ReferenceBook"]="another-edition" }).Build();
            Check.That(BenchmarkReview.ReferenceId(config)=="another-edition" &&
                await BenchmarkReview.ReferenceAsync("absent",null,default)==null,
                "reference selection follows configuration and works without a catalogue");
            await Check.ThrowsAsync<OperationCanceledException>(()=>BenchmarkReview.PrepareAsync(draft,source,
                [actor],standard,StudioModelCalls.CacheOnly,temp.FullName,null,new(true)),"cancel before the first rehearsal");
            Console.WriteLine("Passed benchmark priorities, world repair, source and edition binding, privacy, reload and cancellation.");
        }
        finally { temp.Delete(true); }
    }
}
