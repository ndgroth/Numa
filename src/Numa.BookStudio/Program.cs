using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Numa.BookStudio;
using Numa.Web.Services;

// A published desktop launch may inherit the launcher's working directory.
// Resolve its settings and static files from the installation in that case.
var installed = File.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot", "sounds.css"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = installed && args.Length == 0 &&
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_CONTENTROOT")) &&
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOTNET_CONTENTROOT"))
        ? AppContext.BaseDirectory : null
});
// Both local hosts run under the same Windows account. Read the reader's existing
// ticket for catalogue administration. Only the reader issues or refreshes it.
var solution = NumaLocalConnection.FindSolutionRoot(builder.Environment.ContentRootPath);
var readerRoot = solution is null ? Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "Numa.Web"))
    : Path.Combine(solution,"src","Numa.Web");
var protection = builder.Services.AddDataProtection().SetApplicationName(builder.Configuration["Numa:ReaderCookieApplication"] is { Length: > 0 } readerCookieApplication
    ? readerCookieApplication
    : Path.TrimEndingDirectorySeparator(readerRoot) + Path.DirectorySeparatorChar);
// A restricted Windows development process may lack a writable user profile.
// Keep its Studio sessions separate from the normal reader's key ring.
if (OperatingSystem.IsWindows() && builder.Environment.IsDevelopment() && solution != null &&
    builder.Configuration.GetValue<bool>("Numa:Studio:LocalProfile"))
{
    protection.PersistKeysToFileSystem(Directory.CreateDirectory(Path.Combine(solution, "local", "studio-profile")))
        .ProtectKeysWithDpapi();
}
builder.Services.AddAntiforgery(options => options.Cookie.Name = "numa.studio.antiforgery");
builder.Services.AddAuthentication("Numa.Reader").AddCookie("Numa.Reader", options =>
{
    options.Cookie.Name = "numa.reader";
    options.SlidingExpiration = false;
    options.Events.OnValidatePrincipal = context =>
    {
        // Opening the reader can issue a browser-profile cookie while a Studio
        // form is open. Only an account has a Studio identity.
        if (context.Principal?.HasClaim("numa.account", "true") != true)
            context.RejectPrincipal();
        return Task.CompletedTask;
    };
});
if (builder.Configuration["urls"] is null) builder.WebHost.UseUrls("http://127.0.0.1:5094");
const long uploadLimit = BookProjectFiles.MaximumZipBytes + 1024 * 1024 +
    Numa.Core.StoryRecording.MaximumTotalBytes + ApprovedArtwork.MaximumUploadBytes + CastPackage.MaximumUploadBytes;
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = uploadLimit);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = uploadLimit);
builder.Services.AddRazorPages();
builder.Services.AddSingleton(new TeaserWorkspace(NumaDataPaths.Root(builder.Environment.ContentRootPath, builder.Configuration)));
builder.Services.AddHttpClient<OpenRouterVideos>(client =>
{
    client.Timeout = TimeSpan.FromMinutes(3);
    client.MaxResponseContentBufferSize = 128 * 1024 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options => options.IdleTimeout = TimeSpan.FromHours(2));
builder.Services.AddSingleton(sp => new PostgresReadingStore(
    NumaLocalConnection.Resolve(builder.Configuration, builder.Environment.ContentRootPath), builder.Configuration));
builder.Services.AddSingleton<IEditionEditorialFiles>(sp => sp.GetRequiredService<PostgresReadingStore>());
builder.Services.AddSingleton<IModelSettingsRepository>(sp => sp.GetRequiredService<PostgresReadingStore>());
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ModelSettingsCatalog>();
builder.Services.AddSingleton<IModelTaskSettings>(sp => sp.GetRequiredService<ModelSettingsCatalog>());
builder.Services.AddStudioBookProcessing();
builder.Services.AddRoutedStoryWriter(builder.Configuration, builder.Environment.IsDevelopment(), studio: true);
builder.Services.AddSingleton<PlaytestEdition>();
builder.Services.AddSingleton<SoundDirector>();
builder.Services.AddSoundLibrary();
builder.Services.AddSingleton(_ => new Numa.Foley.FoleyPackIndex(solution is null
    ? NumaDataPaths.Local(builder.Environment.ContentRootPath, "foley-cache", builder.Configuration)
    : Path.Combine(solution, "local", "foley-cache")));
builder.Services.AddSingleton<FoleyPackSync>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<FoleyPackSync>());
var app = builder.Build();
if (args is ["--sync-foley-packs"])
{
    // Use the existing database without launching the site or initializing
    // an editorial book, a reading, or any render services.
    await using (app)
    {
        var sync = app.Services.GetRequiredService<FoleyPackSync>();
        await sync.SyncAsync(app.Lifetime.ApplicationStopping);
        Console.WriteLine(sync.Status);
    }
    return;
}
try
{
    await LocalDevelopmentDatabase.ConfigureAsync(builder.Configuration, builder.Environment);
    await app.Services.GetRequiredService<ModelSettingsCatalog>().InitializeAsync();
    var playtest = app.Services.GetRequiredService<PlaytestEdition>();
    if (playtest.BookId is not null)
    {
        var store = app.Services.GetRequiredService<PostgresReadingStore>();
        await store.InitializeCatalogAsync();
        await playtest.RefreshAsync(store,app.Lifetime.ApplicationStopping);
    }
}
catch (Exception ex) when (ex is IOException or System.Data.Common.DbException or InvalidOperationException or System.ComponentModel.Win32Exception)
{
    // Local source and draft tools remain available. The next provider request retries the database.
    app.Logger.LogWarning("Model settings could not be loaded at startup. Book Studio will retry on the next generation request.");
}
app.Use(async (ctx, next) =>
{
    if (ctx.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address) ||
        ctx.Request.Host.Host is not ("127.0.0.1" or "localhost" or "[::1]"))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    await next();
});
app.UseStaticFiles();
app.UseAuthentication();
app.UseApplicationImages();
app.MapGet("/dialogue.css", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "dialogue.css"), "text/css"));
app.MapGet("/cinematic.css", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "cinematic.css"), "text/css"));
app.MapGet("/coverage.css", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "coverage.css"), "text/css"));
app.MapGet("/dialogs.js", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "dialogs.js"), "text/javascript"));
app.MapGet("/character-profile.js", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "character-profile.js"), "text/javascript"));
app.MapGet("/reading-status.css", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "reading-status.css"), "text/css"));
app.MapGet("/reading-status.js", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "reading-status.js"), "text/javascript"));
app.UseSession();
app.Use(async (ctx,next) =>
{
    var playtest = ctx.RequestServices.GetRequiredService<PlaytestEdition>();
    var request = ctx.Request;
    if (playtest.BookId is { } title && !request.Query.ContainsKey("handler") &&
        (request.Path == "/" || request.Path.StartsWithSegments($"/manuscripts/{title}")))
    {
        try { await playtest.RefreshAsync(ctx.RequestServices.GetRequiredService<PostgresReadingStore>(),ctx.RequestAborted); }
        catch (Exception ex) when (ex is IOException or System.Data.Common.DbException or InvalidOperationException or TimeoutException)
        {
            app.Logger.LogWarning("Could not check the current playtest edition. Studio will retry on the next visit.");
        }
    }
    await next();
});
app.MapSoundLibrary(studio:true,playtest:()=>app.Services.GetRequiredService<PlaytestEdition>().Current);
app.MapRazorPages();
await app.Services.GetRequiredService<StudioWorkspace>().ResumeUploadsAsync(app.Lifetime.ApplicationStopping);
await app.RunAsync();
