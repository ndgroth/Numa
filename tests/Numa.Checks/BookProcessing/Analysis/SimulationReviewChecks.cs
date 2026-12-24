using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio.Pages;

namespace Numa.Checks;

internal static class SimulationReviewChecks
{
    internal static async Task BenchmarkAsync(string directory)
    {
        var (edition,package) = BookCatalog.LoadEditionFolder(directory);
        var trials = await VirtualReaders.TryApproachesAsync(package,default,trace=>
        {
            if (trace.Failure!=null) Console.WriteLine(JsonSerializer.Serialize(trace));
        });
        Console.WriteLine($"{edition.Book.Title} {edition.Book.Edition} · {trials.Count} offline strategies");
        foreach (var t in trials)
            Console.WriteLine($"{t.Style}: {t.Turns} turns, {t.Decisions} decisions, {t.Rejections} blocked repeats, {t.Result} {t.Failure}");
        Check.That(trials.Count==7 && trials.All(t=>t.Failure==null) && trials.Any(t=>t.Decisions>0),
            "different reading styles play and replay against the current edition");
    }

    private const string Early = "Anya saw a green stain on the vellum.";
    private const string Late = "Anya opened the sealed ledger at dusk.";
    private const string Private = "PRIVATE possible history";
    internal static async Task RunAsync()
    {
        var source = new ImportedBook("Ledger.md","case",2,
            [new(1,"Stain",[new("leaf",1,1,Early)]),new(2,"Return",[new("cover",2,2,Late)])],[]);
        var first = new StudioEvidence("leaf",Early);
        var last = new StudioEvidence("cover",Late);
        var reading = new LiteraryReading(1,source.Sha256,2,2,Early.Length+Late.Length,
            [new(1,first,"clue","source","A mark.",["Anya"],"Anya",1),
             new(2,last,"revelation","source","A document.",["Anya"],"Anya",1)]);
        var directory = Directory.CreateTempSubdirectory("numa-simulation-");
        try
        {
            var provider = new Editor();
            var cache = directory.FullName;
            var assessed = await CloseReading.AssessAsync(source,reading,provider,cache,"choices",null,default);
            Check.That(assessed.Assessment is { Passes:2, Findings.Count:2, ReaderPriority:"choices" } &&
                assessed.Assessment.Findings.Single(f=>f.Aspect=="history").Basis=="hypothesis" &&
                assessed.Observations.All(o=>o.Importance==3) && LiteraryAnalysis.Problems(assessed,source).Count==0,
                "separate readings prioritize cited foreshadowing while unwritten history stays uncertain");
            var again = await CloseReading.AssessAsync(source,reading,StudioModelCalls.CacheOnly,cache,null,null,default);
            Check.That(provider.Calls==4 && again.Assessment!.Findings.SequenceEqual(assessed.Assessment!.Findings),
                "literary findings and skeptical reviews reuse their inputs offline");
            var fabricated = assessed.Assessment!.Findings[0] with { Earlier = last };
            Check.That(LiteraryAnalysis.Problems(assessed with
                { Assessment = assessed.Assessment with { Findings=[fabricated] } },source).Count>0,
                "edited assessments cannot backdate or reverse citations");

            var draft = FullBookCompiler.CreateDraft(source,new("The ledger","Author","",["Anya"])) with { Literary = assessed };
            var actor = draft.Cast.Single(c=>c.Name=="Anya").Id;
            var focus = draft.Scenes.FindIndex(s=>s.Viewpoint==actor && s.Chapter==1);
            var original = draft.Scenes[focus];
            draft.Scenes[focus] = original with { SourceContext=Early,Passage=Early,Evidence=[first],Choices=[original.Choices.First()] };
            var plan = SceneImprovement.Plan(draft,limit:1);
            Check.That(plan is { Requests:2, Targets.Count:1, EstimateUsd:>0 } && plan.Targets[0].Index==focus,
                "the focused review quotes one eligible scene before spending");
            var edited = await SceneImprovement.ImproveAsync(draft,plan,provider,cache,null,default);
            Check.That(edited.Scenes[focus].Exploration!=null && draft.Scenes[focus].Exploration==null &&
                edited.Scenes[focus].Choices.SequenceEqual(draft.Scenes[focus].Choices) && provider.Calls==6,
                "a reviewed optional pair preserves the original choice");
            var rejected = await SceneImprovement.ImproveAsync(draft,plan,new Editor(false),Path.Combine(cache,"decline"),null,default);
            Check.That(rejected==draft,"unsafe alternatives preserve the prior scene");
            var edition = Path.Combine(cache,"edition");
            EditionCompiler.Write(edition,"ledger","1.0","The ledger","Author",edited,source,[actor]);
            var package = StoryPackage.Load(edition);
            var report = await EditionPlaytest.RunAsync(package,edited,source:source);
            var metrics = report.Intelligence!;
            Check.That(package.Book.FormatVersion==BookEdition.LiteraryFormat && package.Book.Scenes.Any(s=>s.LiteraryCues.Count>0) &&
                metrics is {Version:1, Trials.Count:7} &&
                metrics.Measures.Count>=12 && metrics.Measures.All(m=>m.Passed>=0 && m.Passed<=m.Total) &&
                metrics.Measures.Any(m=>m.Percent==null) && metrics.Trials.All(t=>t.Failure==null) &&
                !JsonSerializer.Serialize(metrics).Contains(Private) && !File.ReadAllText(Path.Combine(edition,"book.json")).Contains(Private),
                "dashboard records denominators, missing evidence and replay results without private interpretations");
            await RenderAsync(cache,draft,source,actor,false);
            await RenderAsync(cache,draft,source,actor,true);
            Console.WriteLine("Passed independent editorial readings, consent, targeted improvement, evidence scores and seven replayed reader strategies.");
        }
        finally { directory.Delete(true); }
    }

