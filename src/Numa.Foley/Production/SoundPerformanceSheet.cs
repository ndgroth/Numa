using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;

namespace Numa.Foley;

public interface ISoundEdition
{
    BookEdition Book { get; }
    string Digest { get; }
}

public sealed record SoundPart(int Track, int AtMs, string RecordingId, double Gain, double Rate,
    double Pan, double ToPan, double Distance, double ToDistance, string Material)
{
    // Omitted on older performances whose behavior is set by the source cue.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mode { get; init; }

    internal bool Valid => Track is >= 0 and <= 2 && AtMs is >= 0 and <= 120000 &&
        Mode is null or "once" or "loop" or "stop" &&
        RecordingId is { Length:64 } && RecordingId.All(c => char.IsAsciiHexDigitLower(c)) &&
        Gain is >= .1 and <= 1 && Rate is >= .7 and <= 1.3 && Pan is >= -.85 and <= .85 &&
        ToPan is >= -.85 and <= .85 && Distance is >= .3 and <= 20 && ToDistance is >= .3 and <= 20 &&
        Material is "neutral" or "marble" or "stone" or "tile" or "wood" or "concrete" or "carpet" or "gravel";
}

public sealed record SoundPerformance(string SceneId,string Key,SoundPart[] Parts)
{
    [JsonIgnore]
    public bool Valid => Parts is { Length: >= 1 and <= SoundPerformanceSheet.MaximumParts } &&
        Parts.All(p => p is { Valid:true } && p.Mode == Parts[0].Mode) &&
        Parts.Select(p => (p.Track,p.AtMs)).Distinct().Count()==Parts.Length &&
        (Parts[0].Mode is null || AdditionalSound() is { Cue:StorySound.Custom } &&
            (Parts[0].Mode == "once" || Parts is [{Track:0,AtMs:0}]));

    // An editor can time an additional sound to an exact span of an existing
    // edition. Both its source range and the edition digest must match.
    public static bool IsMovement(string cue) => cue is "heels" or "footsteps" or "heeltap" or "shuffle" or "stepstop";

    public PassageSound? AdditionalSound() =>
        Key.Split(':') is [var cue,var start,var length] &&
        (StorySound.IsAudibleCue(cue) || cue==StorySound.Custom) &&
        int.TryParse(start,out var offset) && offset>=0 && int.TryParse(length,out var size) &&
        size is >0 and <=StorySound.MaximumSoundEvidenceLength && Key==$"{cue}:{offset}:{size}"
            ? new(offset,size,cue) : null;
}

public interface ISoundPerformanceStore
{
    Task<IReadOnlyList<SoundPerformance>> PerformancesAsync(string digest,string sceneId,CancellationToken token);
}

// Each key addresses one authored occurrence, not every use of a cue in the chapter.
public sealed record SoundPerformanceSheet(int Version,string BookId,string Edition,string Digest,SoundPerformance[] Events)
{
    public const int MaximumParts = 8;
    public const int MaximumEvents = 10_000;

    public static async Task<SoundPerformanceSheet> ReadAsync(string path,CancellationToken token)
    {
        await using var input = File.OpenRead(path);
        if (input.Length is < 2 or > 8*1024*1024) throw new InvalidDataException("Use a sound sheet of up to 8 MiB.");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            AllowDuplicateProperties=false, RespectNullableAnnotations=true, RespectRequiredConstructorParameters=true,
            MaxDepth=8, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
        };
        return await JsonSerializer.DeserializeAsync<SoundPerformanceSheet>(input,options,token)
            ?? throw new InvalidDataException("A sound sheet is required.");
    }

    public void Validate(ISoundEdition book)
    {
        if (Version!=1 || BookId!=book.Book.Id || Edition!=book.Book.Edition || Digest!=book.Digest ||
            Events is not { Length: >0 and <= MaximumEvents } || Events.Any(e=>e is null))
            throw new InvalidDataException("Select a version 1 sound sheet for this exact edition.");
        foreach (var group in Events.GroupBy(e=>e.SceneId))
        {
            var scene = book.Book.FindScene(group.Key) ?? throw new InvalidDataException("Unknown sound scene.");
            var anchors = (scene.PassageSounds ?? []).ToLookup(s=>$"{s.Cue}:{s.Start}",StringComparer.Ordinal);
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in group)
            {
                var anchor=anchors[entry.Key].FirstOrDefault() ?? entry.AdditionalSound();
                if (!entry.Valid || !keys.Add(entry.Key) || keys.Count>StorySound.MaximumPassageSounds ||
                    anchor is null || anchor.Start>scene.Passage.Length-anchor.Length)
                    throw new InvalidDataException($"Invalid or duplicate sound event {group.Key} / {entry.Key}.");
                if (StorySound.Ambiences.Contains(anchor.Cue) && (entry.Parts.Length!=1 || entry.Parts[0].AtMs!=0))
                    throw new InvalidDataException("A background cue needs a single recording at the authored onset.");
            }
        }
    }
}

public sealed record PlaybackPart(int Track,int AtMs,string File,double Gain,double Rate,double Pan,double ToPan,
    double Distance,double ToDistance,string Material);
