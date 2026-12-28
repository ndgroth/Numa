extern alias reader;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Session;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

// Run the actual Studio request pipeline without opening a listening port.
internal sealed class StudioReviewHost : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly RequestDelegate request;
    internal StudioWorkspace Workspace => app.Services.GetRequiredService<StudioWorkspace>();
    internal ISession Session { get; }
    internal IHeaderDictionary Headers { get; private set; } = new HeaderDictionary();

    internal StudioReviewHost(DirectoryInfo root, FoleyPackIndex? packs = null,
        string? title=null,string? plans=null,IEditionEditorialFiles? editorial=null,string? expansionReference=null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = plans==null ? Environments.Production : Environments.Development,
            ApplicationName = typeof(PreviewModel).Assembly.GetName().Name
        });
        builder.Configuration["Numa:Studio:Path"] = root.FullName;
        builder.Configuration["Numa:Studio:PlaytestBook"] = title ?? "";
        if (expansionReference!=null) builder.Configuration["Numa:Studio:ExpansionReference"]=Path.GetFullPath(expansionReference);
        if (plans!=null) builder.Configuration["Numa:Studio:ResponseRehearsal"]=Path.GetFullPath(plans);
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRazorPages();
        builder.Services.AddMemoryCache();
        builder.Services.AddDistributedMemoryCache();
        builder.Services.AddSession();
        builder.Services.AddSingleton<StudioWorkspace>();
        // Preview reads only a local draft and never opens a database connection.
        builder.Services.AddSingleton(_ => new PostgresReadingStore("Host=127.0.0.1;Port=1;Database=numa_reader_test;Username=numa_reader_app"));
        builder.Services.AddSingleton<IEditionEditorialFiles>(services => editorial ?? services.GetRequiredService<PostgresReadingStore>());
        builder.Services.AddSingleton<PlaytestEdition>();
        if (packs != null)
        {
            builder.Services.AddSingleton(packs);
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<FoleyPackSync>();
            builder.Services.AddSingleton<IModelSettingsRepository>(s => s.GetRequiredService<PostgresReadingStore>());
            builder.Services.AddSingleton<IModelTaskSettings, ModelSettingsCatalog>();
            reader::Numa.Web.Services.SoundAssetEndpoints.AddSoundLibrary(builder.Services);
        }
        app = builder.Build();
        Session = app.Services.GetRequiredService<ISessionStore>()
            .Create("review", TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), () => true, true);
        IApplicationBuilder pipeline = app;
        pipeline.UseRouting().UseEndpoints(endpoints => endpoints.MapRazorPages());
        request = pipeline.Build();
    }

    internal void LoadTitle(IReadOnlyList<StoredEdition> editions) =>
        app.Services.GetRequiredService<PlaytestEdition>().Load(editions);
    internal Task<string> GetAsync(string url, int status = 200) => SendAsync(url, status);

    internal async Task<string> PostEvidenceAsync(string url, string json, string digest, string token, string cookie)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(token), "__RequestVerificationToken");
        form.Add(new StringContent(digest), "digest");
        form.Add(new StringContent(json, Encoding.UTF8, "application/json"), "evidence", "comparison.json");
        return await SendAsync(url, 200, form, cookie);
    }

    internal async Task<string> SendAsync(string url, int status, HttpContent? form = null, string? cookie = null,
        string? range = null)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider, Session = Session };
        var uri = new Uri("https://localhost" + url);
        context.Request.Method = form == null ? "GET" : "POST";
        context.Request.Scheme = uri.Scheme;
        context.Request.Host = new HostString(uri.Host);
        context.Request.Path = uri.AbsolutePath;
        context.Request.QueryString = new QueryString(uri.Query);
        if (range != null) context.Request.Headers.Range = range;
        if (form != null)
        {
            context.Request.Body = await form.ReadAsStreamAsync();
            context.Request.ContentType = form.Headers.ContentType!.ToString();
            context.Request.ContentLength = context.Request.Body.Length;
            context.Request.Headers.Cookie = cookie;
        }
        using var body = new MemoryStream();
        context.Response.Body = body;
        await request(context);
        Headers = context.Response.Headers;
        Check.That(context.Response.StatusCode == status &&
            (status != 200 || context.Response.GetTypedHeaders().CacheControl?.NoStore == true),
            $"private Studio response at {url} should return {status} uncached, got {context.Response.StatusCode}");
        return Encoding.UTF8.GetString(body.ToArray());
    }

    public ValueTask DisposeAsync() => app.DisposeAsync();
}
