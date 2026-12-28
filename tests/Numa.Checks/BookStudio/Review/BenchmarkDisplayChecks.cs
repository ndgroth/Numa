using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class BenchmarkDisplayChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-benchmark-review-");
        try
        {
            await using var host=new StudioReviewHost(root);
            var (source,draft,actor)=await DirectionChoiceChecks.PrepareAsync(root.CreateSubdirectory("test").FullName);
            var project=new StudioProject(Guid.NewGuid(),"The landing","Writer","benchmark-test","1.0","",
                draft.Cast.Single(c=>c.Id==actor).Name,source.FileName,source.PageCount,source.Chapters.Count,
                source.Chapters.Sum(c=>c.Paragraphs.Count),DateTimeOffset.UtcNow,Draft:"v1");
            var workspace=host.Workspace;
            var folder=Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
            var manifest=Path.Combine(folder,"project.json");
            static Task Save<T>(string path,T value)=>
                File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            async Task<string> View(string tab="benchmark")=>
                WebUtility.HtmlDecode(await host.GetAsync($"/manuscripts/{project.Id}/review?tab="+tab));
            await Save(manifest,project);
            await Save(Path.Combine(folder,"source.json"),source);
            await Save(workspace.DraftPath(project),draft);
            Check.That((await View()).Contains("No current benchmark") &&
                (await View("quality")).Contains(">Edition benchmark</a>"),
                "an unbuilt import explains the missing benchmark and has a quality shortcut");

            project=project with { Build=project.Draft };
            var build=workspace.BuildPath(project);
            EditionCompiler.Write(build,project.BookId,project.Edition,project.Title,project.Author,draft,source,[actor]);
            var package=StoryPackage.Load(build);
            var report=await EditionPlaytest.RunAsync(package,draft,source:source);
            var scores=report.Benchmark ?? throw new InvalidDataException("The finished build was not measured.");
            Check.That(scores.Matches(package),"the playtest measured this build");
            var path=Path.Combine(Directory.CreateDirectory(Path.Combine(build,"authoring")).FullName,EditionPlaytest.FileName);
            await Save(path,report);
            await Save(manifest,project);
            var shown=await View();
            Check.That(shown.Contains("Saved playtest") && shown.Contains("Opening pairs played") &&
                shown.Contains("No reference edition is available") && shown.Contains("<meter") &&
                scores.Measures.All(m=>shown.Contains(m.Area) && shown.Contains(m.NextCheck)) &&
                !shown.Contains("A private interpretation") && !shown.Contains(scores.Digest),
                "the private benchmark exposes all measures and next checks without raw findings or digests");
            await Save(path,report with { Benchmark=null });
            var legacy=await View();
            Check.That(legacy.Contains("Read-only playtest") && legacy.Contains("Character depth") &&
                !legacy.Contains("saved benchmark does not match"),"an older build is measured on demand");
            await Save(path,report with { Benchmark=scores with { Digest="unrelated" } });
            var stale=await View();
            Check.That(stale.Contains("saved benchmark does not match") && stale.Contains("Read-only playtest") &&
                !stale.Contains("Saved playtest"),"a stale score is never presented as a verified result");

            var published=new PublishedBook(package.Book,package.Guide,Convert.ToHexString(package.BookDigest.Span),
                new Dictionary<string,string>());
            var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
                { ["Numa:Studio:PlaytestBook"]=project.BookId }).Build();
            var playtest=new PlaytestEdition(config,new BookReviewChecks.StoredEditorial(new Dictionary<string,byte[]>()));
            var standalone=await BenchmarkView.PublishedAsync(published,null,playtest,null,[],default);
            Check.That(standalone is {Reference:null,Rows.Count:11} && standalone.Subject.Matches(published) &&
                standalone.Rows.All(r=>r.Difference==null),
                "the configured title is measured alone without inventing a difference against itself");
            playtest.Load(CatalogStorageChecks.ReadPackages(build,new BookCatalog(build)));
            var compared=await BenchmarkView.DraftAsync(package,draft,source,report,true,playtest,null,[],default);
            Check.That(compared is {Saved:true,Reference:not null,ReferenceTitle:"The landing",Rows.Count:11} &&
                compared.Rows.All(r=>r.Reference!=null && (r.Subject.Total==0 ? r.Difference==null : r.Difference==0)),
                "the same material as draft and publication has zero difference wherever the measures apply");
            foreach (var unavailable in new[]{published with {UploadStatus="approved"},published with {UploadStatus="private"},
                published with {Metadata=new() {Unlisted=true}}})
                Check.That(await BenchmarkView.PublishedAsync(unavailable,null,playtest,null,[],default)==null,
                    "an upload or unlisted title is never a benchmark option");

            project=project with {Draft="v2"};
            await Save(workspace.DraftPath(project),draft);
            await Save(manifest,project);
            Check.That((await View()).Contains("No current benchmark"),
                "a previous edition cannot stand in for the new draft");
            await CheckImprovedAsync(host,root.CreateSubdirectory("improved").FullName);
            Console.WriteLine("Passed Studio benchmark, current and stale reports, unlisted titles, public reference and prior builds.");
        }
        finally {root.Delete(true);}
    }

    private static async Task CheckImprovedAsync(StudioReviewHost host,string cache)
    {
        var (source,draft,actor)=BenchmarkWorldChecks.Create();
        var (_,restored,_)=await BenchmarkWorldChecks.PrepareAsync(cache);
        var reference=await EditionBenchmark.MeasureAsync(EditionCompiler.Rehearse(restored,source,[actor]));
        var improved=await BenchmarkReview.PrepareAsync(draft,source,[actor],reference,
            StudioModelCalls.CacheOnly,cache,null,default);
        var project=new StudioProject(Guid.NewGuid(),"The observatory","Writer","benchmark-repair","1.0","",
            "Alda",source.FileName,source.PageCount,source.Chapters.Count,source.Chapters.Count,DateTimeOffset.UtcNow,
            Draft:"current",Build:"current");
        var workspace=host.Workspace;
        var folder=Directory.CreateDirectory(workspace.Folder(project.Id)).FullName;
        static Task Save<T>(string path,T value)=>
            File.WriteAllBytesAsync(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
        await Save(Path.Combine(folder,"project.json"),project);
        await Save(Path.Combine(folder,"source.json"),source);
        await Save(workspace.DraftPath(project),improved);
        EditionCompiler.Write(workspace.BuildPath(project),project.BookId,project.Edition,project.Title,project.Author,
            improved,source,[actor]);
        async Task<string> View()=>await host.GetAsync($"/manuscripts/{project.Id}/review?tab=benchmark");
        var html=await View();
        Check.That(html.Contains("Changes since the first pass") && html.Contains("1 world detail") &&
            html.Contains("First pass") && html.Contains("Finished build") && !html.Contains("brass quadrant"),
            "before and after measures remain visible without exposing the source");
        await Save(workspace.DraftPath(project),improved with {Scenes=draft.Scenes});
        Check.That(!(await View()).Contains("Changes since the first pass"),
            "editing the scene hides the stale comparison");
    }
}
