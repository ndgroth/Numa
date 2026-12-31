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
    ContextSoundEffects generator, IReadingSoundPlanCache cache, IHostApplicationLifetime host,
    ISoundPerformanceStore? performances = null,FoleyPlaybackPalette? palette=null,
    FoleyRefinement? refinement=null)
{
    public async Task<SoundPlaylist> PlanAsync(string stage, SoundFrame frame, string edition, bool local,
        Func<IStoryProvider> provider, Func<string, string?> recording, Func<string, string> recordingUrl,
        CancellationToken token, ISoundPerformanceStore? preview = null, bool continuousAmbience = false)
    {
        var staging=preview ?? performances;
        AuthoredSoundPage? authored = null;
        var selection=!frame.Editorial || palette?.IsDirected(frame.SoundBookId)==true ? null : refinement?.Current;
        if (staging is not null && frame.SourceSceneId is { } scene && !frame.AtRest)
        {
            try
            {
                var entries=await staging.PerformancesAsync(edition,scene,token);
                if (frame.FocusScene is { SourceEntryOffset: not null } focus)
                    entries=SoundPerformances.ForListener(frame,entries,await staging.PerformancesAsync(edition,focus.Id,token));
                authored = AuthoredSoundPage.Project(frame,entries,selection==null ? null : selection.LoopSetting);
                frame=SoundPerformances.Prepare(frame,entries);
                if (selection!=null)
                    frame=selection.Select(frame,edition,recording,preview==null && stage=="baseline",token);
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or IOException or InvalidDataException or
                TimeoutException or JsonException or InvalidOperationException) { selection=null; /* Play the original mix. */ }
        }
        var plan = await ResolvePlanAsync(stage,frame,edition,local || frame.Restrained,provider,recording,recordingUrl,token);
        var directed=SoundPerformances.Apply(plan,frame,recording);
        // Keep device preferences out of the stored score and respect the edition's approved clips.
        if (continuousAmbience) directed = SoundDirector.WithRoomTone(frame, directed);
        if (authored != null) directed = authored.Mix(directed, recording);
        if (selection!=null)
            directed=selection.Soundscapes.Mix(frame,directed,authored?.DirectsBackground==true,recording);
        if (palette!=null && frame.SoundBookId is { } bookId)
            directed=await palette.ApplyAsync(bookId,directed,token);
        await SoundEstimator.ObserveAsync(frame,directed,token);
        return directed;
    }

    private async Task<SoundPlaylist> ResolvePlanAsync(string stage, SoundFrame frame, string edition, bool local,
        Func<IStoryProvider> provider, Func<string, string?> recording, Func<string, string> recordingUrl,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // A curated title buys missing material during preparation only.
        // Reopening the same page must not commission another interpretation.
        var renderer=palette?.IsDirected(frame.SoundBookId)==true ? null : generator;
        string? RecordingForResponse(string cue) => recording(cue) is { } file ? recordingUrl(file) : null;
        // A prepared open-vocabulary cue can look up a licensed recording in
        // Cinematic mode without running a text model or buying generated audio.
        if (stage == "recordings")
            return ApplyRecordingUrls(await SoundPlayback.BaselineAsync(frame,director,library,token,recording,renderer,
                resolveRecordings:true),recordingUrl);
        if (stage is not ("baseline" or "enrich"))
            return await SoundPlayback.ForPageAsync(frame, local, director, provider, library, token, RecordingForResponse, renderer);

        var baseline = await SoundPlayback.BaselineAsync(frame, director, library, token, recording,renderer);
        var enrich = SoundPlayback.CanEnrich(frame);
        if (!enrich || stage == "baseline")
            return ApplyRecordingUrls(baseline with { CanEnrich = enrich && !local }, recordingUrl);

        if (local) return ApplyRecordingUrls(baseline, recordingUrl);
        var key = frame.Prepared is { Count:>0 }
            ? SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { version=renderer==null ? 6 : 4,edition,frame,
                takes=frame.Anchors.Where(a=>frame.Prepared.ContainsKey(a.Key)).Select(a=>frame.Prepared[a.Key]) }))
            : SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { version = renderer==null ? 5 : 3, edition, frame }));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, host.ApplicationStopping);
        limit.CancelAfter(TimeSpan.FromSeconds(55));
        var result = await cache.FindSoundPlanAsync(key, limit.Token);
        if (result is null)
        {
            if (renderer?.Enabled!=true && !provider().Enabled && !baseline.CanResolveRecordings) return ApplyRecordingUrls(baseline,recordingUrl);
            var detail = await SoundPlayback.ForPageAsync(frame, false, director, provider, library, limit.Token, recording, renderer);
            result = SoundPlayback.AddEnrichment(baseline, detail);
            if (result.Layers.SelectMany(layer => layer.Files).Any(IsGenerated))
            {
                // Discovered previews live in the separate short-lived library cache.
                // Keep generated recordings and their layer metadata for exact replay.
                var stored = await cache.SaveSoundPlanAsync(key, WithoutDiscovered(result), limit.Token);
                result = IncludeCurrentPreviews(stored, result);
            }
        }
        return ApplyRecordingUrls(result with { Music = frame.Music, Acoustics = baseline.Acoustics }, recordingUrl);
    }

    private static bool IsGenerated(string file) => file.StartsWith("/sound-library/generated-", StringComparison.Ordinal);
    private static bool Discovered(string file) => SoundPlayback.IsPreview(file);

    // The durable plan may have been saved by another request. Retain its
    // choices unless it contains the exact local fallback for this preview.
    private static SoundPlaylist IncludeCurrentPreviews(SoundPlaylist stored, SoundPlaylist current)
    {
        var layers = stored.Layers.ToList();
        foreach (var preview in current.Layers.Where(layer=>layer.Files.Any(Discovered)))
        {
            if (stored.StoppedCues.Contains(SoundDirector.CueId(preview.Key))) continue;
            var index = layers.FindIndex(saved=>saved.Key==preview.Key);
            if (index<0 && layers.Count<SoundPlayback.MaximumLayers) layers.Add(preview);
            else if (index>=0 && preview.FallbackFiles is { } fallback && layers[index].Files.SequenceEqual(fallback))
                layers[index]=preview;
        }
        string[] Fill(string[] saved, string[] live) => saved.Length > 0 ? saved :
            live.Where(file => layers.Any(layer => layer.Files.Contains(file))).ToArray();
        return stored with { Layers = layers, Ambient = Fill(stored.Ambient, current.Ambient),
            Effect = Fill(stored.Effect, current.Effect) };
    }

    private static SoundPlaylist WithoutDiscovered(SoundPlaylist plan)
    {
        static string[] Retained(string[] files) => files.Where(file => !Discovered(file)).ToArray();
        return plan with
        {
            Ambient = Retained(plan.Ambient), Effect = Retained(plan.Effect),
            Layers = plan.Layers.Select(layer => layer.Files.Any(Discovered)
                    ? layer with { Files = Retained(layer.FallbackFiles ?? []), FallbackFiles=null } : layer)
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
