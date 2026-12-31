using System.Collections.Frozen;
using Numa.Core;

namespace Numa.Web.Services;

public sealed record SoundPath(SoundPosition From,SoundPosition? To = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Doorway { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RoomBoundary { get; init; }
}
public sealed record SoundVariation(double MinGap,double MaxGap,double MinIntensity,double MaxIntensity,
    double MinRate = 1,double MaxRate = 1);
public sealed record AtmosphereChange(int Word,string[] Files)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? Gain { get; init; }
}
public sealed record SoundLayer(string Key,string[] Files,string Kind,string Repeat,double Gain,bool Immediate)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Soundscape { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Signature { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? EndWord { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlaybackPart[]? Performance { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Atmosphere { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AtmosphereChange[]? Switches { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? FallbackFiles { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Word { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Pulses { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SoundPath? Space { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SoundVariation? Variation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Steady { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Texture { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Crisp { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Outdoors { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IndoorBed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? RoomProfile { get; init; }
}
public sealed record SoundPlaylist(string[] Ambient, string[] Effect)
{
    public IReadOnlyList<SoundLayer> Layers { get; init; } = [];
    public MusicCue? Music { get; init; }
    public string Acoustics { get; init; } = "open";
    public IReadOnlyList<AcousticChange> Changes { get; init; } = [];
    public bool CanEnrich { get; init; }
    public bool CanResolveRecordings { get; init; }
    public string[] StoppedCues { get; init; } = [];
}

public static class SoundPlayback
{
    // A plan can span a sequence of narrated words, not just one instant.
    public const int MaximumLayers = 24;
    internal const string Prefix="Numa.Sound.";
    public static readonly FrozenSet<string> BundledFiles = typeof(SoundDirector).Assembly.GetManifestResourceNames()
        .Where(n=>n.StartsWith(Prefix,StringComparison.Ordinal)).Select(n=>n[Prefix.Length..]).ToFrozenSet(StringComparer.Ordinal);

    public static Stream? OpenBundled(string name) => BundledFiles.Contains(name) ?
        typeof(SoundDirector).Assembly.GetManifestResourceStream(Prefix+name) : null;

    public static bool CanEnrich(SoundFrame frame) => !frame.AtRest && !frame.KeepExpositionQuiet &&
        frame.EnvironmentKind != "quiet" && SoundDirector.CurrentSoundText(frame).Length > 0;

    public static Task<SoundPlaylist> BaselineAsync(SoundFrame frame, SoundDirector director,
        OpenSoundLibrary library, CancellationToken token, Func<string, string?>? recording = null,
        ContextSoundEffects? generated = null, bool resolveRecordings = false) =>
        ForPageAsync(frame, true, director, () => throw new InvalidOperationException("A baseline plan cannot use a provider."),
            library, token, recording, generated, baselineOnly: true, resolveRecordings: resolveRecordings);

