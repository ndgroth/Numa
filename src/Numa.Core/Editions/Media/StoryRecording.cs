using System.Globalization;

namespace Numa.Core;

public readonly record struct StoryRecording(string Cue, int? Chapter)
{
    public const int FormatVersion = 13;
    public const int MaximumFiles = 64;
    // A quarter-hour stereo MP3 at 192 kbit/s is about 20.6 MiB.
    public const int MaximumCatalogueSeconds = 15 * 60;
    public const long MaximumBytes = 24L * 1024 * 1024;
    public const long MaximumTotalBytes = 64L * 1024 * 1024;

    public static string? MediaType(string file) => Path.GetExtension(file) switch
    {
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        _ => null
    };

    public static StoryRecording? Parse(string? file)
    {
        if (file is null || file.Length > 40 || MediaType(file) is null) return null;
        var cue = file[..file.LastIndexOf('.')];
        int? chapter = null;
        if (cue.StartsWith("chapter-",StringComparison.Ordinal))
        {
            var separator = cue.IndexOf('-',8);
            if (separator < 0 ||
                !int.TryParse(cue.AsSpan(8,separator-8),NumberStyles.None,CultureInfo.InvariantCulture,out var number) ||
                number < 1 || cue[8] == '0') return null;
            chapter = number;
            cue = cue[(separator+1)..];
        }
        return StorySound.IsAudibleCue(cue) ? new(cue,chapter) : null;
    }

    public static bool IsAudio(Stream stream, string file)
    {
        if (stream.Length is < 12 or > MaximumBytes) return false;
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        if (MediaType(file) == "audio/wav")
            return header[..4].SequenceEqual("RIFF"u8) && header[8..].SequenceEqual("WAVE"u8);
        if (MediaType(file) != "audio/mpeg") return false;
        if (header[..3].SequenceEqual("ID3"u8))
        {
            var size = 0;
            foreach (var value in header[6..10])
            {
                if (value >= 128) return false;
                size = (size << 7) | value;
            }
            stream.Position = 10L + size + (header[3] == 4 && (header[5] & 16) != 0 ? 10 : 0);
            if (stream.Length - stream.Position < 4) return false;
            stream.ReadExactly(header[..4]);
        }
        // MPEG audio frame sync, with a defined version, layer and sample rate.
        return header[0] == 255 && (header[1] & 224) == 224 && (header[1] & 24) != 8 &&
            (header[1] & 6) != 0 && (header[2] & 12) != 12 && (header[2] & 240) != 240;
    }
}
