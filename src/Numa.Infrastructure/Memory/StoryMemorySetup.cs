using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Numa.Web.Services;

public static class StoryMemorySetup
{
    public static void AddStoryWriter(this IServiceCollection services, IConfiguration config, bool development,
        Func<IServiceProvider, IStoryProvider>? writingProvider = null)
    {
        if (config.GetValue<bool?>("Numa:Ai:SemanticRecall:Enabled") ??
            (development && config.GetValue<bool>("Numa:Ai:Enabled")))
        {
            services.AddHttpClient(OllamaMemoryRanker.ClientName, http =>
            {
                http.BaseAddress = new Uri("http://127.0.0.1:11434");
                http.Timeout = TimeSpan.FromSeconds(15);
            }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
            services.AddSingleton<IStoryMemoryRanker>(sp => new OllamaMemoryRanker(sp.GetRequiredService<IHttpClientFactory>(),
                config["Numa:Ai:SemanticRecall:Model"] ?? "bge-m3", sp.GetRequiredService<ILogger<OllamaMemoryRanker>>(),
                sp.GetService<PostgresReadingStore>()));
        }
        if (writingProvider == null) services.AddScoped<StoryWriter>();
        else services.AddScoped(sp => new StoryWriter(writingProvider(sp), memoryRanker: sp.GetService<IStoryMemoryRanker>()));
    }
}
