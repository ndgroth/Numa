using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static class BookProcessingServices
{
    internal const string AnalysisClient = "book-analysis";

    public static void AddRoutedStoryWriter(this IServiceCollection services, IConfiguration config,
        bool development, bool studio = false)
    {
        var proxy=!studio && config[InferenceEndpoint.Prefix+"Port"]!=null;
        var optedIn=!studio && (proxy || ReviewWorkers.From(config[ReviewWorkers.ModeKey],1)!=null);
        var localEnabled=development || optedIn;
        if (localEnabled) LlamaTextClient.RequireManagedRoute(config);
        if (localEnabled) services.TryAddSingleton<LlamaTextClient>();
        if (proxy)
        {
            _=InferenceEndpoint.Settings(config);
            if (!config.GetValue<bool>(LlamaTextClient.Section+"Enabled") ||
                LlamaTextClient.ValidModel(config[LlamaTextClient.Section+"Reader"])==null)
                throw new InvalidOperationException("Set an explicit local reader alias for the inference service.");
            services.AddHttpClient(InferenceGateway.ClientName).ConfigurePrimaryHttpMessageHandler(
                ()=>new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false,UseCookies=false}).RemoveAllLoggers();
            services.TryAddSingleton<InferenceGateway>();
            services.TryAddSingleton<IInferenceCapacity>(sp=>sp.GetRequiredService<InferenceGateway>());
        }
        else if (localEnabled && !studio && config.GetValue<bool>(LlamaTextClient.Section+"Enabled") &&
            config.GetValue<bool?>("Numa:Ai:Enabled")!=false &&
            LlamaTextClient.ValidModel(LlamaServer.Model(config,"Reader",config[LlamaTextClient.Section+"Reader"]))!=null)
            services.TryAddSingleton<IInferenceCapacity>(sp => sp.GetRequiredService<LlamaTextClient>());
        services.AddStoryWriter(config, development, sp =>
        {
            var hosted = sp.GetRequiredService<IStoryProvider>();
            if (!localEnabled || sp.GetService<LlamaTextClient>() is not { } local ||
                !local.Configured(studio ? LocalTextTask.Draft : LocalTextTask.Reader)) return hosted;
            return new LlamaWritingProvider(local, hosted, studio, sp.GetService<AiCreditAccess>(),
                proxy ? sp.GetRequiredService<InferenceGateway>() : null,explicitOnly:!development);
        });
    }

    public static IServiceCollection AddPersonalBookProcessing(this IServiceCollection services)
    {
        AddAuthoringClients(services);
        services.TryAddSingleton<SpeechReview>();
        services.AddKeyedTransient<IStoryProvider>(AnalysisClient, (sp, _) => CreateAuthoringProvider(sp));
        services.AddSingleton(sp => new StudioWorkspace(sp.GetRequiredService<IConfiguration>(), sp,
            sp.GetRequiredService<IHostApplicationLifetime>(), personal: true));
        return services;
    }

    public static IServiceCollection AddStudioBookProcessing(this IServiceCollection services)
    {
        AddAuthoringClients(services);
        services.TryAddSingleton<SpeechReview>();
        services.AddTransient<IStoryProvider>(CreateAuthoringProvider);
        services.AddSingleton<StudioWorkspace>();
        return services;
    }

    public static void AddLocalReaderTransport(this IServiceCollection services)
    {
        services.AddHttpClient(LlamaProfileReader.ClientName, (sp,client) =>
        {
            LlamaServer.Configure(client,sp.GetRequiredService<IConfiguration>());
            client.Timeout = TimeSpan.FromSeconds(55);
            client.MaxResponseContentBufferSize = 48 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            { AllowAutoRedirect = false, UseProxy = false, UseCookies=false });
    }

    private static void AddAuthoringClients(IServiceCollection services)
    {
        services.TryAddSingleton<OpenRouterRequestGate>();
        services.TryAddSingleton<IGeneratedImageCache>(sp => sp.GetRequiredService<PostgresReadingStore>());
        services.AddHttpClient(AnalysisClient, client => client.Timeout = TimeSpan.FromMinutes(3))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddHttpClient<OpenRouterImages>(client => client.Timeout = TimeSpan.FromMinutes(6))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddLocalReaderTransport();
        services.TryAddSingleton<LlamaProfileReader>();
        services.AddHttpClient(nameof(LlamaActionInterpreter), (sp,client) =>
        {
            LlamaServer.Configure(client,sp.GetRequiredService<IConfiguration>());
            client.Timeout = TimeSpan.FromSeconds(15);
            client.MaxResponseContentBufferSize = 16*1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies=false })
            .AddTypedClient((http, sp) => new LlamaActionInterpreter(http, sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<IHostEnvironment>()));
        services.TryAddSingleton<ActionRankingModel>();
        services.TryAddTransient<ILocalActionInterpreter>(sp =>
        {
            var fallback = sp.GetRequiredService<LlamaActionInterpreter>();
            return sp.GetRequiredService<ActionRankingModel>().Scorer is { } scorer
                ? new RankedActionInterpreter(scorer, fallback)
                : fallback;
        });
        services.AddTransient<StudioIllustrator>();
    }

    private static OpenRouterClient CreateAuthoringProvider(IServiceProvider services)
    {
        var config = new ConfigurationBuilder().AddConfiguration(services.GetRequiredService<IConfiguration>())
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Numa:Ai:Enabled"] = "true",
                ["Numa:Ai:Expansion:Enabled"] = "false",
                ["Numa:Ai:TimeoutSeconds"] = "120"
            }).Build();
        return new OpenRouterClient(services.GetRequiredService<IHttpClientFactory>().CreateClient(AnalysisClient), config,
            services.GetRequiredService<IModelTaskSettings>(), services.GetRequiredService<ILogger<OpenRouterClient>>(),
            services.GetRequiredService<OpenRouterRequestGate>(),services.GetService<AiCreditAccess>(),services.GetService<IAiCreditStore>());
    }
}

internal sealed class ActionRankingModel(IConfiguration config, ILogger<ActionRankingModel> logger)
{
    internal ActionScoring? Scorer { get; } = Load(config, logger);

    private static ActionScoring? Load(IConfiguration config, ILogger logger) =>
        LinearModel.Load(config, logger, "Numa:Ai:LocalInterpretation:RankingModelPath", ActionScoring.ModelTask,
            ActionScoring.Dimensions) is { } model
            ? new(features => model.Score(features), model.MinimumScore, model.MinimumLead)
            : null;
}
