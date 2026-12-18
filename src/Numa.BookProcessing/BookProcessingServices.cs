using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Numa.Web.Services;

namespace Numa.BookStudio;

public static class BookProcessingServices
{
    internal const string AnalysisClient = "book-analysis";

    public static IServiceCollection AddPersonalBookProcessing(this IServiceCollection services)
    {
        AddAuthoringClients(services);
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

    private static void AddAuthoringClients(IServiceCollection services)
    {
        services.TryAddSingleton<OpenRouterRequestGate>();
        services.TryAddSingleton<IGeneratedImageCache>(sp => sp.GetRequiredService<PostgresReadingStore>());
        services.AddHttpClient(AnalysisClient, client => client.Timeout = TimeSpan.FromMinutes(3))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddHttpClient<OpenRouterImages>(client => client.Timeout = TimeSpan.FromMinutes(6))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddHttpClient<OllamaActionInterpreter>(client =>
        {
            client.BaseAddress = new Uri("http://127.0.0.1:11434/");
            client.Timeout = TimeSpan.FromSeconds(15);
            client.MaxResponseContentBufferSize = 16*1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
        services.TryAddSingleton<ActionRankingModel>();
        services.TryAddTransient<ILocalActionInterpreter>(sp =>
        {
            var fallback = sp.GetRequiredService<OllamaActionInterpreter>();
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
