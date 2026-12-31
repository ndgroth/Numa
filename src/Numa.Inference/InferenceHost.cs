using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Inference;

internal static class InferenceHost
{
    internal const int MaximumBody=128*1024;
    internal const string AudienceHeader="X-Numa-Audience";

    // The test transport replaces only the downstream local HTTP client.
    // Authentication, request handling and scheduling use the same host.
    internal static WebApplication Create(IConfiguration config,IHttpClientFactory? testTransport=null)
    {
        var (port,key)=InferenceEndpoint.Settings(config);
        var expected=SHA256.HashData(Encoding.UTF8.GetBytes("Bearer "+key));
        var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ApplicationName=typeof(InferenceHost).Assembly.GetName().Name,
            EnvironmentName=Environments.Production,
            ContentRootPath=AppContext.BaseDirectory,
            Args=[]
        });
        builder.Logging.ClearProviders();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(config.AsEnumerable().Where(e=>
            e.Key.StartsWith(LlamaTextClient.Section,StringComparison.OrdinalIgnoreCase) ||
            e.Key.Equals("Numa:Data:Path",StringComparison.OrdinalIgnoreCase) ||
            e.Key.Equals("Numa:Ai:Enabled",StringComparison.OrdinalIgnoreCase)));
        // The listener has no wildcard address, command-line URLs or
        // configuration-defined extra endpoints. Tests use an ephemeral port.
        builder.WebHost.PreferHostingUrls(false);
        builder.WebHost.ConfigureKestrel(server=>
        {
            server.AddServerHeader=false;
            server.Limits.MaxRequestBodySize=MaximumBody;
            server.Limits.MaxConcurrentConnections=640;
            server.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(10);
            server.Limits.KeepAliveTimeout=TimeSpan.FromSeconds(30);
            server.Listen(IPAddress.Loopback,testTransport==null ? port : 0,
                listener=>listener.Protocols=HttpProtocols.Http1);
        });

        var settings=builder.Configuration;
        LlamaTextClient.RequireManagedRoute(settings);
        var alias=LlamaServer.Model(settings,"Reader",settings[LlamaTextClient.Section+"Reader"]?.Trim());
        if (!settings.GetValue<bool>(LlamaTextClient.Section+"Enabled") ||
            settings.GetValue<bool?>("Numa:Ai:Enabled")==false ||
            LlamaTextClient.ValidModel(alias)==null)
            throw new InvalidOperationException("The managed llama.cpp reader configuration is invalid.");
        // The gateway key must never be copied into a backend request.
        using var router=new HttpClient();
        LlamaServer.Configure(router,settings);
        if (router.BaseAddress?.Port==port)
            throw new InvalidOperationException("Choose separate inference gateway and llama.cpp ports.");
        builder.Services.AddLocalReaderTransport();
        if (testTransport!=null) builder.Services.AddSingleton(testTransport);
        builder.Services.AddSingleton<LlamaTextClient>();
        builder.Services.AddSingleton(sp=>
        {
            var local=sp.GetRequiredService<LlamaTextClient>();
            return new InferenceScheduler(local,InferenceEndpoint.Slots(config,local.LocalSlots));
        });

        var app=builder.Build();
        app.Use(async (http,next)=>
        {
            http.Response.Headers.CacheControl="no-store";
            if (http.Connection.RemoteIpAddress is not {} address || !IPAddress.IsLoopback(address))
            {
                http.Response.StatusCode=StatusCodes.Status403Forbidden;
                return;
            }
            var supplied=http.Request.Headers.Authorization;
            if (supplied.Count!=1 || !CryptographicOperations.FixedTimeEquals(expected,
                SHA256.HashData(Encoding.UTF8.GetBytes(supplied[0] ?? ""))))
            {
                http.Response.Headers.WWWAuthenticate="Bearer";
                http.Response.StatusCode=StatusCodes.Status401Unauthorized;
                return;
            }
            try { await next(http); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (http.Response.HasStarted || http.RequestAborted.IsCancellationRequested)
                {
                    http.Abort();
                    return;
                }
                // Never echo a downstream message, model response, prompt or
                // deserialization detail in a failed HTTP response.
                http.Response.StatusCode=ex switch
                {
                    Microsoft.AspNetCore.Http.BadHttpRequestException request=>request.StatusCode,
                    System.Text.Json.JsonException=>StatusCodes.Status400BadRequest,
                    OperationCanceledException=>StatusCodes.Status504GatewayTimeout,
                    _=>StatusCodes.Status503ServiceUnavailable
                };
                if (http.Response.StatusCode==StatusCodes.Status413PayloadTooLarge)
                    http.Response.Headers.Connection="close";
            }
        });
        app.MapGet("/health",async Task<IResult> (LlamaTextClient client,CancellationToken token)=>
        {
            if (await client.ReaderAvailableAsync(token) && await client.ObserveAsync(token) is {} sample)
                return Results.Json(sample);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        });
        app.MapPost("/generate",(InferenceScheduler scheduler,HttpContext http)=>
            scheduler.GenerateAsync(http.Request,http.RequestAborted,app.Lifetime.ApplicationStopping));
        app.MapPost("/prepare",async Task<IResult> (string model,LlamaTextClient client,CancellationToken token)=>
        {
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token,app.Lifetime.ApplicationStopping);
            deadline.CancelAfter(TimeSpan.FromSeconds(2));
            return await client.PrepareClassifierAsync(model,deadline.Token) ? Results.NoContent() : Results.Conflict();
        });
        app.MapPost("/promote/{id:guid}",(Guid id,InferenceScheduler scheduler,HttpRequest request)=>
            scheduler.Promote(id,request.Headers[AudienceHeader].ToString()));
        return app;
    }
}
