using Microsoft.Extensions.FileProviders;
using Numa.BookStudio;

namespace Numa.Web.Services;

// Both command-line entry points use this generic host. There is no HTTP
// listener, browser session or database launcher. Only the explicit review
// mode registers local model transport.
internal static class ChapterWorkerHost
{
    internal static async Task<int> RunAsync(string[] args,bool reviews=false,CancellationToken token=default)
    {
        var executable=typeof(ChapterWorkerHost).Assembly.GetName().Name;
        var mode=reviews ? "review" : "chapter";
        var usage=$"{executable} --{mode}-worker [--check-configuration | --help]";
        if (args is ["--help"])
        {
            Console.WriteLine(usage);
            if (reviews)
            {
                Console.WriteLine("Run explicitly authorized local reviews from the Numa review queue. Requires Cooperative mode and a configured local route.");
            }
            else Console.WriteLine("Prepare private chapters for confirmed readings using an existing Numa database.");
            Console.WriteLine("--check-configuration validates the settings without connecting. Ctrl+C stops the worker.");
            return 0;
        }
        bool check = args is ["--check-configuration"];
        if (!check && args.Length != 0)
        {
            Console.Error.WriteLine(usage);
            return 2;
        }
        try
        {
            token.ThrowIfCancellationRequested();
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                ApplicationName = executable,
                EnvironmentName = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ??
                    Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"),
                ContentRootPath = Environment.GetEnvironmentVariable("DOTNET_CONTENTROOT") ??
                    Environment.GetEnvironmentVariable("ASPNETCORE_CONTENTROOT")
            });
            var env = builder.Environment;
            var config = builder.Configuration;
            var reviewOptions=reviews ? ReviewWorkers.From(config[ReviewWorkers.ModeKey],
                config.GetValue("Numa:Ai:ReviewWorkers:Parallelism",1)) : null;
            if (reviews && (reviewOptions is not {SubmitOnly:false} ||
                !config.GetValue<bool>("Numa:Ai:LocalModels:Enabled") ||
                config.GetValue<bool?>("Numa:Ai:Enabled")==false))
            {
                Console.Error.WriteLine("Enable Cooperative mode and configure a local writing model for the review worker.");
                return 1;
            }
            var local = env.IsDevelopment() || env.IsEnvironment(NumaLocalConnection.HomeEnvironmentName);
            var connection = env.IsDevelopment() ? NumaLocalConnection.Resolve(config,env.ContentRootPath)
                : config["Numa:Database:ConnectionString"];
            if (!local)
            {
                var problems = PostgresReadingStore.ProductionConfigurationProblems(connection);
                foreach (var problem in problems) Console.Error.WriteLine(problem);
                if (problems.Count != 0) return 1;
            }
            if (string.IsNullOrWhiteSpace(connection))
            {
                Console.Error.WriteLine($"Configure the existing Numa database connection for the {mode} worker.");
                return 1;
            }
            // The constructor validates the dedicated role and database. It
            // opens no connections. The host never owns the store aliases.
            await using var store = new PostgresReadingStore(connection,config);
            if (local && !store.SupportsLocalRecovery)
            {
                Console.Error.WriteLine($"The local {mode} worker requires a loopback Numa development or test database.");
                return 1;
            }

