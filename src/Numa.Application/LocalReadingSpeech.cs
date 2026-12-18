using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using MisakiSharp;

namespace Numa.Web.Services;

public enum LocalSpeechStatus { Ready, Invalid, Unsupported, Unavailable, Busy }

// The reader only consumes prepared takes. Never write arbitrary playback
// requests, custom turns, or text from a private reading to the library.
public sealed class LocalReadingSpeech(string? folder, ILogger<LocalReadingSpeech> logger) : IDisposable
{
    private const int SampleRate = 24000;
    private readonly PreparedSpeech? library = folder is null ? null : new(folder);
    private readonly SemaphoreSlim capacity = new(2);
    private readonly SemaphoreSlim worker = new(1);
    private Kokoro? engine;

    public async Task<(LocalSpeechStatus Status, byte[]? Wave)> SpeakAsync(
        ReadingSpeechRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!request.IsValid) return (LocalSpeechStatus.Invalid, null);
        if (library != null && await library.ReadAsync(request, token) is { } take)
            return (LocalSpeechStatus.Ready, take);
        return await RenderAsync(request, token);
    }

    internal async Task<(LocalSpeechStatus Status, byte[]? Wave)> RenderAsync(
        ReadingSpeechRequest request, CancellationToken token, bool offline = false, float retakeSpeed = 1)
    {
        token.ThrowIfCancellationRequested();
        if (!request.IsValid) return (LocalSpeechStatus.Invalid, null);
        if (NeuralVoice.Select(request) is not { } voice) return (LocalSpeechStatus.Unsupported, null);
        if (offline && retakeSpeed is >= .9f and <= 1.1f && retakeSpeed != 1)
            voice = voice with { Speed = voice.Speed * retakeSpeed };
        if (folder is null || !File.Exists(Path.Combine(folder, Kokoro.ModelFile)))
            return (LocalSpeechStatus.Unavailable, null);

        // At most one inference and one waiting reader. Cancelling a page stops
        // both queued work and a running ONNX job.
        if (!await capacity.WaitAsync(0, token)) return (LocalSpeechStatus.Busy, null);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        // A low-priority offline job can be descheduled by a busy workstation.
        // Keep the interactive timeout independent of the production deadline.
        limit.CancelAfter(TimeSpan.FromSeconds(offline ? 120 : 20));
        try
        {
            await worker.WaitAsync(limit.Token);
            try
            {
                engine ??= new Kokoro(folder);
                var wave = engine.Render(request.Text, voice, limit.Token);
                limit.Token.ThrowIfCancellationRequested();
                return wave is null ? (LocalSpeechStatus.Invalid, null) : (LocalSpeechStatus.Ready, wave);
            }
            finally { worker.Release(); }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            token.ThrowIfCancellationRequested();
            // The phonemizer may include input in its exceptions. Log only the failure type.
            logger.LogWarning("Local reading voice unavailable ({Failure})", ex.GetType().Name);
            return (LocalSpeechStatus.Unavailable, null);
        }
        finally { capacity.Release(); }
    }

    public void Dispose()
    {
        engine?.Dispose();
        worker.Dispose();
        capacity.Dispose();
    }

    internal static EnglishG2P EnglishPronunciation(bool british) => new(EnglishG2P.DefaultTagger, british);

    private sealed class Kokoro : IDisposable
    {
        internal const string ModelFile = "onnx/model_quantized.onnx";
        private const int Dimensions = 256;
        private readonly string folder;
        private readonly InferenceSession session;
        private readonly Dictionary<char, long> alphabet;
        private readonly Dictionary<string, byte[]> profiles = new();
        private readonly Dictionary<string, EspeakG2P> dictionaries = new();
        private readonly Lazy<EnglishG2P> american = new(() => EnglishPronunciation(false));
        private readonly Lazy<EnglishG2P> british = new(() => EnglishPronunciation(true));

        internal Kokoro(string folder)
        {
            this.folder = folder;
            using var tokenizer = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "tokenizer.json")));
            alphabet = tokenizer.RootElement.GetProperty("model").GetProperty("vocab")
                .EnumerateObject().ToDictionary(p => p.Name.Single(), p => p.Value.GetInt64());
            using var options = new SessionOptions
            {
                InterOpNumThreads = 1, IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount),
                EnableMemoryPattern = false
            };
            options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
            session = new InferenceSession(Path.Combine(folder, ModelFile), options);
        }

        private string Phonemes(string text, string language)
        {
            if (language == "en-us") return american.Value.Phonemize(text).Phonemes;
            if (language == "en-gb") return british.Value.Phonemize(text).Phonemes;
            if (language == "ja") return JapaneseG2P.Phonemize(text);
            if (!dictionaries.TryGetValue(language, out var dictionary))
                dictionaries.Add(language, dictionary = new EspeakG2P(language));
            return dictionary.Phonemize(text);
        }

        private ReadOnlySpan<float> Vector(string name, int length)
        {
            if (!profiles.TryGetValue(name, out var data))
            {
                data = File.ReadAllBytes(Path.Combine(folder, "voices", name + ".bin"));
                if (data.Length != 510 * Dimensions * sizeof(float)) throw new InvalidDataException();
                profiles.Add(name, data);
            }
            return MemoryMarshal.Cast<byte, float>(data.AsSpan()).Slice((length - 1) * Dimensions, Dimensions);
        }

        internal byte[]? Render(string text, NeuralVoice voice, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var phones = Phonemes(text.ReplaceLineEndings(" ").Trim(), voice.Language);
            var ids = phones.Where(alphabet.ContainsKey).Select(c => alphabet[c]).ToArray();
            // Decline overlong phoneme expansions instead of silently truncating the line.
            if (ids.Length is 0 or > 510 || !phones.Any(char.IsLetter)) return null;
            var first = Vector(voice.First, ids.Length);
            var second = Vector(voice.Second, ids.Length);
            var blend = new float[Dimensions];
            for (var i = 0; i < blend.Length; i++)
                blend[i] = first[i] * voice.Weight + second[i] * (1 - voice.Weight);

            using var input = OrtValue.CreateTensorValueFromMemory<long>([0, .. ids, 0], [1, ids.Length + 2]);
            using var style = OrtValue.CreateTensorValueFromMemory(blend, [1, Dimensions]);
            using var speed = OrtValue.CreateTensorValueFromMemory<float>([voice.Speed], [1]);
            using var options = new RunOptions();
            // Return idle audio work buffers while the reader is paused on a decision.
            options.AddRunConfigEntry("memory.enable_memory_arena_shrinkage", "cpu:0");
            using var registration = token.Register(() => options.Terminate = true);
            token.ThrowIfCancellationRequested();
            using var output = session.Run(options, new Dictionary<string, OrtValue>
            {
                ["input_ids"] = input, ["style"] = style, ["speed"] = speed
            }, ["waveform"]);
            var samples = output[0].GetTensorDataAsSpan<float>();
            return samples.Length is > 0 and <= SampleRate * 60 ? Wave(samples) : null;
        }

        public void Dispose() => session.Dispose();
    }

    // One gain for the whole take preserves expressive dynamics. Apply -1 dBFS
    // headroom only to near-full-scale audio, before reducing it to PCM16.
    public static byte[] Wave(ReadOnlySpan<float> samples)
    {
        if (samples.Length is 0 or > SampleRate * 60) throw new ArgumentOutOfRangeException(nameof(samples));
        float peak = 0;
        foreach (var sample in samples)
        {
            if (!float.IsFinite(sample)) throw new InvalidDataException("Non-finite voice sample.");
            peak = Math.Max(peak, Math.Abs(sample));
        }
        const float target = .89125094f;
        float gain = peak >= .96f ? target / peak : 1f;
        var bytes = new byte[44 + samples.Length * 2];
        using var writer = new BinaryWriter(new MemoryStream(bytes));
        writer.Write("RIFF"u8);
        writer.Write(bytes.Length - 8);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SampleRate);
        writer.Write(SampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(bytes.Length - 44);
        for (var i = 0; i < samples.Length; i++)
        {
            var value = (short)(samples[i] * gain * short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(44 + 2 * i), value);
        }
        return bytes;
    }
}
