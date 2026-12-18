using System.ComponentModel;
using System.Diagnostics;
using Microsoft.AspNetCore.Components.Endpoints;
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
            Stage(6, "Checking the library and saved readings");
            await services.GetRequiredService<PostgresReadingStore>().InitializeCatalogAsync();
            Stage(7, "Loading books and checking editions");
            await services.GetRequiredService<CatalogRefreshService>().RefreshAsync(stoppingToken);
            Stage(8, "Loading reader settings");
            await services.GetRequiredService<ModelSettingsCatalog>().InitializeAsync(stoppingToken);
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
        var bookshelf = new Uri(address, "/bookshelf");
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
            await startup.Ready.WaitAsync(stoppingToken);
            var worker = services.GetRequiredService<T>();
            await worker.StartAsync(stoppingToken);
            if (worker.ExecuteTask is { } running) await running;
        }
    }

    internal static void UseReaderStartup(this WebApplication app)
    {
        var startup = app.Services.GetRequiredService<ReaderStartup>();
        app.Use(async (context, next) =>
        {
            var progress = startup.Current;
            if (context.Request.Path == "/_numa/startup" && HttpMethods.IsGet(context.Request.Method))
            {
                context.Response.Headers.CacheControl = "no-store";
                try
                {
                    await context.Response.WriteAsJsonAsync(progress, context.RequestAborted);
                }
                catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
                {
                    // The splash can time out a poll or close while the host is still preparing.
                }
                return;
            }
            if (progress.Ready)
            {
                await next(context);
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            if (HttpMethods.IsGet(context.Request.Method) &&
                context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>() is not null)
            {
                // Render only the shell. The browser starts the interactive components
                // in this same document once the reader session can be established.
                await new RazorComponentResult<App>(new { InitialProgress = progress }).ExecuteAsync(context);
                return;
            }
            context.Response.Headers.RetryAfter = "2";
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        });
    }
}
