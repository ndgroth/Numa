using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;
using Numa.Web.Components;

namespace Numa.Web.Services;

public sealed record StartupProgress(string Instance, int Step, string Message, bool Ready = false,
    bool Failed = false, bool AccountsReady = false);

internal sealed class ReaderStartup(IServiceProvider services, IConfiguration configuration,
    IWebHostEnvironment environment, ILogger<ReaderStartup> logger, DeviceProfiles? profiles = null) : BackgroundService
{
    private readonly TaskCompletionSource accounts = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource firstPoll = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile StartupProgress current = new(Guid.NewGuid().ToString("N"), 1, "Starting Numa");
    internal StartupProgress Current => current;
    internal bool SignInFirst { get; } = profiles is not null;
    internal Task AccountsReady => accounts.Task;
    internal Task Ready => ready.Task;
    internal bool CanServe => current.Ready && services.GetRequiredService<CatalogRefreshService>().Heartbeat.Fresh;

    internal void RequestReader() => requested.TrySetResult();
    internal void BrowserStarted() => firstPoll.TrySetResult();

    internal async Task<bool> EnsureReaderAsync(CancellationToken token)
    {
        if (!current.Ready && ExecuteTask is { } loading)
        {
            RequestReader();
            // The hosted task also ends on failure. A request must never wait
            // indefinitely for workers that cannot be started.
            await loading.WaitAsync(token);
        }
        return current.Ready;
    }

    // Only local profile launches wait for the first reader. Hosted replicas
    // must still become healthy without a browser or a signed-in user.
    internal Task OpenProfilesAsync(CancellationToken token)
    {
        current = current with { AccountsReady = true, Message = "Opening profiles" };
        accounts.TrySetResult();
        return environment.IsDevelopment() ? requested.Task.WaitAsync(token) : Task.CompletedTask;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var journal = services.GetService<ReadingJournalLog>();
        void Stage(int step, string message)
        {
            stoppingToken.ThrowIfCancellationRequested();
            current = current with { Step = step, Message = message };
            journal?.Write("startup-stage", new { step, message });
        }

        try
        {
            // F5 opens its own window once Kestrel is listening. Give that
            // document the first chance to play the theme. A missing window
            // or broken script must never prevent the database from starting.
            if (environment.IsDevelopment() && OperatingSystem.IsWindows() &&
                configuration.GetValue<bool>("Numa:OpenBookshelf") &&
                services.GetService<BrowsingMusic>()?.Source is not null)
            {
                try { await firstPoll.Task.WaitAsync(TimeSpan.FromSeconds(4), stoppingToken); }
                catch (TimeoutException) { }
            }
            if (environment.IsProduction())
            {
                Stage(1, "Checking reader sessions");
                var sessions = services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Numa.Startup.v1");
                if (sessions.Unprotect(sessions.Protect(current.Instance)) != current.Instance)
                    throw new InvalidOperationException("The reader could not restore a protected session.");
            }
            Stage(2, "Checking the library database");
            await LocalDevelopmentDatabase.ConfigureAsync(configuration, environment, stoppingToken, stage =>
            {
                switch (stage)
                {
                    case LocalDatabaseStage.Connect: Stage(3, "Connecting to the database"); break;
                    case LocalDatabaseStage.Access: Stage(4, "Checking library access"); break;
                    case LocalDatabaseStage.Memory: Stage(5, "Preparing story memory"); break;
                }
            });
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    if (SignInFirst && !current.AccountsReady)
                    {
                        Stage(6, "Checking reader accounts");
                        await services.GetRequiredService<PostgresReadingStore>().InitializeAccountsAsync(stoppingToken);
                        journal?.Write("accounts-ready", new { });
                        await OpenProfilesAsync(stoppingToken);
                    }
                    Stage(6, "Checking the library and saved readings");
                    await services.GetRequiredService<PostgresReadingStore>().InitializeCatalogAsync(stoppingToken);
                    Stage(7, "Loading books and checking editions");
                    await services.GetRequiredService<CatalogRefreshService>().RefreshAsync(stoppingToken);
                    Stage(8, "Loading reader settings");
                    await services.GetRequiredService<ModelSettingsCatalog>().InitializeAsync(stoppingToken);
                    break;
                }
                catch (Exception error) when (attempt < 3 && error is DbException { IsTransient: true } or TimeoutException)
                {
                    logger.LogWarning("Temporary database failure at {Stage}. Retrying reader startup.", current.Message);
                    await Task.Delay(TimeSpan.FromSeconds(1 << attempt), stoppingToken);
                }
            }
            stoppingToken.ThrowIfCancellationRequested();
            current = current with { Step = 9, Message = "Opening the reader", AccountsReady = true, Ready = true };
            accounts.TrySetResult();
            ready.TrySetResult();
            journal?.HostReady();
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            current = current with { Failed = true };
            logger.LogError(error, "Reader startup failed at {Stage}", current.Message);
            journal?.Write("host-error", ReadingJournalLog.Describe(error));
        }
    }
}