    public static async Task<SoundPlaylist> ForPageAsync(SoundFrame frame,bool local,SoundDirector director,
        Func<IStoryProvider> provider,OpenSoundLibrary library,CancellationToken token,Func<string,string?>? recording = null,
        ContextSoundEffects? generated = null, bool baselineOnly = false, bool resolveRecordings = false)
    {
        token.ThrowIfCancellationRequested();
        local |= frame.Restrained;
        using var page = new SoundDirector.Page(director,frame,local,provider,token);
        var direction = await page.SelectAsync();
        var playlist = await PlanAsync(direction,library,token,recording);
        var treatments = baselineOnly ? [] : (await page.TexturesAsync(playlist))
            .Where(item => SoundDirector.WeatherAllows(frame, item.Cue) && !Committed(frame,item.Cue))
            .ToArray();
        var layers = Describe(frame,playlist,treatments,recording);
        foreach (var treatment in treatments.Where(t=>t.Mode!="stop"))
        {
            if (layers.Count == MaximumLayers) break;
            if (layers.Any(item=>SoundDirector.CueId(item.Layer.Key)==treatment.Cue)) continue;
            var cue = treatment.Cue=="custom" ? $"custom-{layers.Count}" : treatment.Cue;
            var clip = treatment.Cue==StorySound.Custom ? SoundDirector.ObjectClip(treatment.Description) : treatment.Cue;
            var files = recording?.Invoke(treatment.Cue) is { } supplied ? new[]{supplied} :
                clip is not null ? BundledClips(clip) : [];
            if (files.Length==0 && generated?.Enabled!=true &&
                (treatment.Cue!=StorySound.Custom || !library.Enabled ||
                    LibraryCue.ForDesign(treatment.Description,treatment.Mode,treatment.Search) is null)) continue;
            layers.Add((new(cue,files,treatment.Mode=="continuous" ? "background" : "effect","once",.75,true),treatment));
        }
        var waiting = new List<(SoundLayer Layer, Task<string?>? Render)>();
        var renderCount = 0;
        var libraryCount = 0;
        var canResolve = false;
        foreach (var (layer,model) in layers)
        {
            if (DirectLayer(frame,layer,model,recording) is not {} result) continue;
            var (adjusted,treatment)=result;
            if (treatment==null)
            {
                waiting.Add((adjusted,null));
                continue;
            }
            var cue=treatment.Cue;
            var exact = IsRecording(cue,treatment,adjusted);
            var query = !exact && library.Enabled && cue==StorySound.Custom && CanEnrich(frame)
                ? LibraryCue.ForDesign(treatment.Description,treatment.Mode,treatment.Search) : null;
            if (query is not null && library.Cached(query) is { } cached)
            {
                waiting.Add((ReplaceClip(adjusted,Preview(cached)),null));
                continue;
            }
            canResolve |= query is not null;
            Task<string?>? render = null;
            var discover = query is not null && (resolveRecordings || !local) && libraryCount<2;
            var synthesize = !exact && generated?.Enabled == true && renderCount<2;
            if (discover || synthesize)
            {
                var loop = adjusted.Repeat=="loop";
                var design = new SoundDesign(treatment.Cue,treatment.Description + SoundFormat.Isolation,
                    treatment.Seconds ?? (loop ? 8 : treatment.Envelope=="crisp" ? 2 : 4),loop)
                {
                    Context=$"{frame.Location}\n{frame.EnvironmentKind}\n{SoundDirector.CurrentSoundText(frame)}" +
                        (treatment.Cue=="custom" ? $"\n{treatment.Evidence}" : "")
                };
                if (discover) libraryCount++;
                if (synthesize) renderCount++;
                render = ResolveAsync(discover ? query : null,design,synthesize);
            }
            waiting.Add((adjusted,render));
        }
        // Keep the baseline independent of network and disk I/O. Prefer
        // authored contacts and spend at most one remaining search on ambience.
        if (waiting.Count<MaximumLayers &&
            SoundDirector.PlaceLayer(frame,waiting.Select(x=>x.Layer).ToList()) is { } place &&
            !treatments.Any(t=>t.Mode=="stop") && recording?.Invoke(place.Key) is null)
            waiting.Add((place,null));
        var searchedBed=false;
        for (int i=0;i<waiting.Count;i++)
        {
            var (bed,pending)=waiting[i];
            if (pending is not null || bed.Kind!="background" || recording?.Invoke(bed.Key) is not null) continue;
            var dressed=SoundDirector.DressBackground(frame,bed,out var profile);
            waiting[i]=(dressed,null);
            if (profile is null || !library.DiscoverAtmospheres || !CanEnrich(frame) ||
                SoundPerformances.PreparedFor(frame,bed) is not null) continue;
            var query=new LibraryCue(profile.Query,"atmosphere");
            if (library.Cached(query) is { } cached)
                waiting[i]=(ReplaceClip(dressed,Preview(cached)),null);
            else if (!searchedBed && libraryCount<2)
            {
                canResolve=true;
                if (resolveRecordings || !local)
                {
                    searchedBed=true;
                    waiting[i]=(dressed,ResolveAtmosphereAsync(query));
                }
            }
        }
        var mixed = (await Task.WhenAll(waiting.Select(async item =>
            item.Render is not null && await item.Render is { } clip ? ReplaceClip(item.Layer,clip) : item.Layer)))
            .Where(layer => layer.Files.Length > 0).ToList();
        var acoustics=FinishMix(frame,mixed,recording);
        string[] PrimaryFiles(string cue, string kind)
        {
            var key = direction.Library?.Layer == kind ? "library-" + kind : cue;
            return (mixed.FirstOrDefault(layer=>SoundDirector.CueId(layer.Key)==key) ??
                (kind=="ambient" ? mixed.FirstOrDefault(l=>l.Atmosphere) : null))?.Files ?? [];
        }
        return playlist with
        {
            Layers=mixed, Music=frame.Music, Acoustics=acoustics, Changes=frame.Changes,
            StoppedCues=treatments.Where(t=>t.Mode=="stop").Select(t=>t.Cue).ToArray(),
            CanResolveRecordings=canResolve,
            Ambient=PrimaryFiles(direction.Ambient, "ambient"), Effect=PrimaryFiles(direction.Effect, "effect")
        };

        async Task<string?> ResolveAtmosphereAsync(LibraryCue query) =>
            (await library.FindAsync(query,token)).FirstOrDefault() is >0 and var id ? Preview(id) : null;

        async Task<string?> ResolveAsync(LibraryCue? query,SoundDesign design,bool synthesize)
        {
            if (query is not null && (await library.FindAsync(query,token)).FirstOrDefault() is >0 and var id)
                return Preview(id);
            return synthesize ? await generated!.ResolveAsync(design,!local,token) : null;
        }
    }

