using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class StudioConversationChecks
{
    internal static async Task PolicyDisplayAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-policy-");
        try
        {
            var builder=WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName=Environments.Production,
                ApplicationName=typeof(ProjectModel).Assembly.GetName().Name
            });
            builder.Logging.ClearProviders();
            builder.Configuration["Numa:Studio:Path"]=root.FullName;
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Services.AddRazorPages();
            builder.Services.AddMemoryCache();
            builder.Services.AddSingleton<IStoryProvider>(new Offline());
            builder.Services.AddSingleton<StudioWorkspace>();
            builder.Services.AddSingleton(_=>new PostgresReadingStore(
                "Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app"));
            builder.Services.AddSingleton(new PlaytestEdition(builder.Configuration,
                new BookReviewChecks.StoredEditorial(new Dictionary<string,byte[]>())));
            await using var app=builder.Build();
            var workspace=app.Services.GetRequiredService<StudioWorkspace>();
            var (draft,source)=ReplySceneChecks.Pier();
            var id=Guid.NewGuid();
            var project=new StudioProject(id,"The pier","Author","pier","1.0","","",
                "pier.md",1,1,1,DateTimeOffset.UtcNow,Guid.NewGuid().ToString("N"));
            var folder=Directory.CreateDirectory(workspace.Folder(id)).FullName;
            void Write(string path,object value)=>File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(value,StudioWorkspace.Json));
            Write(Path.Combine(folder,"project.json"),project);
            Write(Path.Combine(folder,"source.json"),source);
            Write(workspace.DraftPath(project),draft);
            var solution=NumaLocalConnection.SolutionRoot(Environment.CurrentDirectory);
            // A separate tiny, independent compiled route exercises the
            // actual package loader and both reader paths in the same
            // disposable Studio root. The user's catalogue is never opened.
            var sample=ConsequenceRehearsalChecks.Edition().Book;
            var revision=Guid.NewGuid().ToString("N");
            var trial=project with {Id=Guid.NewGuid(),Title=sample.Title,BookId=sample.Id,Author=sample.Author,
                Edition=sample.Edition,Draft=revision,Build=revision};
            var build=workspace.BuildPath(trial);
            Directory.CreateDirectory(Path.Combine(build,"assets"));
            Write(Path.Combine(workspace.Folder(trial.Id),"project.json"),trial);
            Write(Path.Combine(build,"book.json"),sample);
            Write(Path.Combine(build,"world.json"),new {entries=Array.Empty<object>()});
            File.Copy(Path.Combine(solution,"images","defaults","edition-cover.png"),Path.Combine(build,"assets","cover.png"));
            void Asset(string file,string directory)
            {
                var path=Path.Combine(solution,directory,file);
                app.MapGet("/"+file,()=>Results.File(path,file.EndsWith(".js",StringComparison.Ordinal)
                    ? "text/javascript" : file.EndsWith(".svg",StringComparison.Ordinal) ? "image/svg+xml" : "text/css"));
            }
            foreach (var file in new[]{"numa.css","button-progress.js","dialogue.css"}) Asset(file,"src/Numa.Web/wwwroot");
            foreach (var file in new[]{"studio.css","draft-editor.js","track-edits.js"}) Asset(file,"src/Numa.BookStudio.UI/wwwroot");
            foreach (var file in new[]{"numa-symbol.svg","numa-wordmark.svg"}) Asset("images/corporate/"+file,"");
            app.MapRazorPages();
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
            await app.StartAsync(timeout.Token);
            try
            {
                var start=new ProcessStartInfo("python")
                {
                    UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=solution,
                    ArgumentList={"-B","tests/browser/policy_display.py",app.Urls.Single()+$"/manuscripts/{id}?handler=AuthorPolicy",
                        app.Urls.Single()+$"/manuscripts/{trial.Id}?handler=Consequences&expected={revision}&dimension=Physical"}
                };
                using var process=Process.Start(start) ?? throw new InvalidOperationException("Python did not start.");
                try { await process.WaitForExitAsync(timeout.Token); }
                finally { if (!process.HasExited) process.Kill(entireProcessTree:true); }
                var current=workspace.Project(id);
                Check.That(process.ExitCode==0 && current.Published==null && current.Build!=null &&
                    workspace.Draft(current).AuthorPolicy is {AdditionalDialogue:false,Epilogue:true},
                    "The Studio editor did not save its reviewed permissions.");
            }
            finally { await app.StopAsync(); }
        }
        finally { root.Delete(true); }
    }
}
