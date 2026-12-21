using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Numa.Core;

namespace Numa.Web.Services;

internal sealed record SoundDesign(string Cue, string Prompt, int Seconds, bool Loop = false)
{
    internal string? Context { get; init; }
    // Keep an existing recording when the operator changes the model for future requests.
    internal byte[] Hash => SHA256.HashData(Encoding.UTF8.GetBytes(Context is null
        ? $"numa.sound.v1\n{Seconds}\n{Loop}\n{Prompt}"
        : $"numa.sound.scene.v2\n{Cue}\n{Seconds}\n{Loop}\n{Context}"));
}

public interface IOpenRouterSoundEffects
{
    const string Model = "bytedance-seed/seed-audio-1-5";
    bool Enabled { get; }
    Task<HttpResponseMessage> SendAsync(string description,int seconds,bool loop,CancellationToken token);
}

public sealed class ContextSoundEffects(IHttpClientFactory clients, IConfiguration config,
    IModelTaskSettings models, IGeneratedSoundCache cache, ISoundBudget budget,
    IOpenRouterSoundEffects? openRouter = null) : ISoundRenderer, IDisposable
{
    public const string DefaultModel = "eleven_text_to_sound_v3";
    public const int MaximumBytes = 2 * 1024 * 1024;
    private const string Settings = "Numa:Ai:Tasks:SoundEffects:";
    private readonly SemaphoreSlim capacity = new(2);
    private readonly TimeSpan requestTimeout = TimeSpan.FromSeconds(15);
    private long elevenRetryAt, routerRetryAt;

    internal bool Enabled => bool.TryParse(config[Settings + "Enabled"],out var enabled) && enabled;
    internal static string? ApiKey(IConfiguration config) =>
        config[Settings + "ApiKey"] ?? Environment.GetEnvironmentVariable("ELEVENLABS_API_KEY");
    bool ISoundRenderer.Configured => Enabled && !string.IsNullOrWhiteSpace(ApiKey(config));
    private static bool SupportsModel(string? id) => id is "eleven_text_to_sound_v2" or DefaultModel or IOpenRouterSoundEffects.Model;

    internal async Task<string?> ResolveAsync(SoundDesign design, bool generate, CancellationToken token)
    {
        var hash = design.Hash;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(requestTimeout);
        var apiKey = ApiKey(config);
        try
        {
            Func<string,CancellationToken,Task<GeneratedSound?>>? create = generate && Enabled && (!string.IsNullOrWhiteSpace(apiKey) || openRouter?.Enabled==true)
                ? (prompt,cancellation) => GenerateAsync(design with { Prompt=prompt },apiKey,cancellation) : null;
            var recording = await cache.ResolveSoundAsync(hash,design.Prompt,create,limit.Token,new(design.Seconds,design.Loop));
            return recording is null ? null : SoundClip.PlaybackUrl(Convert.ToHexStringLower(recording));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is HttpRequestException or DbException or IOException or InvalidOperationException or TimeoutException) { return null; }
    }

    async Task<byte[]> ISoundRenderer.PrepareAsync(string prompt, SoundFormat format, CancellationToken token,bool automatic)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(requestTimeout);
        // A separate key space keeps Studio candidates out of reader contexts
        // until approved. Repeated submissions share the database render lock.
        // Automatic preparation cannot promote an unapproved Studio audition.
        var scope=automatic ? "numa.sound.import.v1" : "numa.sound.studio.v1";
        var context = SHA256.HashData([..Encoding.UTF8.GetBytes(scope), ..format.MatchHash(prompt)]);
        try
        {
            return await cache.ResolveSoundAsync(context,prompt,
                (text,ct) => GenerateAsync(new("studio",text,format.Seconds,format.Loop),ApiKey(config),ct,studio:true),
                limit.Token,format)
                ?? throw new InvalidOperationException("ElevenLabs did not return usable audio. Check the key, quota and sound description.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("The sound request timed out. Check the catalogue before trying again.");
        }
    }

    private static IEnumerable<string> Candidates(ModelTaskSettings settings)
    {
        if (!SupportsModel(settings.Model)) yield break;
        yield return settings.Model;
        if (settings.AdultModel is { } alternate && alternate != settings.Model && SupportsModel(alternate))
            yield return alternate;
    }

    private async Task<GeneratedSound?> GenerateAsync(SoundDesign design, string? key, CancellationToken token, bool studio = false)
    {
        if (!await capacity.WaitAsync(0,token)) return null;
        try
        {
            // Studio explicitly requests one ElevenLabs take. It never switches
            // providers or submits a second paid request after a refusal.
            var settings = studio ? new ModelTaskSettings(DefaultModel,null,null)
                : await models.GetAsync(StoryTask.SoundEffects,token);
            // The cache lock, time limit and sound design cover both models.
            // A missing ElevenLabs key can select the configured OpenRouter
            // alternate directly. A rejected credential cannot switch services.
            bool sent=false;
            foreach (var model in Candidates(settings))
            {
                token.ThrowIfCancellationRequested();
                bool router=model==IOpenRouterSoundEffects.Model;
                if (router && openRouter?.Enabled!=true) return null;
                if (!router && string.IsNullOrWhiteSpace(key)) continue;
                if (DateTime.UtcNow.Ticks < (router ? Interlocked.Read(ref routerRetryAt) : Interlocked.Read(ref elevenRetryAt)))
                    return null;
                if (!router && !await budget.TrySpendAsync(SoundBudget.Estimate(design.Seconds),token))
                {
                    if (studio) throw new InvalidOperationException("This take would exceed Numa’s monthly ElevenLabs budget.");
                    return null;
                }
                using var activity = StoryMetrics.Provider(StoryTask.SoundEffects, model, router ? "OpenRouter" : "ElevenLabs")?
                    .SetTag("attempts", 1).SetTag("fallback", sent).SetTag("outcome", "unusable");
                StoryMetrics.Dispatch(StoryTask.SoundEffects, sent);
                sent=true;
                using var response = router ? await openRouter!.SendAsync(design.Prompt,design.Seconds,design.Loop,token) :
                    await SendElevenAsync(model,key!,design,token);
                activity?.SetTag("httpStatus", (int)response.StatusCode);
                if (await MediaRefusal.IsModelRefusalAsync(response,token)) continue;
                if (response.IsSuccessStatusCode)
                {
                    var clip = await ReadClipAsync(response.Content,model,token);
                    if (clip is not null) activity?.SetTag("outcome", "usable");
                    return clip;
                }
                // A rejected prompt should not mute unrelated cues.
                if (response.StatusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity))
                {
                    var retry = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1);
                    var until=DateTime.UtcNow.AddSeconds(Math.Clamp(retry.TotalSeconds,5,300)).Ticks;
                    if(router)Interlocked.Exchange(ref routerRetryAt,until);
                    else Interlocked.Exchange(ref elevenRetryAt,until);
                }
                return null;
            }
            return null;
        }
        finally { capacity.Release(); }
    }

    private async Task<HttpResponseMessage> SendElevenAsync(string model,string key,SoundDesign design,CancellationToken token)
    {
        using var client=clients.CreateClient(nameof(ContextSoundEffects));
        using var request=new HttpRequestMessage(HttpMethod.Post,
            "https://api.elevenlabs.io/v1/sound-generation?output_format=mp3_44100_128");
        request.Headers.Add("xi-api-key",key);
        request.Content=JsonContent.Create(new {
            text=design.Prompt, duration_seconds=design.Seconds, loop=design.Loop, model_id=model
        });
        return await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
    }

    internal static async Task<GeneratedSound?> ReadClipAsync(HttpContent content,string model,CancellationToken token)
    {
        if (content.Headers.ContentType?.MediaType is not ("audio/mpeg" or "audio/mp3") ||
            content.Headers.ContentLength > MaximumBytes) return null;
        await using var input = await content.ReadAsStreamAsync(token);
        using var audio = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(buffer,token)) > 0)
        {
            if (audio.Length + read > MaximumBytes) return null;
            audio.Write(buffer,0,read);
        }
        audio.Position = 0;
        return StoryRecording.IsAudio(audio,"generated.mp3") ? new(model,audio.ToArray()) : null;
    }

    public void Dispose() => capacity.Dispose();
}