    // The local preview and live mix use the same cue decisions. A preview
    // never contacts the library, the production cache or a provider.
    internal static SoundPlaylist LocalPreview(SoundFrame frame,ReadingSound direction,Func<string,string?> recording,
        CancellationToken token)
    {
        var playlist=Assemble(direction,recording,[]);
        var mixed=new List<SoundLayer>();
        foreach (var (layer,model) in Describe(frame,playlist,[],recording))
        {
            token.ThrowIfCancellationRequested();
            if (DirectLayer(frame,layer,model,recording) is { } item && item.Layer.Files.Length>0)
                mixed.Add(item.Layer);
        }
        if (mixed.Count<MaximumLayers && SoundDirector.PlaceLayer(frame,mixed) is {} place && recording(place.Key)==null)
            mixed.Add(place);
        for (int i=0;i<mixed.Count;i++)
        {
            var bed=mixed[i];
            if (bed.Kind=="background" && recording(bed.Key)==null)
                mixed[i]=SoundDirector.DressBackground(frame,bed,out _);
        }
        var acoustics=FinishMix(frame,mixed,recording);
        return SoundPerformances.Apply(playlist with { Layers=mixed,Acoustics=acoustics,Changes=frame.Changes },frame,recording);
    }

    // Committed weather owns its loop, onset and end.
    private static bool Committed(SoundFrame frame,string cue) =>
        cue==frame.EnvironmentAmbient || cue==frame.EnvironmentEffect ||
        cue=="thunder" && frame.EnvironmentKind=="storm" || frame.Weather?.Backgrounds.Contains(cue)==true;

