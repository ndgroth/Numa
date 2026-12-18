using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Numa.BookStudio;
using Numa.Web.Services;

var builder = WebApplication.CreateBuilder(args);
// Both local hosts run under the same Windows account. Read the reader's existing
// ticket for catalogue administration. Only the reader issues or refreshes it.
var readerRoot = Path.Combine(NumaLocalConnection.SolutionRoot(builder.Environment.ContentRootPath),"src","Numa.Web");
builder.Services.AddDataProtection().SetApplicationName(builder.Configuration["Numa:ReaderCookieApplication"] is { Length: > 0 } readerCookieApplication
    ? readerCookieApplication
    : Path.TrimEndingDirectorySeparator(readerRoot) + Path.DirectorySeparatorChar);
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
builder.Services.AddStoryWriter(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddSingleton<PlaytestEdition>();
builder.Services.AddSingleton<SoundDirector>();
builder.Services.AddSoundLibrary();
var app = builder.Build();
try
{
    await LocalDevelopmentDatabase.ConfigureAsync(builder.Configuration, builder.Environment);
    await app.Services.GetRequiredService<ModelSettingsCatalog>().InitializeAsync();
    var playtest = app.Services.GetRequiredService<PlaytestEdition>();
    if (playtest.BookId is { } bookId)
    {
        var store = app.Services.GetRequiredService<PostgresReadingStore>();
        await store.InitializeCatalogAsync();
        playtest.Load(await store.LoadTitleAsync(bookId));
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
app.MapGet("/character-profile.js", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "character-profile.js"), "text/javascript"));
app.MapGet("/reading-status.css", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "reading-status.css"), "text/css"));
app.MapGet("/reading-status.js", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "reading-status.js"), "text/javascript"));
app.UseSession();
app.MapSoundLibrary();
app.MapRazorPages();
await app.Services.GetRequiredService<StudioWorkspace>().ResumeUploadsAsync(app.Lifetime.ApplicationStopping);
await app.RunAsync();
