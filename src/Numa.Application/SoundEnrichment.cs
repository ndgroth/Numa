using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Hosting;

namespace Numa.Web.Services;

public interface IReadingSoundPlanCache
{
    Task<SoundPlaylist?> FindSoundPlanAsync(byte[] key, CancellationToken token);
    Task<SoundPlaylist> SaveSoundPlanAsync(byte[] key, SoundPlaylist plan, CancellationToken token);
}

public sealed class SoundEnrichment(SoundDirector director, OpenSoundLibrary library,
    ContextSoundEffects generator, IReadingSoundPlanCache cache, IHostApplicationLifetime host)
{
    public async Task<SoundPlaylist> PlanAsync(string stage, SoundFrame frame, string edition, bool local,
        Func<IStoryProvider> provider, Func<string, string?> recording, Func<string, string> recordingUrl,
        CancellationToken token)
    {
        string? RecordingForResponse(string cue) => recording(cue) is { } file ? recordingUrl(file) : null;
        // A prepared open-vocabulary cue can look up a licensed recording in
        // Cinematic mode without running a text model or buying generated audio.
        if (stage == "recordings")
            return ApplyRecordingUrls(await SoundPlayback.BaselineAsync(frame,director,library,token,recording,generator,
                resolveRecordings:true),recordingUrl);
        if (stage is not ("baseline" or "enrich"))
            return await SoundPlayback.ForPageAsync(frame, local, director, provider, library, token, RecordingForResponse, generator);

        var baseline = await SoundPlayback.BaselineAsync(frame, director, library, token, recording,generator);
        var enrich = SoundPlayback.CanEnrich(frame);
        if (!enrich || stage == "baseline")
            return ApplyRecordingUrls(baseline with { CanEnrich = enrich && !local }, recordingUrl);

        if (local) return ApplyRecordingUrls(baseline, recordingUrl);
        var key = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { version = 1, edition, frame }));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(host.ApplicationStopping);
        limit.CancelAfter(TimeSpan.FromSeconds(55));
        var result = await cache.FindSoundPlanAsync(key, limit.Token);
        if (result is null)
        {
            if (!generator.Enabled && !provider().Enabled && !baseline.CanResolveRecordings) return ApplyRecordingUrls(baseline,recordingUrl);
            var detail = await SoundPlayback.ForPageAsync(frame, false, director, provider, library, limit.Token, recording, generator);
            result = SoundPlayback.AddEnrichment(baseline, detail);
            if (result.Layers.SelectMany(layer => layer.Files).Any(IsGenerated))
            {
                // Discovered previews live in the separate short-lived library cache.
                // Keep generated recordings and their layer metadata for exact replay.
                result = await cache.SaveSoundPlanAsync(key, WithoutDiscovered(result), limit.Token);
            }
        }
        return ApplyRecordingUrls(result with { Music = frame.Music, Acoustics = baseline.Acoustics }, recordingUrl);
    }

    private static bool IsGenerated(string file) => file.StartsWith("/sound-library/generated-", StringComparison.Ordinal);

    private static SoundPlaylist WithoutDiscovered(SoundPlaylist plan)
    {
        static string[] Retained(string[] files) => files.Where(file =>
            !file.StartsWith("/sound-library/freesound-", StringComparison.Ordinal)).ToArray();
        return plan with
        {
            Ambient = Retained(plan.Ambient), Effect = Retained(plan.Effect),
            Layers = plan.Layers.Select(layer => layer with { Files = Retained(layer.Files) })
                .Where(layer => layer.Files.Length > 0).ToArray()
        };
    }

    private static SoundPlaylist ApplyRecordingUrls(SoundPlaylist plan, Func<string, string> url)
    {
        string[] Resolve(string[] files) => files.Select(file => file.StartsWith('/') ? file : url(file)).ToArray();
        return plan with
        {
            Ambient = Resolve(plan.Ambient), Effect = Resolve(plan.Effect),
            Layers = plan.Layers.Select(layer => layer with { Files = Resolve(layer.Files) }).ToArray()
        };
    }
}
