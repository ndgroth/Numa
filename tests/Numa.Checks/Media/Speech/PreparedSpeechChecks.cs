using System.Buffers.Binary;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class PreparedSpeechChecks
{
    internal static async Task RunAsync()
    {
        AcousticReview();
        var root = Directory.CreateTempSubdirectory("numa-prepared-speech-");
        try
        {
            var library = new PreparedSpeech(root.FullName);
            var request = new ReadingSpeechRequest("A light in the window.", "en-US", "abc", "feminine", "adult", "firm");
            var path = library.PathFor(request);
            Check.That(Path.GetFileNameWithoutExtension(path) is { Length: 64 } key && key.All(char.IsAsciiHexDigit) &&
                path != library.PathFor(request with { Text = request.Text + " Again." }) &&
                path != library.PathFor(request with { Key = "def" }) &&
                path != library.PathFor(request with { Delivery = "whisper" }) &&
                path != library.PathFor(request with { Register = 58 }),
                "the local take key covers the text, voice, register and performance");

            // No model and no network. A cache miss must not persist a browser request.
            using var speaker = new LocalReadingSpeech(root.FullName, NullLogger<LocalReadingSpeech>.Instance);
            Check.That((await speaker.SpeakAsync(request, default)).Status == LocalSpeechStatus.Unavailable &&
                !root.EnumerateFileSystemInfos().Any(), "live playback cannot write to the prepared speech library");

            var first = Wave(500);
            await library.SaveAsync(request, first, default);
            var performance = await speaker.SpeakAsync(request, default);
            Check.That(performance.Status == LocalSpeechStatus.Ready && first.SequenceEqual(performance.Wave!) &&
                (await speaker.SpeakAsync(request with { Key = "def" }, default)).Status == LocalSpeechStatus.Unavailable,
                "a prepared performance works without its model and only for the matching voice");

            var replacement = Wave(1250);
            await library.SaveAsync(request, replacement, default);
            await Check.ThrowsAsync<InvalidDataException>(() => library.SaveAsync(request, first[..^2], default),
                "a partial replacement cannot overwrite the approved take");
            await Check.ThrowsAsync<OperationCanceledException>(
                () => library.SaveAsync(request, first, new CancellationToken(true)), "a cancelled authoring pass leaves completed work");
            Check.That((await speaker.SpeakAsync(request, default)).Wave!.SequenceEqual(replacement) &&
                root.EnumerateFiles("*", SearchOption.AllDirectories).Single().FullName == path,
                "replacement is atomic, visible on replay and stores no sidecar transcript");
            await File.WriteAllBytesAsync(path, first[..^2]);
            Check.That((await speaker.SpeakAsync(request, default)).Status == LocalSpeechStatus.Unavailable,
                "a damaged recording falls back to live synthesis");
        }
        finally { root.Delete(recursive: true); }
        Console.WriteLine("Passed offline prepared speech, invalidation, privacy and replacement checks.");
    }

    private static void AcousticReview()
    {
        static short Sample(byte[] pcm, int i) => BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(44 + 2 * i));
        var hot = LocalReadingSpeech.Wave([-1.5f, -1.2f, -.75f, 0, .75f, 1.2f, 1.5f]);
        var peak = Sample(hot, 6);
        Check.That(peak is >= 29200 and <= 29205 && Sample(hot, 0) == -peak &&
            Math.Abs(Sample(hot, 4) * 2 - peak) <= 1 && Sample(hot, 5) < peak && Sample(hot, 1) > -peak,
            "near-limit floats receive one gain before PCM conversion without clipping or flattening transients");
        var ordinary = LocalReadingSpeech.Wave([-.95f, .5f, 0f]);
        Check.That(Sample(ordinary, 0) == (short)(-.95f * short.MaxValue) && Sample(ordinary, 1) == 16383 &&
            Sample(ordinary, 2) == 0, "ordinary speech and silence keep their original sample values");
        Check.Throws<InvalidDataException>(() => LocalReadingSpeech.Wave([float.NaN]), "invalid PCM is never cached");
        var samples = new short[24_000 * 4];
        Array.Fill(samples, (short)22);
        samples[10] = short.MaxValue;
        var silent = SpeechLevels.Measure(samples);
        Check.That(silent.ActiveMs == 0 && silent.Concerns("neutral").Contains("No sustained signal"),
            "a click and a DC offset do not count as sustained speech");
        for (int i = 0; i < 12_000; i++)
            samples[16_800+i] = samples[57_600+i] = (short)(4000 * Math.Sin(2 * Math.PI * i / 120));
        var levels = SpeechLevels.Measure(samples);
        Check.That(levels is { LeadMs:700, TailMs:1100, GapMs:1200, GapAtMs:1200, ActiveMs:1000 }
            && levels.ActiveDb is > -22 and < -21 &&
            levels.Concerns("neutral").Contains("Long internal pause") &&
            !levels.Concerns("hesitate").Contains("Long internal pause") &&
            !levels.Concerns("neutral", true).Contains("Long internal pause"),
            "the meter separates edge silence, interior pauses and intentional hesitations");
        Array.Fill(samples, short.MaxValue, 18_000, 6);
        var clipped = SpeechLevels.Measure(samples);
        Check.That(clipped is { FullScaleSamples:7, LongestFlatTop:6, PeakDb:0 } &&
            clipped.Concerns("neutral").Contains("Probable clipping"),
            "a flat top is distinguished from a single full-scale peak");
        Check.That((levels with { ActiveDb = -40 }).Concerns("neutral").Contains("Very low speech level") &&
            !(levels with { ActiveDb = -40 }).Concerns("whisper").Contains("Very low speech level"),
            "quiet delivery is not held to the same floor as normal dialogue");
    }

    private static byte[] Wave(short sample)
    {
        var samples = new float[2400];
        samples[0] = sample / (float)short.MaxValue;
        return LocalReadingSpeech.Wave(samples);
    }
}
