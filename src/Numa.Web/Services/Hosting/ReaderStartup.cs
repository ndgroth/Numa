using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;
using Numa.Web.Components;

namespace Numa.Web.Services;

public sealed record StartupProgress(string Instance, int Step, string Message, bool Ready = false, bool Failed = false);

internal sealed class ReaderStartup(IServiceProvider services, IConfiguration configuration,
    IWebHostEnvironment environment, ILogger<ReaderStartup> logger) : BackgroundService
{
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile StartupProgress current = new(Guid.NewGuid().ToString("N"), 1, "Starting Numa");
    internal StartupProgress Current => current;
    internal Task Ready => ready.Task;
    internal bool CanServe => current.Ready && services.GetRequiredService<CatalogRefreshService>().Heartbeat.Fresh;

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
            current = current with { Step = 9, Message = "Opening the reader", Ready = true };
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
    // Let Windows open the default browser independently of the debugger.
    internal static void OpenLocalBookshelf(this WebApplication app)
    {
        var address = app.Urls.Select(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null)
            .OfType<Uri>()
            .Where(uri => uri.IsLoopback && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0)
            .OrderByDescending(uri => uri.Scheme == "https").FirstOrDefault();
        if (address is null) return;
        var bookshelf = new Uri(address, "/");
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
    internal static void AddReaderWorker<T>(this IServiceCollection services) where T : BackgroundService
    {
        services.AddSingleton<T>();
        services.AddHostedService<ReaderWorker<T>>();
    }

    private sealed class ReaderWorker<T>(IServiceProvider services, ReaderStartup startup) : BackgroundService
        where T : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await startup.Ready.WaitAsync(stoppingToken);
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
        var profiles = app.Services.GetService<DeviceProfiles>();
        app.Use(async (HttpContext context, RequestDelegate next) =>
        {
            // Profile selection and credentials precede Blazor. Typing with a
            // remote must not arm the local reader's last-tab shutdown timer.
            if (profiles is not null && (DeviceProfiles.IsEntry(context.Request) || context.Request.Path.StartsWithSegments("/account")))
            {
                if (!startup.Current.Ready && !startup.Current.Failed)
                {
                    try { await startup.Ready.WaitAsync(TimeSpan.FromSeconds(30), context.RequestAborted); }
                    catch (TimeoutException) { /* Fall back to the normal recovery screen. */ }
                }
            }
            else local?.ObserveBrowser(context);
            await ServeAsync(context, next, startup.Current, startup.CanServe, app.Lifetime.ApplicationStopping.IsCancellationRequested);
        });
    }

    internal static async Task ServeAsync(HttpContext context, RequestDelegate next, StartupProgress startup,
        bool canServe, bool stopping)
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

        // Once initialized, leave existing circuits, media and payment callbacks
        // alone. New documents and session cookies must agree with readiness.
        var page = context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>() is not null;
        if (ready || startup.Ready && !page && !path.StartsWithSegments("/_numa/session"))
        {
            await next(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        if (startup.Ready || !page || !HttpMethods.IsGet(context.Request.Method))
        {
            context.Response.Headers.RetryAfter = "2";
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        if (page && HttpMethods.IsGet(context.Request.Method))
        {
            // Only the shell is rendered until the browser can open a session.
            await new RazorComponentResult<App>(new { InitialProgress = progress }).ExecuteAsync(context);
        }
    }
}