internal static class ReaderStartupExtensions
{
    // Keep the audio element outside the documents replaced by native sign-in
    // and profile changes. Only the dedicated local window uses this host.
    private const string DesktopPath = "/_numa/desktop";
    private const string Desktop = """
        <!doctype html>
        <html lang="en"><head>
        <meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Numa</title><link rel="icon" href="/images/corporate/numa-symbol.svg">
        <style>body{margin:0;background:#000}iframe{display:block;width:100%;height:100dvh;border:0}</style>
        </head><body>
        <audio data-browsing-track preload="none"></audio>
        <iframe data-numa-reader title="Numa reader" src="/" allow="autoplay; fullscreen"></iframe>
        <script src="/reader-window.js"></script>
        </body></html>
        """;

    // Browser full screen survives the document changes at sign-in. The
    // dedicated profile keeps these switches independent of other Edge windows.
    internal static ProcessStartInfo FullscreenWindow(string edge, string local, Uri bookshelf) => new(edge)
    {
        UseShellExecute = false,
        ArgumentList =
        {
            "--user-data-dir=" + Path.Combine(local, "Numa", "Reader"),
            "--no-first-run", "--no-default-browser-check", "--disable-background-mode",
            "--autoplay-policy=no-user-gesture-required",
            "--new-window", "--start-fullscreen", bookshelf.AbsoluteUri
        }
    };

