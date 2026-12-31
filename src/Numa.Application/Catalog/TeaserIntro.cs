using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace Numa.Web.Services;

// Sequence-wide tracks belong to the reading intro, never to an individual Shop film.
public sealed record TeaserIntro(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? VoiceoverSha256 = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ScoreSha256 = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SubtitlesSha256 = null)
{
    public const string Voiceover = "voiceover.mp3";
    public const string Score = "score.mp3";
    public const string Subtitles = "subtitles.vtt";
    public static IReadOnlyList<string> TrackNames { get; } = [Voiceover, Score, Subtitles];
    internal const int SubtitleLimit = 128 * 1024;

    public string? HashFor(string name) => name switch
    {
        Voiceover => VoiceoverSha256,
        Score => ScoreSha256,
        Subtitles => SubtitlesSha256,
        _ => null
    };

    internal IEnumerable<(string Name, string Hash)> Files()
    {
        foreach (var name in TrackNames)
            if (HashFor(name) is { } hash) yield return (name, hash);
    }

    public void Validate()
    {
        if (VoiceoverSha256 == null && ScoreSha256 == null && SubtitlesSha256 == null ||
            Files().Any(file => !EditionTeaser.ValidHash(file.Hash)))
            throw new InvalidDataException("A teaser intro needs a checksum for each approved track.");
    }

    internal TeaserIntroMedia Media(string path)
    {
        string? Url(string name) => HashFor(name) is { } hash ? $"{path}/intro/{hash}/{name}" : null;
        return new(Url(Voiceover), Url(Score), Url(Subtitles));
    }

    // Keep the accepted WebVTT subset small: plain text, an optional cue ID, and
    // ordered non-overlapping intervals. Layout is controlled by the reader.
    internal static void CheckSubtitles(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > SubtitleLimit || !System.Text.Unicode.Utf8.IsValid(bytes))
            throw new InvalidDataException("Expected UTF-8 WebVTT subtitles up to 128 KiB.");
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[Encoding.UTF8.Preamble.Length..];
        using var lines = new StringReader(Encoding.UTF8.GetString(bytes));
        if (lines.ReadLine() != "WEBVTT" || lines.ReadLine() != "")
            throw new InvalidDataException("Expected a WEBVTT header followed by a blank line.");

        var previousEnd = TimeSpan.Zero;
        var count = 0;
        while (lines.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            if (!line.Contains("-->", StringComparison.Ordinal))
            {
                if (line.Length > 80 || line.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
                    throw new InvalidDataException("Invalid WebVTT cue identifier.");
                line = lines.ReadLine() ?? "";
            }
            if (++count > 1024 || line.Split(" --> ", StringSplitOptions.None) is not [var from, var to] ||
                !Timestamp(from, out var start) || !Timestamp(to, out var end) || start < previousEnd || end <= start)
                throw new InvalidDataException("Invalid or overlapping WebVTT cue times.");
            previousEnd = end;
            var lineCount = 0;
            while (lines.ReadLine() is { Length: > 0 } caption)
                if (++lineCount > 3 || caption.Length > 240 || string.IsNullOrWhiteSpace(caption) ||
                    caption.Any(char.IsControl) || caption.Contains('<') || caption.Contains("-->", StringComparison.Ordinal))
                    throw new InvalidDataException("Use up to three plain text lines per subtitle.");
            if (lineCount == 0) throw new InvalidDataException("Missing subtitle text.");
        }
        if (count == 0) throw new InvalidDataException("Missing subtitle cues.");

        static bool Timestamp(string text, out TimeSpan value) =>
            TimeSpan.TryParseExact(text, @"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture, out value);
    }
}
