using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Numa.Web.Services;

// An optional private policy for the final playback plan. No catalogue prompts
// or unapproved replacement IDs leave the server.
public sealed class FoleyPlaybackPalette(string directory, ISoundCatalogueStore catalogue, ILogger<FoleyPlaybackPalette> log)
{
    private sealed record Manifest(int Version, string BookId, string[] Recorded, Dictionary<string,string[]> Replacements,
        double RoomToneDb=0);
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false, MaxDepth = 5, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly ConcurrentDictionary<string,Lazy<Task<Palette>>> palettes = new(StringComparer.Ordinal);

    internal bool IsDirected(string? bookId) => bookId is { Length: >0 and <=128 } && char.IsAsciiLetterOrDigit(bookId[0]) &&
        bookId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') &&
        (palettes.ContainsKey(bookId) || File.Exists(Path.Combine(directory,bookId+".json")));

    public async Task<SoundPlaylist> ApplyAsync(string bookId, SoundPlaylist plan, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsDirected(bookId)) return plan;
        if (!palettes.TryGetValue(bookId,out var pending))
        {
            var path = Path.Combine(directory,bookId+".json");
            pending = palettes.GetOrAdd(bookId,_ => new Lazy<Task<Palette>>(() => LoadAsync(path,bookId)));
        }
        // A cancelled page must not cancel the shared load for other listeners.
        var palette = await pending.Value.WaitAsync(token);
        return palette.Apply(plan);
    }

    private async Task<Palette> LoadAsync(string path,string bookId)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var recorded = new HashSet<string>(StringComparer.Ordinal);
        var roomLevel=1d;
        var replacements = new Dictionary<(string Stem,bool Loop),string[]>();
        static bool Stem(string value) => value is {Length: >0 and <=64} &&
            value.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("A playback palette must be a regular file.");
            await using var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,16384,true);
            if (file.Length is <2 or >262144 ||
                await JsonSerializer.DeserializeAsync<Manifest>(file,Strict,limit.Token) is not
                    { Version:1, Recorded.Length: <=512, Replacements.Count: <=512 } manifest ||
                manifest.BookId != bookId || manifest.RoomToneDb is not (>= -24 and <= 0) || !manifest.Recorded.All(Stem) ||
                manifest.Replacements.Any(pair=>!Stem(pair.Key) || pair.Value is not {Length: <=12} ||
                    !pair.Value.All(SoundSearch.IsRecordingId)))
                throw new InvalidDataException("Invalid playback palette.");

            recorded.UnionWith(manifest.Recorded);
            roomLevel=Math.Pow(10,manifest.RoomToneDb/20);
            if (manifest.Replacements.Count > 0)
            {
                var clips = await catalogue.ListClipsAsync("",true,0,4097,limit.Token);
                var approved = clips.Where(c=>c.Approved && !c.CastSpecific && c.Loop.HasValue)
                    .ToDictionary(c=>c.Id,c=>c.Loop!.Value,StringComparer.OrdinalIgnoreCase);
                foreach (var (stem,ids) in manifest.Replacements)
                {
                    foreach (var group in ids.Where(approved.ContainsKey).GroupBy(id=>approved[id]))
                        replacements[(stem,group.Key)] = group.Distinct(StringComparer.OrdinalIgnoreCase)
                            .Select(id=>SoundClip.PlaybackUrl(id.ToLowerInvariant())).ToArray();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            JsonException or DbException or OperationCanceledException or TimeoutException or InvalidOperationException)
        {
            // Once a title opts in, a bad file or missing library must not
            // restore the legacy synthetic mix.
            log.LogWarning("Foley palette for {BookId} is incomplete ({Failure}). Unverified clips will be silent.",
                bookId,ex.GetType().Name);
        }
        return new(recorded,replacements,roomLevel);
    }

    private sealed class Palette(HashSet<string> recorded, Dictionary<(string Stem,bool Loop),string[]> replacements,double roomLevel)
    {
        private static bool Generated(string file) => file.StartsWith("/sound-library/generated-",StringComparison.Ordinal);

        private string[] Resolve(string[] files,bool loop)
        {
            const string prefix = "/sound-library/";
            var resolved = new List<string>();
            foreach (var file in files)
            {
                if (!file.StartsWith(prefix,StringComparison.Ordinal) || Generated(file) || SoundPlayback.IsPreview(file))
                {
                    resolved.Add(file);
                    continue;
                }
                var name = file[prefix.Length..];
                var split = name.LastIndexOf('-');
                if (split <= 0 || !SoundPlayback.BundledFiles.Contains(name)) continue;
                var stem = name[..split];
                if (replacements.TryGetValue((stem,loop),out var takes)) resolved.AddRange(takes);
                else if (recorded.Contains(stem)) resolved.Add(file);
            }
            return resolved.Distinct(StringComparer.Ordinal).Take(12).ToArray();
        }

        private SoundLayer? Apply(SoundLayer layer)
        {
            if (layer.Performance is {Length: >0})
            {
                // A failed part must not leave the first walker playing alone.
                return layer with {Files=[],FallbackFiles=null,Switches=null,Pulses=1,Repeat="once",Variation=null};
            }
            var loop = layer.Kind=="background" && layer.Repeat=="loop";
            var files = Resolve(layer.Files,loop);
            if (files.Length==0) return null;
            var fallback = Resolve(layer.FallbackFiles ?? [],loop).Except(files,StringComparer.Ordinal).ToArray();
            var switches = layer.Switches?.Select(s=>s with {Files=Resolve(s.Files,true)})
                .Where(s=>s.Files.Length>0).ToArray();
            var result = layer with
            {
                Gain=loop && SoundDirector.CueId(layer.Key) is "room" or "ventilation" ? layer.Gain*roomLevel : layer.Gain,
                Files=files, FallbackFiles=fallback.Length==0 ? null : fallback,
                Switches=switches is {Length: >0} ? switches : null
            };
            // A whole recorded phrase already includes its contacts. Leave
            // environmental rolls on their separate intermittent clock.
            return layer.Kind=="effect" && !SoundDirector.IsPageOrRingSeries(layer) &&
                files.Any(Generated) && !layer.Files.Any(Generated)
                ? result with { Repeat="once", Pulses=1, Variation=null } : result;
        }

        internal SoundPlaylist Apply(SoundPlaylist plan)
        {
            var layers = plan.Layers.Select(Apply).OfType<SoundLayer>().ToArray();
            return plan with
            {
                Layers = layers.Where(layer=>!layer.Texture || layers.Any(parent=>
                    !parent.Texture && parent.Key+"-texture"==layer.Key && !parent.Files.Any(Generated) &&
                    !parent.Files.Intersect(layer.Files,StringComparer.Ordinal).Any())).ToArray(),
                Ambient = Resolve(plan.Ambient,loop:!plan.Layers.Any(l=>l.Kind=="background" && l.Repeat!="loop" &&
                    l.Files.Intersect(plan.Ambient,StringComparer.Ordinal).Any())),
                Effect = Resolve(plan.Effect,loop:false)
            };
        }
    }
}