    private static List<(SoundLayer Layer,SoundTreatment? Model)> Describe(SoundFrame frame,SoundPlaylist playlist,
        IReadOnlyList<SoundTreatment> treatments,Func<string,string?>? recording)
    {
        var layers = playlist.Layers
            .Select(layer => (Layer:layer, Model:treatments.FirstOrDefault(texture=>texture.Cue==SoundDirector.CueId(layer.Key))))
            .Where(item => item.Model?.Mode != "stop").ToList();
        var designs = frame.Anchors.Where(anchor=>anchor.Design is not null);
        foreach (var anchor in designs.Take(4).Concat(designs.Skip(4).Where(a=>frame.Prepared?.ContainsKey(a.Key)==true))
                     .Take(MaximumLayers))
        {
            if (!CanEnrich(frame)) break;
            if (Committed(frame,anchor.Cue)) continue;
            var design = anchor.Design!;
            if (SoundDirector.ContradictsObject(design.Description,anchor.Evidence)) continue;
            var level = design.Description == "door knock" ? SoundDirector.ContactLevel(anchor.Evidence) : "even";
            var treatment = new SoundTreatment(anchor.Cue,anchor.Evidence,design.Description,design.Mode,
                design.Mode=="continuous" ? "layered" : "natural",level,"varied","subtle",design.Seconds,design.Search);
            var index = layers.FindIndex(item=>item.Layer.Key==anchor.Key || item.Layer.Key==anchor.Cue);
            if (index>=0) layers[index]=(layers[index].Layer,treatment);
            else if (layers.Count<MaximumLayers && anchor.Cue==StorySound.Custom)
            {
                var clips = recording?.Invoke(anchor.Cue) is { } supplied ? new[]{supplied} :
                    SoundDirector.ObjectClip(design.Description) is { } id ? BundledClips(id) : [];
                layers.Add((new(anchor.Key,clips,design.Mode=="continuous" ? "background" : "effect","once",.65,true)
                    { Word=anchor.Word },treatment));
            }
        }
        return layers;
    }

    // Only a remaining treatment may request a licensed or generated clip.
    private static (SoundLayer Layer,SoundTreatment? Treatment)? DirectLayer(SoundFrame frame,SoundLayer layer,
        SoundTreatment? model,Func<string,string?>? recording)
    {
        var cue=SoundDirector.CueId(layer.Key);
        if (SoundDirector.IsFoley(cue))
        {
            // Incidental human sounds remain finite, quiet and local.
            if ((!frame.AnchoredFoley || frame.Anchors.Any(a=>a.Key==layer.Key && a.Cue==cue)) &&
                SoundDirector.LocalTreatment(frame,layer) is { } evidence)
                return (ApplyTreatment(layer,evidence with { Mode="once" }),null);
            return null;
        }
        var treatment=model ?? SoundDirector.LocalTreatment(frame,layer);
        cue=treatment?.Cue ?? cue;
        if (treatment is null && layer.Kind=="effect" && StorySound.Effects.Contains(cue) && !Committed(frame,cue)) return null;
        var adjusted=treatment is null ? layer : ApplyTreatment(layer,treatment);
        var anchor=frame.Anchors.FirstOrDefault(a=>a.Key==layer.Key);
        adjusted=SoundEstimator.Align(frame,adjusted,anchor);
        if (anchor is not null) adjusted=SoundDirector.PositionContact(frame,adjusted,anchor);
        if (treatment is null || recording?.Invoke(cue) is not null) return (adjusted,null);
        if (SoundPerformances.PreparedFor(frame,layer) is { } prepared)
        {
            if (adjusted.Files.Length==0)
                adjusted=adjusted with { Files=[SoundClip.PlaybackUrl(prepared.Parts[0].RecordingId)] };
            return (adjusted,null);
        }
        if (anchor is not null) adjusted=SoundDirector.FootworkRecording(adjusted,cue,anchor.Evidence);
        if (cue==StorySound.Custom && SoundDirector.ObjectRecording(treatment) is { } recorded &&
            BundledClips(recorded) is { Length:>0 } takes)
            return (adjusted with
            {
                Files=takes, FallbackFiles=adjusted.Files,
                Pulses=adjusted.Repeat=="once" ? SoundDirector.ContactCount(recorded,treatment.Evidence) : 0,
                Gain=recorded=="recordeddishes" && treatment.Evidence.Contains("wall",StringComparison.OrdinalIgnoreCase)
                    ? adjusted.Gain*.55 : adjusted.Gain
            },null);
        return (adjusted,treatment);
    }

    private static string FinishMix(SoundFrame frame,List<SoundLayer> mixed,Func<string,string?>? recording)
    {
        SoundDirector.ApplyRecurrence(frame, mixed, recording);
        var acoustics = SoundDirector.Acoustics(frame);
        for (var index=0; index<mixed.Count; index++)
        {
            var layer = mixed[index];
            if (layer.Repeat!="loop" || SoundDirector.CueId(layer.Key) is not ("ventilation" or "clock" or "washer" or "faucet"))
                continue;
            var room = frame.Changes.LastOrDefault(c=>c.Room is not null && c.Word<=(layer.Word ?? -1))?.Room ?? acoustics;
            if (SoundDirector.Indoors(room)) mixed[index] = layer with { RoomProfile=room };
        }
        AddTextures(mixed);
        return acoustics;
    }

