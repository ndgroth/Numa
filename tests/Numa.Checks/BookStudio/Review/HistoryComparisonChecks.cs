using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Session;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class HistoryComparisonChecks
{
    internal delegate Task<string> ViewPage(string query,int status=200);

    internal static Task RunAsync(StudioDraft draft,ImportedBook source,string directory,EditionPlaytestReport report) =>
        RenderAsync(draft,source,directory,report,false);

    internal static async Task RenderAsync(StudioDraft draft,ImportedBook source,string directory,EditionPlaytestReport report,
        bool longRoute,bool future=false)
    {
        var root=Directory.CreateTempSubdirectory("numa-history-review-");
        try
        {
            var builder=WebApplication.CreateBuilder(new WebApplicationOptions
                { ApplicationName=typeof(HistoriesModel).Assembly.GetName().Name,EnvironmentName="Production" });
            builder.Configuration["Numa:Studio:Path"]=root.FullName;
            builder.Logging.ClearProviders();
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRazorPages();
            builder.Services.AddMemoryCache();
            builder.Services.AddDistributedMemoryCache();
            builder.Services.AddSession();
            builder.Services.AddSingleton<StudioWorkspace>();
            await using var app=builder.Build();
            var workspace=app.Services.GetRequiredService<StudioWorkspace>();
            var (edition,package)=BookCatalog.LoadEditionFolder(directory);
            var bytes=JsonSerializer.SerializeToUtf8Bytes(report,StudioWorkspace.Json);
            using var stream=new MemoryStream(bytes);
            var revision=Guid.NewGuid().ToString("N");
            var project=new StudioProject(Guid.NewGuid(),"History fixture","Author",edition.Book.Id,
                edition.Book.Edition,"","",source.FileName,0,source.Chapters.Count,source.Chapters.Sum(c=>c.Paragraphs.Count),
                DateTimeOffset.UtcNow,Draft:revision,Build:revision)
                {Review=new(revision,edition.PublicationFingerprint(),PublicationReadiness.HashReport(stream))};
            var folder=workspace.Folder(project.Id);
            var build=workspace.BuildPath(project);
            var authoring=Directory.CreateDirectory(Path.Combine(build,"authoring")).FullName;
            // Reuse the compiled independent fixture. No second edition or reader session.
            app.Services.GetRequiredService<IMemoryCache>().Set(build,(edition,package));
            await File.WriteAllBytesAsync(Path.Combine(authoring,EditionPlaytest.FileName),bytes);
            await File.WriteAllTextAsync(Path.Combine(folder,"project.json"),JsonSerializer.Serialize(project,StudioWorkspace.Json));
            await File.WriteAllTextAsync(Path.Combine(folder,"source.json"),JsonSerializer.Serialize(source,StudioWorkspace.Json));
            await File.WriteAllTextAsync(workspace.DraftPath(project),JsonSerializer.Serialize(draft,StudioWorkspace.Json));

            IApplicationBuilder pipeline=app;
            pipeline.UseRouting().UseEndpoints(endpoints=>endpoints.MapRazorPages());
            var render=pipeline.Build();
            var session=app.Services.GetRequiredService<ISessionStore>()
                .Create("comparison",TimeSpan.FromMinutes(10),TimeSpan.FromMinutes(1),()=>true,true);
            session.SetString("studio-reading:sentinel","Stay here");
            var path=draft.Histories!.Paths.Single(p=>future ? p.Future!=null :
                p.Continuation?.Recall!=null || p.RetainedEvent!=null);
            var uri=$"/manuscripts/{project.Id}/histories";
            var start=$"?revision={revision}&thread={Uri.EscapeDataString(path.ThreadId)}";
            async Task<string> View(string query,int status=200)
            {
                await using var scope=app.Services.CreateAsyncScope();
                var context=new DefaultHttpContext{RequestServices=scope.ServiceProvider,Session=session};
                context.Request.Method="GET";
                context.Request.Scheme="https";
                context.Request.Host=new HostString("localhost");
                context.Request.Path=uri;
                context.Request.QueryString=new(query);
                using var output=new MemoryStream();
                context.Response.Body=output;
                await render(context);
                var html=WebUtility.HtmlDecode(Encoding.UTF8.GetString(output.ToArray()));
                Check.That(context.Response.StatusCode==status,$"history review response {status}, received {context.Response.StatusCode}");
                if(status==200) Check.That(context.Response.Headers.CacheControl.ToString().Contains("no-store"),
                    "private comparisons are never cached by the browser");
                return html;
            }
            async Task<string> Choose(string html,string label)
            {
                var moves=Choices(html);
                Check.That(moves.ContainsKey(label),$"expected '{label}' among {string.Join(", ",moves.Keys)}");
                return await View(moves[label]);
            }

            if (path.RetainedEvent is {} independent)
            {
                var opening=await View(start);
                Check.That(opening.Contains("Independent event preserved") && opening.Contains(independent.Quote) &&
                    opening.Contains(path.Later.Quote),"the prevented event and independent outcome have separate citations");
                var committed=await Choose(opening,path.Story.Commit.Label);
                var change=await Choose(committed,path.Story.Relent.Label);
                Check.That(change.Contains(path.Story.Reckoning) && Choices(change).ContainsKey(path.Story.Close.Label),
                    "the comparison presents the full reconstructed scene and a real ending");
            }
            else if(future) await FutureDisplayChecks.FollowAsync(path,start,View,Choose);
            else if(longRoute) await LongHistoryComparisonChecks.FollowAsync(path,start,View,Choose);
            else await ShortRouteAsync(path,start,View,Choose);
            await View(start+"&steps=4",409);
            await View(start+"&steps=0",400);
            await View(start+"&steps="+new string('1',longRoute ? 801 : 21),400);
            await View(start.Replace(revision,"stale",StringComparison.Ordinal),409);
            Check.That(project==workspace.Project(project.Id) && (await View(start)).Contains(path.Story.Dependency) &&
                session.Keys.Single()=="studio-reading:sentinel" && session.GetString("studio-reading:sentinel")=="Stay here",
                "invalid input, replay and undo leave the same project open");
            if(future && path.Future?.Return!=null)
                await FutureDisplayChecks.MismatchAsync(workspace,project,draft,source,start,View);
            Console.WriteLine("Passed Studio history review, source links, withdrawal, conditional endings and private replay.");
        }
        finally {root.Delete(recursive:true);}
    }

    internal static Dictionary<string,string> Choices(string html) =>
        Regex.Matches(html,"""href="[^"?]*(\?[^"]+)#next-move">\s*([^<]+)""",RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)).ToDictionary(m=>m.Groups[2].Value.Trim(),m=>m.Groups[1].Value);

    private static async Task ShortRouteAsync(AlternativeHistory path,string start,ViewPage View,
        Func<string,string,Task<string>> Choose)
    {
        var route=path.Continuation!;
        var opening=await View(start);
        Check.That(opening.Contains(path.Story.Dependency) && opening.Contains(path.Earlier.Quote) &&
            opening.Contains(path.Later.Quote) && path.Dependencies.All(d=>opening.Contains(d.Quote)) &&
            route.Encounters.All(e=>opening.Contains(e.Evidence.ParagraphId) && opening.Contains(e.Passage)) &&
            opening.Contains("Retained") && opening.Contains("Replaced") && opening.Contains("Compare the two paths"),
            "the private history shows the causal evidence and distinguishes preserved and replacement encounters");
        var planning=await Choose(opening,path.Story.Prepare.Label);
        var withdrew=await Choose(planning,path.Story.Withdraw.Label);
        Check.That(withdrew.Contains("Original route restored") && !Choices(withdrew).ContainsKey(path.Story.Commit.Label),
            "withdrawing closes the intervention without editing the saved preview");
        var committed=await Choose(planning,path.Story.Commit.Label);
        var pursuit=await Choose(committed,path.Story.Pursue.Label);
        var investigation=route.Encounters.Single(c=>c.Investigate!=null);
        var observed=await Choose(pursuit,investigation.Investigate!.Label);
        Check.That(!Choices(observed).ContainsKey(investigation.Investigate.Label),"an investigation can only be used once");
        var acted=await Choose(observed,investigation.Forward.Label);
        var skipped=await Choose(pursuit,investigation.Forward.Label);
        Check.That(Choices(acted).ContainsKey(path.Story.Combine.Label),"both early decisions qualify for the combined ending");
        var yielded=await Choose(await Choose(opening,path.Story.Commit.Label),path.Story.Relent.Label);
        var bypassed=await Choose(yielded,investigation.Forward.Label);
        Check.That(!Choices(bypassed).ContainsKey(path.Story.Combine.Label) && !Choices(bypassed).ContainsKey(path.Story.Fulfil.Label),
            "the ordinary alternative cannot claim an ending earned by pursuing the objective");
        async Task<string> Finish(string html)
        {
            html=await Choose(html,route.CarryOn!.Label);
            foreach(var encounter in route.Encounters.Where(e=>e.Chapter>path.LaterChapter))
                html=await Choose(html,encounter.Forward.Label);
            return html;
        }

        var prepared=await Finish(acted);
        var control=await Finish(skipped);
        Check.That(Choices(prepared).ContainsKey(route.Recall!.Label) && !Choices(control).ContainsKey(route.Recall.Label),
            "the closing recall belongs only to the investigated branch");
        var ending=await Choose(prepared,route.Recall.Label);
        Check.That(ending.Contains(route.Recall.Passage) && (await Choose(ending,"Undo last move")).Contains(route.Closing!),
            "the completed path can be retraced without changing the manuscript");
    }
}
