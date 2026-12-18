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
public sealed record SoundLayer(string Key,string[] Files,string Kind,string Repeat,double Gain,bool Immediate)
{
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
    public const int MaximumLayers = 10;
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
        var direction = local ? SoundDirector.Local(frame) : await director.ChooseAsync(frame,provider,token);
        var playlist = await PlanAsync(direction,library,token,recording);
        IReadOnlyList<SoundTreatment> treatments = baselineOnly ? [] : await director.TexturesAsync(frame,playlist,provider,local,token);
        var layers = playlist.Layers
            .Select(layer => (Layer:layer, Model:treatments.FirstOrDefault(texture=>texture.Cue==SoundDirector.CueId(layer.Key))))
            .Where(item => item.Model?.Mode != "stop").ToList();
        foreach (var anchor in frame.Anchors.Where(anchor=>anchor.Design is not null).Take(4))
        {
            if (!CanEnrich(frame)) break;
            var design = anchor.Design!;
            var treatment = new SoundTreatment(anchor.Cue,anchor.Evidence,design.Description,design.Mode,
                design.Mode=="continuous" ? "layered" : "natural","even","varied","subtle",design.Seconds,design.Search);
            var index = layers.FindIndex(item=>item.Layer.Key==anchor.Key || item.Layer.Key==anchor.Cue);
            if (index>=0) layers[index]=(layers[index].Layer,treatment);
            else if (layers.Count<MaximumLayers && anchor.Cue==StorySound.Custom)
                layers.Add((new(anchor.Key,[],design.Mode=="continuous" ? "background" : "effect","once",.65,true)
                    { Word=anchor.Word },treatment));
        }
        foreach (var treatment in treatments.Where(t=>t.Mode!="stop"))
        {
            if (layers.Count == MaximumLayers) break;
            if (layers.Any(item=>SoundDirector.CueId(item.Layer.Key)==treatment.Cue)) continue;
            var cue = treatment.Cue=="custom" ? $"custom-{layers.Count}" : treatment.Cue;
            var files = recording?.Invoke(treatment.Cue) is { } supplied ? new[]{supplied} : BundledClips(treatment.Cue);
            if (files.Length == 0 && generated?.Enabled != true && treatment.Search is null) continue;
            layers.Add((new(cue,files,treatment.Mode=="continuous" ? "background" : "effect","once",.75,true),treatment));
        }
        var waiting = new List<(SoundLayer Layer, Task<string?>? Render)>();
        var renderCount = 0;
        var libraryCount = 0;
        foreach (var (layer,model) in layers)
        {
            var cue = SoundDirector.CueId(layer.Key);
            if (SoundDirector.IsFoley(cue))
            {
                // Keep incidental human sounds finite, quiet and local. A
                // generated interpretation cannot create an extra performance.
                if ((!frame.AnchoredFoley || frame.Anchors.Any(a=>a.Key==layer.Key && a.Cue==cue)) &&
                    SoundDirector.LocalTreatment(frame,layer) is { } evidence)
                    waiting.Add((ApplyTreatment(layer,evidence with { Mode="once" }),null));
                continue;
            }
            var treatment = model ?? SoundDirector.LocalTreatment(frame,layer);
            if (treatment is null && layer.Kind=="effect" && StorySound.Effects.Contains(cue) &&
                cue!=frame.EnvironmentEffect && !(cue=="thunder" && frame.EnvironmentKind=="storm")) continue;
            var adjusted = treatment is null ? layer : ApplyTreatment(layer,treatment);
            Task<string?>? render = null;
            var discover = treatment?.Search is not null && cue==StorySound.Custom && (resolveRecordings || !local) && libraryCount<2;
            var synthesize = treatment is not null && generated?.Enabled == true && recording?.Invoke(cue) is null && renderCount<2;
            if (treatment is not null && (discover || synthesize))
            {
                var loop = adjusted.Repeat=="loop";
                var design = new SoundDesign(treatment.Cue,$"{treatment.Description}. Isolated sound, no speech or music.",
                    treatment.Seconds ?? (loop ? 8 : treatment.Envelope=="crisp" ? 2 : 4),loop)
                {
                    Context=$"{frame.Location}\n{frame.EnvironmentKind}\n{SoundDirector.CurrentSoundText(frame)}" +
                        (treatment.Cue=="custom" ? $"\n{treatment.Evidence}" : "")
                };
                if (discover) libraryCount++;
                if (synthesize) renderCount++;
                render = ResolveAsync(treatment,design,synthesize,discover);
            }
            waiting.Add((adjusted,render));
        }
        var mixed = (await Task.WhenAll(waiting.Select(async item =>
            item.Render is not null && await item.Render is { } clip ? item.Layer with { Files=[clip] } : item.Layer)))
            .Where(layer => layer.Files.Length > 0).ToList();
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
        return playlist with
        {
            Layers=mixed, Music=frame.Music, Acoustics=acoustics, Changes=frame.Changes,
            StoppedCues=treatments.Where(t=>t.Mode=="stop").Select(t=>t.Cue).ToArray(),
            CanResolveRecordings=CanEnrich(frame) && frame.Anchors.Any(a=>a.Cue==StorySound.Custom && a.Design?.Search is not null),
            Ambient=mixed.FirstOrDefault(layer=>SoundDirector.CueId(layer.Key)==direction.Ambient)?.Files ?? playlist.Ambient,
            Effect=mixed.FirstOrDefault(layer=>SoundDirector.CueId(layer.Key)==direction.Effect)?.Files ?? playlist.Effect
        };