    private static string Preview(long id) => OpenSoundLibrary.PreviewUrl(id);
    private static SoundLayer ReplaceClip(SoundLayer layer,string clip) =>
        layer with { Files=[clip], FallbackFiles=layer.Files.Length>0 ? layer.Files : null };

    // The undirected footsteps pool contains individual impacts. Keep it as
    // a fallback when a more specific performance is requested.
    private static bool IsRecording(string cue,SoundTreatment treatment,SoundLayer layer) => layer.Files.Length>0 &&
        cue switch
        {
            "custom" => SoundDirector.ObjectClip(treatment.Description) is "shortrinse" or "glass" or "drawer",
            "footsteps" => !layer.Files[0].StartsWith("/sound-library/footsteps-",StringComparison.Ordinal),
            "heels" or "heeltap" or "glass" or "door" or "paper" or "keys" or "bell" or "gate" or "drawer" or
                "pour" or "snap" or "laughter" or "femalelaugh" or "thunder" or "thunderroll" or "hoofbeats" or
                "room" or "clock" or "coast" or "wind" or "rain" or "ventilation" or "machine" or "faucet" or
                "stream" or "washer" or "birds" or "murmur" or "hearth" or "road" => true,
            _ => false
        };

    public static SoundPlaylist AddEnrichment(SoundPlaylist baseline, SoundPlaylist enriched)
    {
        bool Playing(SoundLayer layer) => !enriched.StoppedCues.Contains(SoundDirector.CueId(layer.Key));
        var layers = baseline.Layers.Where(Playing).Take(MaximumLayers).ToList();
        foreach (var layer in enriched.Layers.Where(Playing).OrderByDescending(Generated))
        {
            var index = layers.FindIndex(baseLayer => baseLayer.Key == layer.Key);
            if (index >= 0 && layers[index].Files.SequenceEqual(layer.Files))
            {
                if (layers[index].Repeat == layer.Repeat || Generated(layer)) layers[index] = layer;
                continue;
            }
            if (index >= 0 && (layer.Kind=="effect" && Generated(layer) || layer.Files.Any(IsPreview)))
            {
                layers[index] = layer;
                continue;
            }
            if (index >= 0 && !Generated(layer)) continue;
            var extra = index < 0 ? layer : layer with { Key = layer.Key + ":generated", Gain = layer.Gain*.65 };
            var existing = layers.FindIndex(item => item.Key == extra.Key);
            if (existing >= 0) layers[existing] = extra;
            else if (layers.Count < MaximumLayers) layers.Add(extra);
        }
        string[] Retained(string[] files) => files.Where(file=>layers.Any(layer=>layer.Files.Contains(file))).ToArray();
        return enriched with { Layers = layers, Ambient = Retained(enriched.Ambient), Effect = Retained(enriched.Effect) };

        static bool Generated(SoundLayer layer) => layer.Files.Any(file => file.StartsWith("/sound-library/generated-",StringComparison.Ordinal));
    }

    internal static bool IsPreview(string file) => file.StartsWith("/sound-library/freesound-",StringComparison.Ordinal) ||
        file.StartsWith("/sound-library/commons-",StringComparison.Ordinal);

    public static async Task<SoundPlaylist> PlanAsync(ReadingSound direction,OpenSoundLibrary library,CancellationToken token,
        Func<string,string?>? recording = null)
    {
        var variants=direction.Library is {} cue ? (await library.FindAsync(cue,token)).Select(Preview).ToArray() : [];
        return Assemble(direction,recording,variants);
    }

