using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Numa.Core;

namespace Numa.Web.Services;

public static class SoundAssetEndpoints
{
    public static void AddSoundLibrary(this IServiceCollection services)
    {
        services.AddSingleton(sp => new LocalSpeechRecognition(VoiceFolder(sp)));
        services.AddSingleton<OpenRouterSpeech>();
        services.AddHttpClient(nameof(OpenRouterSpeech))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton<OpenSoundLibrary>();
        services.AddSingleton<IGeneratedSoundCache>(sp => sp.GetRequiredService<PostgresReadingStore>());
        services.AddSingleton<IReadingSoundPlanCache>(sp => sp.GetRequiredService<PostgresReadingStore>());
        services.AddSingleton<SoundEnrichment>();
        services.AddSingleton<IOpenRouterSoundEffects,OpenRouterSoundEffects>();
        services.AddSingleton<ContextSoundEffects>();
        services.AddHttpClient(nameof(ContextSoundEffects))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton(sp => new LocalReadingSpeech(VoiceFolder(sp), sp.GetRequiredService<ILogger<LocalReadingSpeech>>()));
        services.AddHttpClient("numa-sound-library",http=>
        {
            http.Timeout=TimeSpan.FromSeconds(7);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NumaReader/1.0");
        }).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler
        {
            AllowAutoRedirect=false,
            AutomaticDecompression=System.Net.DecompressionMethods.GZip|System.Net.DecompressionMethods.Deflate
        });
    }

    private static string VoiceFolder(IServiceProvider services) => NumaDataPaths.Local(
        services.GetRequiredService<IHostEnvironment>().ContentRootPath, "reading-voices", services.GetRequiredService<IConfiguration>());

    // Recognition is local and unprivileged. No saved audio, no implicit
    // action and no provider fallback. The page must confirm a separate turn.
    private static async Task<IResult> RecognizeCommand(HttpContext ctx,LocalSpeechRecognition engine)
    {
        const int rate = 16000;
        var request = ctx.Request;
        ctx.Response.Headers.CacheControl = "no-store";
        if (!IsLocalSpeechRequest(ctx) || !SameSiteSpeech(request))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (!engine.Available) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (request.ContentType != "application/octet-stream" || request.ContentLength is not long length ||
            length is < 4800 or > 2 * rate * 8 || length % 2 != 0) return Results.BadRequest();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var input = new byte[length];
            await request.Body.ReadExactlyAsync(input,limit.Token);
            var samples = new short[length/2];
            for (int i=0; i<samples.Length; i++)
                samples[i] = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(input.AsSpan(2*i,2));
            var result = await engine.RecognizeAsync(samples,rate,limit.Token);
            if (result == null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            return result.Text.Length <= 600 ? Results.Ok(result) : Results.BadRequest();
        }
        catch (EndOfStreamException) { return Results.BadRequest(); }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status408RequestTimeout);
        }
    }

    public static void MapSoundLibrary(this WebApplication app)
    {
        app.MapPost("/sound-library/recognize-command",RecognizeCommand);
        app.MapGet("/sound-library/speech-options", (HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { recognition = IsLocalSpeechRequest(ctx) &&
                ctx.RequestServices.GetRequiredService<LocalSpeechRecognition>().Available,
                openRouter = ctx.RequestServices.GetService<AiCreditAccess>() is null && IsLocalSpeechRequest(ctx) &&
                ctx.RequestServices.GetRequiredService<OpenRouterSpeech>().Enabled });
        });
        app.MapSpeech("/sound-library/openrouter-speech", async (speech, ctx) =>
        {
            if (ctx.RequestServices.GetService<AiCreditAccess>() is not null || !IsLocalSpeechRequest(ctx))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var engine = ctx.RequestServices.GetRequiredService<OpenRouterSpeech>();
            if (!engine.Enabled) return Results.StatusCode(StatusCodes.Status403Forbidden);
            Guid.TryParseExact(ctx.Request.Headers["X-Numa-Playback"].ToString(),"D",out var playback);
            var audio = await engine.SpeakAsync(speech, ctx.RequestAborted,playback);
            if (audio is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            if (!audio.Directed) ctx.Response.Headers["X-Numa-Delivery"] = "browser";
            return Results.File(audio.Data, audio.MediaType);
        });
        app.MapSpeech("/sound-library/read-aloud", async (speech, ctx) =>
        {
            if (!IsLocalSpeechRequest(ctx))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var engine = ctx.RequestServices.GetRequiredService<LocalReadingSpeech>();
            var result = await engine.SpeakAsync(speech, ctx.RequestAborted);
            return result.Status switch
            {
                LocalSpeechStatus.Ready => Results.File(result.Wave!, "audio/wav"),
                LocalSpeechStatus.Invalid => Results.BadRequest(),
                LocalSpeechStatus.Unsupported => Results.UnprocessableEntity(),
                LocalSpeechStatus.Busy => Results.StatusCode(StatusCodes.Status429TooManyRequests),
                _ => Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            };
        });
        app.MapGet("/sound-library/freesound-{id:long}.mp3",(long id,HttpContext ctx,OpenSoundLibrary library)=>
        {
            if(library.Get(id) is not {} clip)return Results.NotFound();
            ctx.Response.Headers.CacheControl="public, max-age=3600";
            ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
            return Results.File(clip.Audio,"audio/mpeg");
        });
        app.MapGet("/sound-library/generated-{id}.mp3",async (string id,HttpContext ctx,IGeneratedSoundCache cache,CancellationToken token) =>
        {
            if (id.Length != 64 || !id.All(Uri.IsHexDigit)) return Results.NotFound();
            var bytes = await cache.SoundAsync(Convert.FromHexString(id),token);
            if (bytes is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=86400, immutable";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(bytes,"audio/mpeg");
        });
        app.MapGet("/sound-library/discovered/{id:long}/credit",(long id,OpenSoundLibrary library)=>
            library.Get(id) is {} clip ? Results.Ok(clip.Credit) : Results.NotFound());
        app.MapGet("/sound-library/discovered/credits",(OpenSoundLibrary library)=>
        {
            var list=string.Join("",library.Credits().Select(c=>$"<li><a href=\"{HtmlEncoder.Default.Encode(c.SourcePage)}\">{HtmlEncoder.Default.Encode(c.Title)}</a> by {HtmlEncoder.Default.Encode(c.Creator)}</li>"));
            if(list.Length==0)list="<li>No discovered recordings are currently cached.</li>";
            return Results.Content("<!doctype html><meta charset=utf-8><title>Discovered recordings · Numa</title><h1>Discovered recordings</h1><p>Freesound recordings indexed by Openverse under <a href=\"https://creativecommons.org/publicdomain/zero/1.0/\">CC0 1.0</a>.</p><ul>"+list+"</ul>","text/html; charset=utf-8");
        });
        app.MapGet("/sound-library/{file}", (string file, HttpContext ctx) =>
        {
            if (!SoundPlayback.BundledFiles.Contains(file)) return Results.NotFound();
            var type = Path.GetExtension(file) switch { ".mp3" => "audio/mpeg", ".svg" => "image/svg+xml", ".js" => "text/javascript", ".html" => "text/html; charset=utf-8", _ => null };
            if (type is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "public, max-age=86400";
            return Results.Stream(SoundPlayback.OpenBundled(file)!, type);
        });
    }

    public static bool IsLocalSpeechRequest(HttpContext ctx) =>
        ctx.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address) &&
        ctx.Request.Host.Host is "127.0.0.1" or "localhost" or "[::1]";

    private static readonly JsonSerializerOptions SpeechJson = new(JsonSerializerDefaults.Web)
        { AllowDuplicateProperties = false, MaxDepth = 2, RespectNullableAnnotations = true, PropertyNameCaseInsensitive = false };

    private static bool SameSiteSpeech(HttpRequest request)
    {
        var headers = request.Headers;
        return headers["X-Numa-Speech"] == "1" &&
            (!headers.ContainsKey("Sec-Fetch-Site") || headers["Sec-Fetch-Site"] == "same-origin") &&
            (!headers.ContainsKey("Origin") || headers.Origin == $"{request.Scheme}://{request.Host}");
    }

    public static void MapSpeech(this WebApplication app, string path,
        Func<ReadingSpeechRequest, HttpContext, Task<IResult>> speak)
    {
        app.MapPost(path, async (HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            var request = ctx.Request;
            if (!SameSiteSpeech(request))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (!request.HasJsonContentType() || request.ContentLength is not (> 0 and <= 4096))
                return Results.BadRequest();

            ReadingSpeechRequest? speech;
            try { speech = await JsonSerializer.DeserializeAsync<ReadingSpeechRequest>(request.Body, SpeechJson, ctx.RequestAborted); }
            catch (JsonException) { return Results.BadRequest(); }
            if (speech is not { IsValid: true }) return Results.BadRequest();
            return await speak(speech, ctx);
        });
    }
}
