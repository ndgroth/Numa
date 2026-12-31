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
            services.AddHttpClient(LlamaMemoryRanker.ClientName, http =>
            {
                LlamaServer.Configure(http,config);
                http.Timeout = TimeSpan.FromSeconds(45);
            }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                { AllowAutoRedirect=false,UseProxy=false,UseCookies=false }).RemoveAllLoggers();
            services.AddSingleton<IStoryMemoryRanker>(sp => new LlamaMemoryRanker(sp.GetRequiredService<IHttpClientFactory>(),
                LlamaServer.Model(config,"SemanticRecall",config["Numa:Ai:SemanticRecall:Model"]??"bge-m3")??"",
                sp.GetRequiredService<ILogger<LlamaMemoryRanker>>(),
                sp.GetService<PostgresReadingStore>()));
        }
        if (writingProvider == null) services.AddScoped<StoryWriter>();
        else services.AddScoped(sp => new StoryWriter(writingProvider(sp), memoryRanker: sp.GetService<IStoryMemoryRanker>()));
    }
}