    private static SoundPlaylist Assemble(ReadingSound direction,Func<string,string?>? recording,string[] variants)
    {
        string[] Clips(string cue) => cue==StorySound.Silence ? [] :
            recording?.Invoke(cue) is { } file ? [file] : BundledClips(cue);
        var ambient=variants.Length>0 && direction.Library?.Layer=="ambient" ? variants : Clips(direction.Ambient);
        var effect=variants.Length>0 && direction.Library?.Layer=="effect" ? variants : Clips(direction.Effect);
        var layers = new List<SoundLayer>();
        void Add(SoundCue cue,string[] files)
        {
            if (files.Length == 0 || layers.Count >= MaximumLayers || layers.Any(l=>l.Key==cue.Key)) return;
            layers.Add(new(cue.Key,files,cue.Kind,cue.Repeat,cue.Gain,cue.Immediate)
            {
                Space=direction.Positions?.GetValueOrDefault(cue.Clip ?? cue.Key),Word=cue.Word,
                Variation=cue.Variation, Steady=cue.Steady, Crisp=cue.Crisp, Outdoors=SoundDirector.Exterior(cue.Clip ?? cue.Key),
                IndoorBed=cue.IndoorBed
            });
        }
        if (direction.Cues is { } cues)
            foreach (var layer in cues) Add(layer,Clips(layer.Clip ?? layer.Key));
        if (direction.Cues is null || direction.Library?.Layer=="ambient")
            Add(SoundDirector.Background(direction.Library?.Layer=="ambient" ? "library-ambient" : direction.Ambient,true),ambient);
        if (direction.Cues is null || direction.Library?.Layer=="effect")
            Add(SoundDirector.Effect(direction.Library?.Layer=="effect" ? "library-effect" : direction.Effect,1),effect);
        return new(ambient,effect) { Layers = layers };
    }

    private static SoundLayer ApplyTreatment(SoundLayer layer, SoundTreatment treatment)
    {
        var repeat = treatment.Mode switch { "continuous" => "loop", "intermittent" => "random", _ => "once" };
        var gain = treatment.Level switch { "light" => .64, "strong" => 1.15, _ => 1 };
        var pulses = repeat=="once" ? SoundDirector.ImpactPulses(SoundDirector.CueId(layer.Key),treatment.Evidence) : 1;
        var variation = layer.Variation;
        if (treatment.Spacing.Length>0 || treatment.Variation.Length>0 && variation is null)
        {
            var (min,max) = treatment.Spacing switch
            {
                "short" => (2,9), "sparse" => (12,40), _ => (6,23)
            };
            variation = treatment.Variation switch
            {
                "wide" => new(min,max,.45,1.2,.84,1.13),
                "subtle" => new(min,max,.68,1.06,.94,1.07),
                _ => variation is null ? new(min,max,.68,1.06,.94,1.07) : variation with { MinGap=min, MaxGap=max }
            };
        }
        return layer with
        {
            Kind=repeat=="loop" ? "background" : layer.Kind,
            Repeat=repeat, Gain=Math.Min(1,layer.Gain*gain), Variation=variation,
            Pulses=pulses>1 ? pulses : 0,
            Immediate=layer.Immediate || layer.Repeat=="once" && repeat=="random",
            Steady=repeat=="loop" && (layer.Steady || treatment.Envelope=="layered"),
            Crisp=repeat!="loop" && (layer.Crisp || treatment.Envelope=="crisp")
        };
    }

    private static void AddTextures(List<SoundLayer> layers)
    {
        var initial = layers.Count;
        for (var index=0; index<initial && layers.Count<MaximumLayers; index++)
        {
            var bed = layers[index];
            if (!bed.Steady || bed.Repeat!="loop" || bed.Atmosphere) continue;
            layers[index] = bed with { Files=[bed.Files[0]] };
            layers.Add(bed with
            {
                Key=bed.Key+"-texture", Files=bed.Files.Length>1 ? bed.Files[1..] : bed.Files,
                Gain=bed.Gain*.42, Texture=true, Immediate=false, Variation=new(3,8,.5,1.0)
            });
        }
    }

    internal static string[] BundledClips(string id) => id==StorySound.Silence ? [] :
        BundledFiles.Where(f=>f.StartsWith(id+"-",StringComparison.Ordinal) && f.EndsWith(".mp3",StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).Select(f=>"/sound-library/"+f).ToArray();
}
