using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using MisakiSharp;

namespace Numa.Web.Services;

internal sealed record Retake(string File, string Sha256, float Speed, string Text, SpeechRecognitionResult Heard,
    SpeechComparison Comparison, bool Improved);
internal sealed record ListeningCheck(SpeechRecognitionResult Heard, SpeechComparison Comparison,
    bool Imported, List<Retake> Candidates);

// Editorial use only. The recognizer itself is stateless and cannot write
// transcripts from the microphone or a reader's live speech requests.
internal sealed partial class SpeechListening(string folder, LocalReadingSpeech renderer, int attempts) : IDisposable
{
    private readonly LocalSpeechRecognition recognizer = new(folder);
    private readonly Lazy<EnglishG2P> american = new(() => LocalReadingSpeech.EnglishPronunciation(false));
    private readonly Lazy<EnglishG2P> british = new(() => LocalReadingSpeech.EnglishPronunciation(true));
    private readonly Dictionary<(bool, string),string> sounds = [];
    internal int Recognized { get; private set; }
    internal int Reused { get; private set; }
    internal int Failed { get; private set; }
    internal bool Available => recognizer.Available;

    [GeneratedRegex(@"\b[A-Z]{5,}\b")]
    private static partial Regex UppercaseWords();

    private string Phonemes(bool uk, string word)
    {
        if (word.Length > 48 || word.Any(char.IsDigit)) return "";
        if (sounds.TryGetValue((uk, word), out var cached)) return cached;
        try
        {
            string phones = (uk ? british : american).Value.Phonemize(word).Phonemes.Replace("ˈ", "").Replace("ˌ", "");
            if (sounds.Count < 20_000) sounds[(uk, word)] = phones;
            return phones;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return ""; }
    }

    private static string ImportMarker(string folder, string sha) =>
        Path.Combine(folder, "recognition", "imports", sha + ".reviewed");

    internal static async Task MarkImportAsync(string folder, byte[] wave, CancellationToken token)
    {
        var path = ImportMarker(folder, Convert.ToHexStringLower(SHA256.HashData(wave)));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, [], token);
    }

    private async Task<SpeechRecognitionResult?> HearAsync(string sha, byte[] wave, CancellationToken token)
    {
        var directory = Path.Combine(folder, "recognition", "transcripts", LocalSpeechRecognition.Revision, sha[..2]);
        var file = Path.Combine(directory, sha + ".json");
        if (File.Exists(file) && new FileInfo(file).Length <= 32_768)
        {
            try
            {
                var saved = JsonSerializer.Deserialize<SpeechRecognitionResult>(await File.ReadAllBytesAsync(file, token),
                    JsonSerializerOptions.Web);
                if (saved is { Text.Length: <= 4096, Confidence: >= 0 and <= 1 })
                {
                    Reused++;
                    return saved;
                }
            }
            catch (JsonException) { /* Replace an invalid cache entry after local recognition. */ }
        }
        var pcm = MemoryMarshal.Cast<byte, short>(wave.AsSpan(44)).ToArray();
        var result = await recognizer.RecognizeAsync(pcm, 24_000, token);
        if (result == null)
        {
            if (!recognizer.Available) throw new IOException("Recognition model unavailable or failed its SHA-256 check.");
            Failed++;
            return null;
        }
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(result, JsonSerializerOptions.Web), token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, file, overwrite: true);
        }
        finally { File.Delete(temporary); }
        if (++Recognized % 25 == 0)
            Console.WriteLine($"Transcribed {Recognized} new recordings locally, reused {Reused} transcripts, {Failed} failures.");
        return result;
    }

    internal async Task<ListeningCheck?> InspectAsync(ReadingSpeechRequest request, string key, string sha, byte[] wave,
        HashSet<string> issues, CancellationToken token)
    {
        if (NeuralVoice.Select(request)?.Language is not ("en-us" or "en-gb"))
        {
            issues.Add("Recognition language unavailable");
            return null;
        }
        var result = await HearAsync(sha, wave, token);
        if (result == null)
        {
            issues.Add("Recognition failed");
            return null;
        }
        bool uk = request.Locale?.ToLowerInvariant() == "en-gb";
        SpeechComparison Score(string transcript) => SpeechComparison.Compare(request.Text, transcript, w => Phonemes(uk, w));
        var comparison = Score(result.Text);
        var check = new ListeningCheck(result, comparison, File.Exists(ImportMarker(folder, sha)), []);
        if (result.Text.Length == 0) issues.Add("No recognized words");
        else if (result.Confidence < .7) issues.Add("Uncertain recognition");
        foreach (var difference in comparison.Differences)
            if (difference.Kind != "Similar sound or spelling") issues.Add(difference.Kind);
        if (attempts == 0 || check.Imported) return check;
        bool failure = issues.Contains("No sustained signal") || issues.Contains("Probable clipping") ||
            result.Text.Length == 0 || result.Confidence >= .7 && (comparison.Substantive >= 2 ||
                issues.Contains("Possible repetition") || issues.Contains("Possible omission") ||
                comparison.Substantive == 1 && comparison.Words <= 3);
        if (!failure) return check;

        // Never mutate an existing take. Keep its explicit delivery, register
        // and variant. Long capitals may have been spelled out as initials.
        var text = UppercaseWords().Replace(request.Text,
            m => m.Value[..1] + m.Value[1..].ToLowerInvariant());
        for (int i = 1; i <= attempts; i++)
        {
            float speed = i switch { 1 => .955f, 2 => 1.045f, _ => .915f };
            var candidateText = i == 2 ? request.Text : text;
            var path = Path.Combine(folder, "retakes", key[..2], $"{key}-{sha[..16]}-v1-{i}.wav");
            byte[] updated;
            if (File.Exists(path))
            {
                try { updated = await PreparedSpeech.ReadWaveAsync(path, token); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    issues.Add("Unreadable retake");
                    continue;
                }
            }
            else
            {
                var rendered = await renderer.RenderAsync(request with { Text = candidateText }, token, offline:true, retakeSpeed:speed);
                if (rendered.Wave == null) { issues.Add("Retake unavailable"); break; }
                updated = rendered.Wave;
                try { await PreparedSpeech.WriteWaveAsync(path, updated, token, overwrite:false); }
                catch (IOException) when (File.Exists(path))
                {
                    // A concurrent chapter can finish the same shared take first.
                    updated = await PreparedSpeech.ReadWaveAsync(path, token);
                }
            }
            var hash = Convert.ToHexStringLower(SHA256.HashData(updated));
            var heard = await HearAsync(hash, updated, token);
            if (heard == null) { issues.Add("Retake recognition failed"); break; }
            var score = Score(heard.Text);
            var levels = SpeechLevels.Measure(MemoryMarshal.Cast<byte,short>(updated.AsSpan(44)));
            var clear = !levels.Concerns(request.Delivery).Any();
            bool improved = clear && heard.Confidence >= .7 && heard.Text.Length > 0 &&
                (score.Substantive < comparison.Substantive || score.Substantive == 0 &&
                    score.WordErrorRate <= comparison.WordErrorRate && issues.Contains("Probable clipping"));
            check.Candidates.Add(new(Path.GetRelativePath(folder, path).Replace('\\', '/'), hash, speed,
                candidateText, heard, score, improved));
            if (improved && score.Substantive == 0) break;
        }
        if (check.Candidates.Any(c => c.Improved)) issues.Add("Improved retake to compare");
        return check;
    }

    public void Dispose() => recognizer.Dispose();
}
