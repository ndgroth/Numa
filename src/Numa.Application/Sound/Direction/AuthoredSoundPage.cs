using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.Web.Services;

// A private chapter register can specify a sequence of different recordings
// for the same place. Resolve only reached evidence against this actual reading.
internal sealed class AuthoredSoundPage
{
    internal const string BackgroundKey = "atmosphere:authored";
    private readonly List<SoundLayer> effects = [];
    private readonly List<(int First, int Last)> covered = [];
    private readonly List<AtmosphereChange> changes = [];
    private SoundLayer? background;
    internal bool DirectsBackground => background!=null;
    private int parts;

    internal static AuthoredSoundPage? Project(SoundFrame frame, IReadOnlyList<SoundPerformance> entries,
        Func<string,string?>? loopSetting = null)
    {
        if (frame.AtRest || frame.EnvironmentChange || frame.EnvironmentKind == "quiet" ||
            frame.SourceWindow is not { } window) return null;
        var reached = window with { From = 0 };
        var hits = new List<(int Start, int End, SoundPerformance Event)>();
        // A linked reading starts at a source offset, sometimes halfway
        // through a background. Never import the omitted words or effects.
        var entry = frame.FocusScene != null && !window.Parts.Repaired && frame.EnvironmentKind == null
            ? window.Parts.OpeningOffset : 0;
        var lastChange = -1;
        SoundPerformance? previous = null;
        foreach (var e in entries)
        {
            if (e.SceneId != frame.SourceSceneId || !e.Valid || e.Parts[0].Mode is not { } mode ||
                e.AdditionalSound() is not { } sound || sound.Start > window.Parts.Scene.Passage.Length - sound.Length)
                continue;
            var omitted = window.Parts.Scene.OmittedSounds?.Contains((sound.Cue, sound.Start)) == true;
            if (mode != "once" && sound.Start < entry)
            {
                var end = sound.Start + sound.Length;
                // A stop or a new unidentified sound cancels an older one.
                // A partial span cannot authorize either take.
                if (end >= lastChange)
                {
                    previous = end > lastChange && end <= entry && !omitted ? e : null;
                    lastChange = end;
                }
                continue;
            }
            if (omitted) continue;
            // Do not replay a one-shot or infer that a changed environment
            // still has the acoustic setting of the original manuscript.
            if (mode != "once" && frame.EnvironmentKind != null) continue;
            if ((mode == "once" ? window : reached).Range(sound) is { } span)
                hits.Add((span.Start, span.End, e));
        }
        if (previous != null && frame.Site is { After: > 0 } site && site.After <= window.Through &&
            !hits.Any(h => h.End <= site.After && h.Event.Parts[0].Mode != "once"))
        {
            var part = previous.Parts[0];
            // Geography establishes only the location class. Carry a take
            // only when it was independently reviewed as public ambience of
            // that class. A private conversation or breathing is never inferred.
            if (part.Mode == "stop" || loopSetting != null && SoundDirector.AllowsSetting(frame) &&
                !frame.Changes.Any(c=>c.Room != null) && loopSetting(part.RecordingId) == site.Kind)
                hits.Add((site.After,site.After,previous));
        }
        if (hits.Count == 0) return null;
        var page = new AuthoredSoundPage();
        var cursor = 0;
        var count = 0;
        foreach (var (start, end, e) in hits.OrderBy(h => h.End))
        {
            var carried = end <= window.From;
            int? word = null;
            if (!carried)
            {
                while (cursor < end)
                {
                    if (!char.IsWhiteSpace(window.Text[cursor]) &&
                        (cursor == 0 || char.IsWhiteSpace(window.Text[cursor - 1]))) count++;
                    cursor++;
                }
                if (count == 0) continue;
                word = count - 1;
            }
            var part = e.Parts[0];
            if (part.Mode == "once")
            {
                if (word is not int at || page.parts + e.Parts.Length > 32 ||
                    page.effects.Count >= SoundPlayback.MaximumLayers - 1) continue;
                page.parts += e.Parts.Length;
                page.effects.Add(new(e.Key, [], "effect", "once", 1, true)
                {
                    Word = at, Crisp = true,
                    Performance = e.Parts.Select(SoundPerformances.ToPlaybackPart).ToArray()
                });
                page.covered.Add((count - Regex.Count(window.Text.AsSpan(start, end - start), @"\S+"), at));
                continue;
            }
            string[] files = part.Mode == "stop" ? [] : [SoundClip.PlaybackUrl(part.RecordingId)];
            // Only the last preceding change survives into the page. A stop
            // carries silence, not a reference to the recording it released.
            if (carried || page.background == null)
                page.background = new(BackgroundKey, files, "background", "loop", part.Gain, true)
                    { Atmosphere = true, Word = word };
            else if (word is int onset)
                page.changes.Add(new(onset, files) { Gain = part.Gain });
        }
        return page;
    }

    internal SoundPlaylist Mix(SoundPlaylist plan, Func<string, string?> recording)
    {
        var layers = new List<SoundLayer>(SoundPlayback.MaximumLayers);
        if (background != null && (background.Files.Length != 0 || changes.Count != 0))
            layers.Add(background with { Switches = changes.Count == 0 ? null : changes.ToArray() });
        layers.AddRange(effects);
        var remaining = 32 - parts;
        foreach (var layer in plan.Layers)
        {
            if (layers.Count == SoundPlayback.MaximumLayers) break;
            var cue = SoundDirector.CueId(layer.Key);
            if (recording(cue) == null)
            {
                if (background != null && layer.Kind == "background" && !SoundDirector.IsWeatherCue(cue)) continue;
                if (layer.Kind == "effect" && layer.Word is int word && covered.Any(r => word >= r.First && word <= r.Last))
                    continue;
            }
            if (layer.Performance is { } performance)
            {
                if (performance.Length > remaining) continue;
                remaining -= performance.Length;
            }
            layers.Add(layer);
        }
        return plan with { Layers = layers, Ambient = background?.Files ?? plan.Ambient };
    }
}
