using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Session;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class AdaptiveMediaChecks
{
    private sealed class EmptyEditorial : IEditionEditorialFiles
    {
        public Task<byte[]?> EditorialFileAsync(string bookId,string edition,string name,CancellationToken token) => Task.FromResult<byte[]?>(null);
    }

    private static async Task CheckAssetsAsync(string path,BookCatalog catalog,MemoryStore store,ReaderLibrary reader,Guid id,SavedRun rain)
    {
        var records = CatalogStorageChecks.ReadPackages(path,catalog);
        var published = new BookCatalog();
        published.Replace(records);
        var restored = published.Current("signal");
        var image = await File.ReadAllBytesAsync(Path.Combine(path,"assets","rain.png"));
        Check.That(restored.DatabaseBacked && restored.Assets.ContainsKey("rain.png") &&
            await restored.AssetBytesAsync("rain.png",(_,_,_,_)=>Task.FromResult<byte[]?>(image),default) == image &&
            await restored.AssetBytesAsync("rain.png",(_,_,_,_)=>Task.FromResult<byte[]?>([1,2,3]),default) == null,
            "stored asset metadata and actual bytes both have to match the review");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration["Numa:Studio:Path"] = Path.Combine(Path.GetDirectoryName(path)!,"workspace");
        builder.Configuration["Numa:Studio:PlaytestBook"] = "signal";
        builder.Services.AddDistributedMemoryCache();
        builder.Services.AddSession();
        builder.Services.AddSingleton<IReadingStore>(store);
        builder.Services.AddSingleton(reader);
        builder.Services.AddSingleton(catalog);
        builder.Services.AddSingleton<SoundDirector>();
        builder.Services.AddSingleton(new ReaderMediaScope(new EphemeralDataProtectionProvider()));
        // The disk catalogue never opens a database connection.
        builder.Services.AddSingleton(_=>new PostgresReadingStore("Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app"));
        await using var app = builder.Build();
        app.MapNumaAssets();
        var art = ((IEndpointRouteBuilder)app).DataSources.SelectMany(s=>s.Endpoints).OfType<RouteEndpoint>()
            .Single(e=>e.RoutePattern.RawText=="/readings/{id:guid}/art/{name}").RequestDelegate!;
        async Task<int> Get(string name)
        {
            var context = new DefaultHttpContext { RequestServices=app.Services,
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"media")],"test")) };
            context.Request.RouteValues = new() { ["id"]=id.ToString(),["name"]=name };
            context.Request.Method="GET";
            using var body = new MemoryStream();
            context.Response.Body=body;
            await art(context);
            if (context.Response.StatusCode==200)
                Check.That(body.ToArray().SequenceEqual(image) && context.Response.Headers.CacheControl=="private, no-store",
                    "the HTTP asset response contains reviewed bytes and is private");
            return context.Response.StatusCode;
        }
        Check.That(await Get("rain.png")==200 && await Get("hood.png")==200 && await Get("original.png")==404 && await Get("face.png")==404,
            "the reader art endpoint authorizes the active appearance and denies stale files");

        var workspace = new StudioWorkspace(builder.Configuration,app.Services,app.Lifetime);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var playtest = new PlaytestEdition(builder.Configuration,new EmptyEditorial());
        playtest.Load(records);
        var review = new ReviewModel(workspace,cache,playtest);
        Check.That(await review.OnGetAsync("signal","environments","hood.png",null) is PageResult &&
            review.Records.SelectMany(r=>r.Fields).Any(f=>f.Label=="Reviewed portrait" && f.Value!.Contains("rain")),
            "the published review lists searchable visual states and their asset identifiers");
        var project = new StudioProject(Guid.NewGuid(),"The signal","A. Writer","signal","1.0.0","Autumn","iris","signal.pdf",
            1,1,1,DateTimeOffset.UtcNow,Build:"test");
        var destination = workspace.BuildPath(project);
        Directory.CreateDirectory(Path.Combine(destination,"assets"));
        foreach (var source in Directory.EnumerateFiles(path).Concat(Directory.EnumerateFiles(Path.Combine(path,"assets"))))
            File.Copy(source,Path.Combine(destination,Path.GetRelativePath(path,source)));
        await File.WriteAllBytesAsync(Path.Combine(workspace.Folder(project.Id),"project.json"),JsonSerializer.SerializeToUtf8Bytes(project,JsonSerializerOptions.Web));
        var session = app.Services.GetRequiredService<ISessionStore>().Create("adaptive-media",TimeSpan.FromMinutes(10),TimeSpan.FromMinutes(1),()=>true,true);
        var key=$"studio-reading:{project.Id:D}:{project.Build}";
        session.Set(key,JsonSerializer.SerializeToUtf8Bytes(rain.State));
        session.Set(key+":moments",JsonSerializer.SerializeToUtf8Bytes(rain.Moments));
        Task<IActionResult> Preview(string file)
        {
            var page = new PreviewModel(workspace,cache,playtest,app.Services.GetRequiredService<PostgresReadingStore>())
            {
                PageContext = new PageContext { HttpContext=new DefaultHttpContext { Session=session,RequestServices=app.Services } }
            };
            return page.OnGetArtAsync(project.Id.ToString("D"),file,project.Build!,default);
        }
        Check.That(await Preview("rain.png") is FileContentResult && await Preview("hood.png") is FileContentResult &&
            await Preview("face.png") is NotFoundResult,"Studio's cached preview follows the active media state");
        await File.AppendAllTextAsync(Path.Combine(destination,"assets","rain.png"),"changed");
        Check.That(await Preview("rain.png") is NotFoundResult,"a cached Studio build cannot serve an unreviewed replacement");
    }
}
