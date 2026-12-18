using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Numa.Web.Components;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReaderStartupChecks
{
    internal static async Task RunAsync()
    {
        // Production mode prevents the test from starting a local cluster.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddSingleton<ReaderStartup>();
        builder.Services.AddSingleton<PostgresReadingStore>(_ => throw new InvalidOperationException("private diagnostic"));
        await using var app = builder.Build();
        app.UseReaderStartup();
        app.Run(_ => throw new InvalidOperationException("A request reached the reader before initialization."));
        var pipeline = ((IApplicationBuilder)app).Build();

        async Task<(int Code, string Body)> Request(string method, string path, bool page = false, CancellationToken aborted = default)
        {
            await using var scope = app.Services.CreateAsyncScope();
            using var body = new MemoryStream();
            var ctx = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            ctx.Request.Scheme = "https";
            ctx.Request.Host = new HostString("localhost");
            ctx.Request.Method = method;
            ctx.Request.Path = path;
            ctx.RequestAborted = aborted;
            ctx.Response.Body = body;
            if (page)
                ctx.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new ComponentTypeMetadata(typeof(App))), "reader"));
            await pipeline(ctx);
            Check.That(ctx.Response.GetTypedHeaders().CacheControl?.NoStore == true, "startup responses cannot outlive this host");
            return (ctx.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
        }

        var cold = await Request("GET", "/bookshelf", page: true);
        Check.That(cold.Code == 200 && cold.Body.Contains("<progress") && cold.Body.Contains("data-starting=\"true\"") &&
            cold.Body.Contains("data-blazor=") && cold.Body.Contains("<!--Blazor:") && !cold.Body.Contains("src=\"/_framework/blazor.web.js"),
            "the first document shows real startup progress without opening a circuit");
        Check.That(cold.Body.Contains("fullscreen.js\"") && cold.Body.Contains("data-fullscreen-toggle"),
            "the startup screen requests full screen and offers a manual toggle before the database is ready");
        Check.That((await Request("POST", "/readings")).Code == 503, "writes wait for a ready reader");
        Check.That((await Request("GET", "/_numa/session")).Code == 503, "reader sessions wait for the database");
        await Request("GET", "/_numa/startup", aborted: new CancellationToken(canceled: true));
        var poll = await Request("GET", "/_numa/startup");
        Check.That(poll.Code == 200 && JsonSerializer.Deserialize<StartupProgress>(poll.Body, JsonSerializerOptions.Web) is { Failed: false },
            "an abandoned progress request leaves the next poll available");
        var startup = app.Services.GetRequiredService<ReaderStartup>();
        await startup.StartAsync(default);
        await startup.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        var failed = await Request("GET", "/_numa/startup");
        var state = JsonSerializer.Deserialize<StartupProgress>(failed.Body, JsonSerializerOptions.Web)!;
        Check.That(state.Failed && !state.Ready && !startup.Ready.IsCompleted && !failed.Body.Contains("private diagnostic"),
            "a failed database check keeps workers blocked and only publishes the failed step");
        Console.WriteLine("Passed early splash, startup isolation and failure reporting checks.");
    }
}
