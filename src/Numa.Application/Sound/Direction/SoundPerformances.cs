using Numa.Core;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

internal static class SoundPerformances
{
    // A linked viewpoint can display the full chapter. Match its local cue
    // to the same physical event in chapter coordinates and keep the original
    // visibility test, while using the listener's own staging.
    internal static IReadOnlyList<SoundPerformance> ForListener(SoundFrame frame,
        IReadOnlyList<SoundPerformance> source,IReadOnlyList<SoundPerformance> local)
    {
        if (local.Count==0 || frame.SourceWindow is not { } window ||
            frame.FocusScene is not { SourceEntryOffset: int offset } focus) return source;
        var chapter=window.Parts.Scene;
        if (offset<0 || offset>chapter.Passage.Length-focus.Passage.Length ||
            !chapter.Passage.AsSpan(offset,focus.Passage.Length).SequenceEqual(focus.Passage)) return source;
        var result=source.ToDictionary(e=>e.Key,StringComparer.Ordinal);
        foreach (var entry in local)
        {
            var cue=focus.PassageSounds?.FirstOrDefault(c=>$"{c.Cue}:{c.Start}"==entry.Key) ?? entry.AdditionalSound();
            if (cue is null) continue;
            var start=offset+cue.Start;
            // A linked excerpt can call the same laugh "laughter" while the
            // full chapter identifies the speaker. Play just one reaction.
            var target=chapter.PassageSounds?.Where(c=>SoundDirector.SameSound(c.Cue,cue.Cue) &&
                c.Start<start+cue.Length && start<c.Start+c.Length)
                .OrderByDescending(c=>c.Cue==cue.Cue).FirstOrDefault();
            var key=target is null || entry.Parts[0].Mode != null ? $"{cue.Cue}:{start}:{cue.Length}" : $"{target.Cue}:{target.Start}";
            result[key]=entry with { SceneId=chapter.Id, Key=key };
        }
        return result.Values.ToArray();
    }

    internal static SoundFrame Prepare(SoundFrame frame,IReadOnlyList<SoundPerformance> entries)
    {
        if (entries.Count==0 || frame.SourceWindow is not { } window) return frame;
        var available = entries.Where(e=>e.Valid && e.SceneId==frame.SourceSceneId && e.Parts[0].Mode == null).ToArray();
        if (available.Length == 0) return frame;
        var prepared = available.ToDictionary(e=>e.Key,StringComparer.Ordinal);
        var anchors = frame.Anchors.ToList();
        // A shorter scrape can be nested in an authored heel movement.
        // Use the source spans so wrapping the sentence cannot play it twice.
        var footsteps = (window.Parts.Scene.PassageSounds ?? [])
            .Where(s=>s.Cue is "heels" or "heeltap" or "footsteps" or "shuffle").ToArray();
        var performed = footsteps.Where(s=>prepared.ContainsKey($"{s.Cue}:{s.Start}")).ToArray();
        var duplicates = footsteps.Where(s=>!performed.Contains(s) && performed.Any(p=>
            (s.Cue=="shuffle" || p.Cue=="shuffle") && p.Start<s.Start+s.Length && s.Start<p.Start+p.Length)).ToArray();
        if (duplicates.Length>0)
        {
            anchors.RemoveAll(a=>duplicates.Any(d=>a.Key==$"{d.Cue}:{d.Start}"));
            frame=frame with { PassageSounds=frame.PassageSounds.Except(duplicates).ToArray() };
        }
        foreach (var entry in available)
        {
            if (anchors.Count>=StorySound.MaximumPassageSounds || frame.EnvironmentChange ||
                frame.KeepExpositionQuiet || frame.EnvironmentKind=="quiet") break;
            if (entry.AdditionalSound() is not { } sound || window.Parts.Scene.OmittedSounds?.Contains((sound.Cue,sound.Start))==true) continue;
            if (StorySound.Ambiences.Contains(sound.Cue) && frame.ContinuingKeys.GetValueOrDefault(sound.Cue) is { } ongoing &&
                ongoing==$"{sound.Cue}:{sound.Start}")
                prepared.TryAdd(ongoing,entry with {Key=ongoing});
            if (window.Range(sound) is not { } range) continue;
            if ((StorySound.Effects.Contains(sound.Cue) || sound.Cue == StorySound.Custom) &&
                SoundDirector.UnheardAction(window.Text, range.Start, range.End-range.Start)) continue;
            var word = Regex.Count(window.Text.AsSpan(0,range.End),@"\S+")-1;
            if (word<0) continue;
            var existing=anchors.FirstOrDefault(a=>a.Cue==sound.Cue && a.Word==word);
            if (existing is not null)
            {
                prepared.TryAdd(existing.Key,entry with { Key=existing.Key });
                continue;
            }
            // A prepared open-vocabulary sound is local. No scene text needs to
            // be sent to a discovery or generation service to play the take.
            var design=sound.Cue==StorySound.Custom ? new DescribedSound("recorded effect","once") : null;
            anchors.Add(new(entry.Key,sound.Cue,word,window.Text[range.Start..range.End],design));
        }
        // The prepared take may encode a surface or extra contacts beyond
        // this page. Keep the local onset and its visible qualifiers instead.
        foreach (var anchor in anchors)
            if (anchor.ContactContinues) prepared.Remove(anchor.Key);
        return frame with { Anchors=anchors,Prepared=prepared };
    }