            var services = builder.Services;
            // Suppress framework exception dumps. Only the worker services'
            // fixed warnings with exception type names belong in the console.
            builder.Logging.ClearProviders().AddSimpleConsole();
            services.PostConfigure<LoggerFilterOptions>(options =>
            {
                options.Rules.Clear();
                options.MinLevel = LogLevel.None;
                foreach (var type in new[] { typeof(ChapterPlanning),typeof(ChapterRecovery),typeof(CatalogRefreshService),
                    typeof(ReviewRecovery),typeof(PredictionRefinement) })
                    options.Rules.Add(new(null,type.FullName,LogLevel.Warning,null));
            });
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton(store);
            services.AddSingleton<IReadingStore>(store);
            services.AddSingleton(_ => new BookCatalog());
            services.AddSingleton<IProfileEditionSource>(_ => new ProfileEditions(store,
                local ? new LinkedProfileAuthors(store,config,new LinkedEnvironment(env)) : store,store));
            services.AddSingleton<CatalogRefreshService>();
            services.AddHostedService<InitialCatalog>();
            services.AddHostedService(sp => sp.GetRequiredService<CatalogRefreshService>());
            if (!reviews)
            {
                services.AddSingleton<IChapterWorkStore>(store);
                services.AddSingleton<IChapterPlanStore>(store);
                services.AddSingleton(new ChapterExecutionOptions(External:false,Worker:true));
                services.AddSingleton<ChapterPlanning>();
                services.AddHostedService<ChapterRecovery>();
            }
            else
            {
                services.AddSingleton<IReviewLedger>(store);
                services.AddSingleton(reviewOptions!);
                services.AddSingleton<IAiCreditStore>(store);
                services.AddSingleton<ReadingPredictions>();
                services.AddSingleton<IPersonalPredictionStore>(store);
                services.AddSingleton<IPredictionStore>(store);
                services.AddSingleton<TrainPredictions>(Numa.Learning.PredictionTrainer.RefineAsync);
                services.AddSingleton<Numa.Intelligence.ReadingSeriesForecast>(Numa.Learning.ReadingSeries.Forecast);
                services.AddHostedService<PredictionRefinement>();
                services.AddSingleton<AiCreditAccess>();
                services.AddHostedService<ReadingRetention>();
                services.AddSingleton<IStoryProvider>(new NoHostedRoute());
                services.AddLocalReaderTransport();
                services.AddRoutedStoryWriter(config,development:env.IsDevelopment());
                services.AddHostedService<ReviewRecovery>();
            }
            var host = builder.Build();
            var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
            try
            {
                token.ThrowIfCancellationRequested();
                if (reviews)
                {
                    // Resolve the very same provider that will consume the queue.
                    // An enabled flag alone cannot authorize a missing model alias.
                    await using var scope=host.Services.CreateAsyncScope();
                    if (!ReviewWorkerRoute.Configured(scope.ServiceProvider.GetRequiredService<StoryWriter>()))
                    {
                        Console.Error.WriteLine("Configure a valid local reading model alias and transport for the review worker.");
                        return 1;
                    }
                }
                if (check)
                {
                    Console.WriteLine(reviews ? $"Local review worker configuration passed the static checks. Parallelism {reviewOptions!.Parallelism}." :
                        "Chapter worker configuration passed the static checks.");
                    return 0;
                }
                await host.StartAsync(token);
                await host.WaitForShutdownAsync(token);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested || token.IsCancellationRequested) { }
            finally
            {
                if (host is IAsyncDisposable lifetime) await lifetime.DisposeAsync();
                else host.Dispose();
            }
            return 0;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return 0; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"The {mode} worker failed ({ex.GetType().Name}). Check the Numa configuration and database availability.");
            return 1;
        }
    }

    private sealed class InitialCatalog(PostgresReadingStore store,CatalogRefreshService catalog) : IHostedService
    {
        public async Task StartAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            await store.InitializeCatalogAsync(token);
            await catalog.RefreshAsync(token);
            token.ThrowIfCancellationRequested();
            Console.WriteLine("Worker ready. Press Ctrl+C to stop.");
        }

        public Task StopAsync(CancellationToken token) => Task.CompletedTask;
    }

    private sealed class NoHostedRoute : IStoryProvider
    {
        public bool Enabled=>false;
        public Task<System.Text.Json.JsonElement?> AskAsync(StoryTask task,string instruction,object input,
            int maxTokens,CancellationToken cancellationToken=default) =>
            throw new InvalidOperationException("The review worker cannot submit hosted work.");
    }

    // Linked author files use the reader's content root and environment.
    // No web root or static file service is needed to read the approved roles.
    private sealed class LinkedEnvironment(IHostEnvironment host) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = host.ApplicationName;
        public string EnvironmentName { get; set; } = host.EnvironmentName;
        public string ContentRootPath { get; set; } = host.ContentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = host.ContentRootFileProvider;
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