    internal static void OpenLocalBookshelf(this WebApplication app)
    {
        var address = app.Urls.Select(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null)
            .OfType<Uri>()
            .Where(uri => uri.IsLoopback && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0)
            .OrderByDescending(uri => uri.Scheme == "https").FirstOrDefault();
        if (address is null) return;
        var bookshelf = new Uri(address, "/");
        if (app.Configuration.GetValue<bool>("Numa:StartFullscreen"))
        {
            var edge = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
                .Select(folder => Environment.GetFolderPath(folder)).Where(Path.IsPathFullyQualified)
                .Select(folder => Path.Combine(folder, "Microsoft", "Edge", "Application", "msedge.exe"))
                .FirstOrDefault(File.Exists);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (edge is not null && Path.IsPathFullyQualified(local))
            {
                try
                {
                    var destination = app.Services.GetService<BrowsingMusic>()?.Source is null
                        ? bookshelf : new Uri(address, DesktopPath);
                    using var window = Process.Start(FullscreenWindow(edge, local, destination));
                    if (window is not null) return;
                }
                catch (Exception error) when (error is Win32Exception or InvalidOperationException)
                {
                    app.Logger.LogWarning(error, "Could not start a full-screen window. Opening the default browser.");
                }
            }
        }
        try
        {
            Process.Start(new ProcessStartInfo(bookshelf.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            app.Logger.LogWarning(error, "Open {Bookshelf} manually in your browser", bookshelf);
        }
    }

    // Hosted services are constructed before Kestrel listens. Resolve database
    // consumers only once the launcher has supplied the connection and schema.
    internal static void AddReaderWorker<T>(this IServiceCollection services, bool forSignIn = false) where T : BackgroundService
    {
        services.AddSingleton<T>();
        services.AddHostedService(sp =>
        {
            var startup = sp.GetRequiredService<ReaderStartup>();
            return new ReaderWorker<T>(sp, forSignIn ? startup.AccountsReady : startup.Ready);
        });
    }

    private sealed class ReaderWorker<T>(IServiceProvider services, Task ready) : BackgroundService
        where T : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await ready.WaitAsync(stoppingToken);
                if (stoppingToken.IsCancellationRequested) return;
                var worker = services.GetRequiredService<T>();
                await worker.StartAsync(stoppingToken);
                if (worker.ExecuteTask is { } running) await running;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // The host can stop during startup or while a worker is doing I/O.
            }
        }
    }

    internal static void UseReaderStartup(this WebApplication app)
    {
        var startup = app.Services.GetRequiredService<ReaderStartup>();
        var local = app.Services.GetService<LocalReaderLifetime>();
        app.Use(async (HttpContext context, RequestDelegate next) =>
        {
            local?.ObserveBrowser(context);
            if (context.Request.Path == DesktopPath && HttpMethods.IsGet(context.Request.Method) &&
                app.Environment.IsDevelopment() && ReadingDiagnostics.IsLocal(context))
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers.XFrameOptions = "DENY";
                await Results.Content(Desktop, "text/html; charset=utf-8").ExecuteAsync(context);
                return;
            }
            if (context.Request.Path == "/_numa/startup" && HttpMethods.IsGet(context.Request.Method))
                startup.BrowserStarted();
            if (context.Request.Path=="/health/ready" && startup.Current.AccountsReady &&
                context.Connection.RemoteIpAddress is {} peer && System.Net.IPAddress.IsLoopback(peer) &&
                !app.Environment.IsProduction() && app.Services.GetService<ReadingPredictions>() is {} learning)
                context.Response.Headers["X-Numa-Learning"]=learning.WorkerStatus;
            await ServeAsync(context, next, startup.Current, startup.CanServe,
                app.Lifetime.ApplicationStopping.IsCancellationRequested, startup.SignInFirst);
        });
    }

    internal static bool IsReaderPage(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>() is not null;

    internal static Task ShowSplashAsync(HttpContext context, StartupProgress progress)
    {
        context.Response.Headers.CacheControl = "no-store";
        return new RazorComponentResult<App>(new { InitialProgress = progress }).ExecuteAsync(context);
    }

    internal static async Task ServeAsync(HttpContext context, RequestDelegate next, StartupProgress startup,
        bool canServe, bool stopping, bool signInFirst = false)
    {
        var path = context.Request.Path;
        var ready = startup.Ready && canServe && !stopping;
        if (ReaderHosting.IsProbe(path))
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                context.Response.Headers.Allow = "GET, HEAD";
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
            }
            var available = path == "/health/live" ? !startup.Failed : ready;
            context.Response.StatusCode = available ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;
            return;
        }

        var progress = startup.Ready && !ready ? startup with
        {
            Ready = false, Step = 8,
            Message = stopping ? "Waiting for a reader to become available" : "Waiting for the library to reconnect"
        } : startup;
        if (path == "/_numa/startup" && HttpMethods.IsGet(context.Request.Method))
        {
            context.Response.Headers.CacheControl = "no-store";
            try
            {
                await context.Response.WriteAsJsonAsync(progress, context.RequestAborted);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                // A poll can time out or close before the host is ready.
            }
            return;
        }

        // Authentication decides between the profile picker and a signed-in
        // startup shell. Circuit, media and session requests still need books.
        var account = signInFirst && (DeviceProfiles.IsEntry(context.Request) || path.StartsWithSegments("/account"));
        var page = IsReaderPage(context) || account && HttpMethods.IsGet(context.Request.Method);
        var document = page && HttpMethods.IsGet(context.Request.Method);
        var signIn = signInFirst && startup is { AccountsReady: true, Ready: false, Failed: false } &&
            !stopping && (account || document);

        // Once initialized, leave existing circuits, media and payment callbacks
        // alone. New documents and session cookies must agree with readiness.
        if (ready || signIn || startup.Ready && !page && !path.StartsWithSegments("/_numa/session"))
        {
            await next(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        if (startup.Ready || !document)
        {
            context.Response.Headers.RetryAfter = "2";
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        if (document) await ShowSplashAsync(context, progress);
    }
}