    private static async Task RenderAsync(string root, StudioDraft draft, ImportedBook source, string actor, bool approve)
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions
            { ApplicationName=typeof(ProjectModel).Assembly.GetName().Name, EnvironmentName="Production" });
        builder.Configuration["Numa:Studio:Path"]=root;
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRazorPages();
        var writer=new Editor(approve);
        builder.Services.AddSingleton<IStoryProvider>(writer);
        builder.Services.AddSingleton<StudioWorkspace>();
        builder.Services.AddSingleton(_=>new PostgresReadingStore("Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app"));
        builder.Services.AddSingleton(new PlaytestEdition(builder.Configuration,new BookReviewChecks.StoredEditorial(new Dictionary<string,byte[]>())));
        await using var app=builder.Build();
        var studio=app.Services.GetRequiredService<StudioWorkspace>();
        var revision=Guid.NewGuid().ToString("N");
        var project=new StudioProject(Guid.NewGuid(),"The ledger","Author","ledger","1.0","","","book.md",0,2,2,
            DateTimeOffset.UtcNow,Draft:revision,Build:revision);
        var directory=Directory.CreateDirectory(studio.Folder(project.Id)).FullName;
        var edition=studio.BuildPath(project);
        EditionCompiler.Write(edition,project.BookId,project.Edition,project.Title,project.Author,draft,source,[actor]);
        var (published,package)=BookCatalog.LoadEditionFolder(edition);
        var report=await EditionPlaytest.RunAsync(package,draft,source:source);
        var reportBytes=JsonSerializer.SerializeToUtf8Bytes(report,StudioWorkspace.Json);
        await File.WriteAllBytesAsync(Path.Combine(edition,"authoring",EditionPlaytest.FileName),reportBytes);
        using var stream=new MemoryStream(reportBytes);
        project=project with { Review=new(revision,published.PublicationFingerprint(),PublicationReadiness.HashReport(stream)) };
        await File.WriteAllTextAsync(Path.Combine(directory,"project.json"),JsonSerializer.Serialize(project,StudioWorkspace.Json));
        await File.WriteAllTextAsync(Path.Combine(directory,"source.json"),JsonSerializer.Serialize(source,StudioWorkspace.Json));
        await File.WriteAllTextAsync(studio.DraftPath(project),JsonSerializer.Serialize(draft,StudioWorkspace.Json));
        IApplicationBuilder pipeline=app;
        pipeline.UseRouting().UseEndpoints(endpoints=>endpoints.MapRazorPages());
        await using var scope=app.Services.CreateAsyncScope();
        var request=new DefaultHttpContext{RequestServices=scope.ServiceProvider};
        request.Request.Method="GET";
        request.Request.Scheme="https";
        request.Request.Host=new HostString("localhost");
        request.Request.Path=$"/manuscripts/{project.Id}";
        using var body=new MemoryStream();
        request.Response.Body=body;
        await pipeline.Build()(request);
        var html=System.Text.Encoding.UTF8.GetString(body.ToArray());
        Check.That(request.Response.StatusCode==200 && html.Contains("Story intelligence") &&
            html.Contains("Narrative voice") && html.Contains("No applicable evidence") &&
            html.Contains("handler=Improve") && html.Contains("__RequestVerificationToken") && writer.Calls==0,
            "opening Studio shows the assessment and costed operation without a paid request");
        await Check.ThrowsAsync<InvalidOperationException>(()=>studio.ImproveAnalysisAsync(project.Id,"stale",1,default),
            "a stale review cannot initiate spending");
        var target = SceneImprovement.Plan(draft,report,1).Targets.Single();
        writer.Expected = draft.Scenes[target.Index].Passage;
        await studio.ImproveAnalysisAsync(project.Id,revision,1,default);
        var ready=studio.Project(project.Id);
        Check.That(writer.Calls==2 && !studio.Status(project.Id).Busy &&
            (approve ? ready.Build!=revision && ready.Draft==ready.Build && studio.Draft(ready).Scenes[target.Index].Exploration!=null &&
                studio.PlaytestReport(ready)?.Intelligence?.Trials.Count==7 : ready.Build==revision),
            "a targeted review commits only an approved and fully playtested change and releases its worker");
    }

    private sealed class Editor(bool approve=true) : IStoryProvider
    {
        internal int Calls;
        internal string Expected = Early;
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var json = JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (instruction.Contains("NUMA_CLOSE_READING"))
            {
                var history = json.GetProperty("aspects").EnumerateArray().Any(a=>a.GetString()=="history");
                return Reply(new { findings=new[]{new { aspect=history ? "history" : "foreshadowing",basis="inference",
                    interpretation=Private,technique="evidence",importance=3,evidence=2,earlier=1 }} });
            }
            if (instruction.Contains("NUMA_CLOSE_CRITIC"))
                return Reply(new { retain = new[]{1}, uncertain=Array.Empty<int>() });
            var local = json.TryGetProperty("input",out var prior) ? prior : json;
            Check.That(!json.ToString().Contains(Private) && local.GetProperty("passage").GetString()==Expected &&
                !json.ToString().Contains(Expected==Early ? Late : Early) &&
                maxTokens<=OpenRouterClient.ReviewTokens,"review observes only the original local passage and a safe technique");
            if (instruction.Contains("NUMA_SCENE_JURY"))
                return Reply(new { grounded=true,distinct=true,voice=true,earned=true,safe=approve });
            Check.That(task==StoryTask.Prose && instruction.Contains("NUMA_SCENE_IMPROVEMENT"),"targeted scene drafting");
            return Reply(new { exploration = new PreparedExploration(
                new("Study the green edge",["Observe the edge"],"The mark narrowed to a point."),
                new("Trace the narrow point",["Follow the taper"],"The point stopped at the fold.")) });
        }
        private static Task<JsonElement?> Reply(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