        async Task<string?> ResolveAsync(SoundTreatment treatment,SoundDesign design,bool synthesize,bool discover)
        {
            if (discover && LibraryCue.Parse(treatment.Search,treatment.Mode=="continuous" ? "ambient" : "effect") is { } query &&
                (await library.FindAsync(query,token)).FirstOrDefault() is >0 and var id)
                return $"/sound-library/freesound-{id}.mp3";
            return synthesize ? await generated!.ResolveAsync(design,!local,token) : null;
        }
    }

    public static SoundPlaylist AddEnrichment(SoundPlaylist baseline, SoundPlaylist enriched)
    {
        var layers = baseline.Layers.Where(layer => !enriched.StoppedCues.Contains(SoundDirector.CueId(layer.Key))).ToList();
        foreach (var layer in enriched.Layers.OrderByDescending(Generated))
        {
            var index = layers.FindIndex(baseLayer => baseLayer.Key == layer.Key);
            if (index >= 0 && layer.Kind=="effect" && Generated(layer))
            {
                layers[index] = layer;
                continue;
            }
            if (index >= 0 && !Generated(layer))
            {
                if (layers[index].Files.SequenceEqual(layer.Files) && layers[index].Repeat == layer.Repeat)
                    layers[index] = layer;
                continue;
            }
            if (layers.Count == MaximumLayers) continue;
            layers.Add(index < 0 ? layer : layer with { Key = layer.Key + ":generated", Gain = layer.Gain*.65 });
        }
        return enriched with { Layers = layers };

        static bool Generated(SoundLayer layer) => layer.Files.Any(file => file.StartsWith("/sound-library/generated-",StringComparison.Ordinal));
    }

    public static async Task<SoundPlaylist> PlanAsync(ReadingSound direction,OpenSoundLibrary library,CancellationToken token,
        Func<string,string?>? recording = null)
    {
        string[] Clips(string cue) => recording?.Invoke(cue) is { } file ? [file] : BundledClips(cue);
        var ambient=Clips(direction.Ambient);
        var effect=Clips(direction.Effect);
        if(direction.Library is {} cue)
        {
            var ids=await library.FindAsync(cue,token);
            var variants=ids.Select(id=>"/sound-library/freesound-"+id+".mp3").ToArray();
            if(variants.Length>0)
            {
                if(cue.Layer=="ambient")ambient=variants;
                else effect=variants;
            }
        }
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
            if (!bed.Steady || bed.Repeat!="loop") continue;
            layers[index] = bed with { Files=[bed.Files[0]] };
            layers.Add(bed with
            {
                Key=bed.Key+"-texture", Files=bed.Files.Length>1 ? bed.Files[1..] : bed.Files,
                Gain=bed.Gain*.42, Texture=true, Immediate=false, Variation=new(3,8,.5,1.0)
            });
        }
    }

    private static string[] BundledClips(string id) => id==StorySound.Silence ? [] :
        BundledFiles.Where(f=>f.StartsWith(id+"-",StringComparison.Ordinal) && f.EndsWith(".mp3",StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).Select(f=>"/sound-library/"+f).ToArray();
}
