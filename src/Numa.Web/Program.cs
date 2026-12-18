using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using MudBlazor.Services;
using Numa.BookStudio;
using Numa.Web.Components;
using Numa.Web.Services;

// Authoring speech runs entirely offline, before starting the host or opening
// the catalogue. It never needs a database connection or a provider key.
if (args is ["--prepare-speech", .. var speechArguments])
{
    using var cancellation = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
    var root = NumaLocalConnection.SolutionRoot(AppContext.BaseDirectory);
    Environment.ExitCode = await SpeechPreparation.RunAsync(root, NumaDataPaths.Local(root, "reading-voices"), speechArguments, cancellation.Token);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var command = args.FirstOrDefault() is "--create-administrator" or "--import-books" or "--store-editorial" or "--publish-book";
using var journal = !command && builder.Environment.IsDevelopment() &&
    builder.Configuration["Numa:Diagnostics:Directory"] is { Length: > 0 } directory
    ? new ReadingJournalLog(directory) : null;
try
{
    journal?.Write("host-start", new { });
    await RunReaderAsync(args, builder, journal, command);
}
catch (Exception error)
{
    journal?.Write("host-error", ReadingJournalLog.Describe(error));
    throw;
}

static async Task RunReaderAsync(string[] args, WebApplicationBuilder builder, ReadingJournalLog? journal, bool maintenance)
{
    if (journal is not null)
    {
        builder.Services.AddSingleton(journal);
        builder.Logging.AddProvider(journal);
    }
    if (builder.Configuration["Numa:ReaderCookieApplication"] is { Length: > 0 } readerCookieApplication)
        builder.Services.AddDataProtection().SetApplicationName(readerCookieApplication);
    builder.Services.AddSingleton<ReaderStartup>();
    if (maintenance)
        await LocalDevelopmentDatabase.ConfigureAsync(builder.Configuration, builder.Environment);
    else
        builder.Services.AddHostedService(sp => sp.GetRequiredService<ReaderStartup>());
    builder.Services.AddRazorComponents().AddInteractiveServerComponents();
    builder.Services.AddMudServices();
    builder.Services.AddRateLimiter(options =>
    {
        options.OnRejected = (context, _) =>
        {
            if (context.HttpContext.Request.Path == "/feedback") context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return ValueTask.CompletedTask;
        };
        options.AddPolicy("account", context =>
            System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(15), QueueLimit = 0 }));
        options.AddPolicy("feedback", context =>
            System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 8, Window = TimeSpan.FromMinutes(15), QueueLimit = 0 }));
        options.AddFixedWindowLimiter("reading-diagnostics", options =>
        {
            options.PermitLimit = 120;
            options.Window = TimeSpan.FromMinutes(1);
            options.QueueLimit = 0;
        });
    });
    builder.Services.AddNumaReader(builder.Configuration, builder.Environment);
    builder.Services.AddPersonalBookProcessing();
    builder.Services.AddScoped<UploadService>();
    builder.Services.AddSingleton<StripeMarketplace>();
    if (builder.Configuration.GetValue("Numa:Uploads:WorkerEnabled", true))
        builder.Services.AddReaderWorker<UploadProcessor>();
    builder.Services.AddReaderWorker<FeedbackMailWorker>();

    var app = builder.Build();
    if (maintenance)
    {
        await using (app)
            await RunMaintenanceAsync(app, args);
        return;
    }

    app.UseApplicationImages();
    app.UseReaderStartup();
    if (journal is not null)
    {
        app.UseReadingDiagnostics();
        app.MapReadingDiagnostics(journal);
        app.Lifetime.ApplicationStopping.Register(() => journal.Write("host-stop", new { }));
    }
    app.UseNumaReader();
    app.UseRateLimiter();
    app.UseAntiforgery();
    app.MapStaticAssets().ShortCircuit();
    app.MapNumaAssets();
    app.MapSoundLibrary();
    app.MapAccountEndpoints();
    app.MapPersonalUploads();
    app.MapPayments();
    app.MapExperienceFeedback();
    app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
    if (app.Environment.IsDevelopment() && OperatingSystem.IsWindows() && app.Configuration.GetValue<bool>("Numa:OpenBookshelf"))
        app.Lifetime.ApplicationStarted.Register(() => app.OpenLocalBookshelf());
    await app.RunAsync();
}

static async Task RunMaintenanceAsync(WebApplication app, string[] args)
{
    var store = app.Services.GetRequiredService<PostgresReadingStore>();
    if (args is ["--create-administrator", var email])
    {
        await AdministratorSetup.CreateAsync(app.Services,app.Environment,email);
        return;
    }
    await store.InitializeCatalogAsync();
    if (args is ["--import-books", var packages])
    {
        await store.ImportCatalogAsync(Path.GetFullPath(packages));
        Console.WriteLine("Book packages imported into the Numa database.");
        return;
    }
    if (args is ["--store-editorial", var editionFolder, var sourceRoot])
    {
        await store.ImportEditorialAsync(Path.GetFullPath(editionFolder),Path.GetFullPath(sourceRoot));
        Console.WriteLine("Editorial source snapshot stored in the Numa database.");
        return;
    }
    if (args.Length == 2 && args[0] == "--publish-book")
    {
        await store.PublishEditionAsync(Path.GetFullPath(args[1]));
        Console.WriteLine("Book edition published to the Numa database.");
        return;
    }
    throw new ArgumentException("Invalid arguments for the requested reader command.");
}