    internal static SoundPerformance? PreparedFor(SoundFrame frame,SoundLayer layer)
    {
        if (frame.Prepared is not { Count:>0 } prepared) return null;
        var cue=SoundDirector.CueId(layer.Key);
        var key=layer.Kind=="background" && !layer.Texture
            ? frame.Anchors.FirstOrDefault(a=>a.Cue==cue)?.Key ?? frame.ContinuingKeys.GetValueOrDefault(cue) ?? layer.Key
            : layer.Key;
        return prepared.GetValueOrDefault(key);
    }

    // Apply after disclosure, weather, layer selection and cached enrichment.
    // Never invent a sound on a page or leak the cast or cue sheet to the browser.
    internal static SoundPlaylist Apply(SoundPlaylist plan,SoundFrame frame,Func<string,string?> recording)
    {
        if (frame.AtRest) return plan;
        plan = PreferSpecific(plan,frame);
        if (frame.Prepared is not { Count:>0 }) return plan;
        var visible = frame.Anchors.Select(a=>a.Key).ToHashSet(StringComparer.Ordinal);
        var remaining = 32;
        var layers = new List<SoundLayer>(plan.Layers.Count);
        foreach (var layer in plan.Layers)
        {
            var cue = SoundDirector.CueId(layer.Key);
            if (PreparedFor(frame,layer) is not { } entry || recording(cue)!=null ||
                !visible.Contains(entry.Key) && frame.ContinuingKeys.GetValueOrDefault(cue)!=entry.Key ||
                entry.Parts.Length>remaining)
            {
                layers.Add(layer);
                continue;
            }
            remaining-=entry.Parts.Length;
            if (layer.Kind=="background")
            {
                var part = entry.Parts[0];
                var fallback=layer.Files.Any(SoundPlayback.IsPreview) ? layer.FallbackFiles : layer.Files;
                layers.Add(layer with { Files=[SoundClip.PlaybackUrl(part.RecordingId)], FallbackFiles=fallback,
                    Switches=null,Gain=layer.Gain*part.Gain });
                continue;
            }
            layers.Add(layer with
            {
                Repeat="once",Pulses=1,Variation=null,
                Performance=entry.Parts.Select(ToPlaybackPart).ToArray()
            });
        }
        return plan with { Layers=layers };
    }

    // Older sheets can add a generic placement to a more precise action
    // already on the page. Drop only the overlapping layer, and only when
    // the precise one can play. A separate ring later is a separate event.
    private static SoundPlaylist PreferSpecific(SoundPlaylist plan, SoundFrame frame)
    {
        if (plan.Layers.Count < 2 || !frame.Anchors.Any(a => a.Design != null)) return plan;
        var detailed = frame.Anchors.Where(a => a.Cue == StorySound.Custom && a.Design != null &&
            plan.Layers.Any(l => l.Key == a.Key && (l.Files.Length > 0 || l.Performance?.Length > 0))).ToArray();
        if (detailed.Length == 0) return plan;
        static int First(SoundAnchor a) => a.Word - Regex.Count(a.Evidence,@"\S+") + 1;
        bool Duplicate(SoundLayer layer)
        {
            if (layer.Kind != "effect") return false;
            var cue = SoundDirector.CueId(layer.Key);
            var broad = frame.Anchors.FirstOrDefault(a => a.Key == layer.Key);
            return detailed.Any(d => SoundDirector.MoreSpecific(cue,d.Design!.Description) &&
                (broad == null ? layer.Word == d.Word : First(broad) <= d.Word && First(d) <= broad.Word));
        }
        var remaining = plan.Layers.Where(l => !Duplicate(l)).ToArray();
        if (remaining.Length == plan.Layers.Count) return plan;
        var effect = remaining.FirstOrDefault(l => l.Kind == "effect")?.Files ?? [];
        return plan with { Layers=remaining, Effect=effect };
    }

    internal static PlaybackPart ToPlaybackPart(SoundPart p) =>
        new(p.Track,p.AtMs,SoundClip.PlaybackUrl(p.RecordingId),p.Gain,p.Rate,p.Pan,p.ToPan,p.Distance,p.ToDistance,p.Material);
}
