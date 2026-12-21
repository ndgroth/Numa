using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace Numa.Core;

public sealed partial class Scene
{
    internal IReadOnlySet<(string Cue,int Start)>? OmittedSounds { get; set; }
}

public sealed record PassageSound(int Start, int Length, string Cue)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DescribedSound? Design { get; init; }
}

public sealed record DescribedSound(string Description, string Mode, string? Search = null, int? Seconds = null)
{
    [JsonIgnore]
    public bool IsValid => Description is { Length: >= 4 and <= 200 } &&
        Description.All(c => char.IsAsciiLetterLower(c) || c is ' ' or '-' or ',') &&
        Description.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length is >= 2 and <= 25 &&
        Mode is "once" or "intermittent" or "continuous" &&
        (Seconds is null or >= 1 and <= 12) &&
        (Search is null || Search.Length is >= 5 and <= 55 && Search.All(c => char.IsAsciiLetterLower(c) || c == ' ') &&
            Search.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length is >= 2 and <= 4);
}

public static class StorySound
{
    public const int DescribedFormat = 14;
    public const string Custom = "custom";
    public const string Silence = "silence";
    public const int MaximumPassageSounds = 256;
    public const int MaximumSoundEvidenceLength = 180;
    public static readonly FrozenSet<string> Ambiences = new[]
    {
        Silence, "room", "wind", "birds", "rain", "hearth", "stream", "murmur", "machine", "hoofbeats",
        "coast", "road", "ventilation", "washer", "faucet", "clock", "thunderroll"
    }.ToFrozenSet(StringComparer.Ordinal);
    public static readonly FrozenSet<string> Effects = new[]
    {
        Silence, "footsteps", "shuffle", "door", "glass", "paper", "thunder", "keys", "bell", "pour", "gate", "drawer", "whip",
        "heels", "heeltap", "crop", "snap", "laughter", "femalelaugh", "icebin", "pipes", "refrigerator",
        "inhale", "sigh", "swallow", "fabric", "chair", "stepstop"
    }.ToFrozenSet(StringComparer.Ordinal);

    public static bool IsAudibleCue(string? cue) => cue is not null && cue != Silence &&
        (Ambiences.Contains(cue) || Effects.Contains(cue));

    public static bool IsPassageCue(PassageSound sound, int format) => sound.Design is { } design
        ? format >= DescribedFormat && design.IsValid && (sound.Cue == Custom || IsAudibleCue(sound.Cue))
        : IsAudibleCue(sound.Cue);
}
