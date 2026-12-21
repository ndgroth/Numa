using System.Security.Cryptography;
using System.Text;
using Microsoft.ML.OnnxRuntime;

namespace Numa.Web.Services;

public sealed record SpeechRecognitionResult(string Text, double Confidence);

// Audio-only CTC decoding. No prompting, dictionary hints or network access.
// Only the explicit offline editorial command persists a transcript.
public sealed class LocalSpeechRecognition(string? voicesFolder) : IDisposable
{
    internal const string Revision = "wav2vec2-base-960h-int8-cd5040c1-ctc1";
    private const string ModelHash = "cd5040c147381580ed73258143dd8e0c28e800a09e74ee42ee2b3e8cb4d760a3";
    private const string Alphabet = "     etaonihsrdlumwcfgypbvk'xjqz";
    private const int Rate = 16_000;
    private readonly string? path = voicesFolder is null ? null :
        Path.Combine(voicesFolder, "recognition", "wav2vec2-base-960h-int8.onnx");
    private readonly SemaphoreSlim capacity = new(1, 1);
    private InferenceSession? model;
    private bool invalid;
    public bool Available => !invalid && File.Exists(path);

    public async Task<SpeechRecognitionResult?> RecognizeAsync(ReadOnlyMemory<short> pcm, int sampleRate, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (sampleRate is < 8000 or > 48000 || pcm.Length < sampleRate / 20 || pcm.Length > sampleRate * 60 ||
            !Available || !await capacity.WaitAsync(0, token)) return null;
        try
        {
            if (model == null)
            {
                await using var file = File.OpenRead(path!);
                var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token));
                if (hash != ModelHash) { invalid = true; return null; }
                using var settings = new SessionOptions
                {
                    InterOpNumThreads = 1, IntraOpNumThreads = Math.Min(3, Environment.ProcessorCount),
                    EnableMemoryPattern = false
                };
                settings.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
                model = new InferenceSession(path!, settings);
            }
            return Transcribe(model, pcm.Span, sampleRate, token);
        }
        catch (Exception ex) when (ex is OnnxRuntimeException or IOException or UnauthorizedAccessException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
        finally { capacity.Release(); }
    }

    private static SpeechRecognitionResult Transcribe(InferenceSession engine, ReadOnlySpan<short> pcm,
        int sampleRate, CancellationToken token)
    {
        var input = new float[(int)((long)pcm.Length * Rate / sampleRate)];
        double sum = 0, power = 0;
        for (int i = 0; i < input.Length; i++)
        {
            double at = i * (double)sampleRate / Rate;
            int k = (int)at;
            float value = (float)(pcm[k] + (pcm[Math.Min(k+1, pcm.Length-1)] - pcm[k]) * (at-k)) / 32768;
            input[i] = value;
            sum += value;
            power += value * value;
        }
        double mean = sum / input.Length;
        double variance = power / input.Length - mean * mean;
        if (variance < 1e-8) return new("", 0);
        var scale = 1 / Math.Sqrt(variance + 1e-7);
        for (int i = 0; i < input.Length; i++) input[i] = (float)((input[i] - mean) * scale);

        // Bound quadratic attention memory on long takes. Retain half a
        // second of context on each side and count each 20 ms frame once.
        const int window = 16 * Rate, margin = Rate / 2;
        var text = new StringBuilder();
        double confidence = 0;
        int previous = 0, emitted = 0;
        for (int start = 0; start < input.Length; start += window)
        {
            token.ThrowIfCancellationRequested();
            int left = Math.Max(0, start - margin);
            int right = Math.Min(input.Length, start + window + margin);
            using var tensor = OrtValue.CreateTensorValueFromMemory<float>(OrtMemoryInfo.DefaultInstance,
                input.AsMemory(left, right - left), [1, right - left]);
            using var options = new RunOptions();
            using var registration = token.Register(() => options.Terminate = true);
            using var result = engine.Run(options, new Dictionary<string, OrtValue>
            {
                ["input_values"] = tensor
            }, ["logits"]);
            var values = result[0].GetTensorDataAsSpan<float>();
            for (int frame = (start - left) / 320; frame * Alphabet.Length < values.Length &&
                 frame * 320 + left < start + window; frame++)
            {
                var logits = values.Slice(frame * Alphabet.Length, Alphabet.Length);
                int best = 0;
                for (int j = 1; j < logits.Length; j++) if (logits[j] > logits[best]) best = j;
                if (best == previous) continue;
                previous = best;
                if (best < 4) continue;
                if (best == 4 && (text.Length == 0 || text[^1] == ' ')) continue;
                text.Append(Alphabet[best]);
                if (best == 4) continue;
                double denominator = 0;
                foreach (var value in logits) denominator += Math.Exp(value - logits[best]);
                confidence += 1 / denominator;
                emitted++;
            }
        }
        return new(text.ToString().Trim(), emitted == 0 ? 0 : Math.Round(confidence / emitted, 4));
    }

    public void Dispose()
    {
        model?.Dispose();
        capacity.Dispose();
    }
}
