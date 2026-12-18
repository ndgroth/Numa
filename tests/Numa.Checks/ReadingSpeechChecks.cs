using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingSpeechChecks
{
    internal static async Task RunAsync()
    {
        Check.That(SpeechComparison.Compare("“Can’t you see?”", "cant you see").Differences.Count == 0 &&
            SpeechComparison.Compare("I saw the boat", "I saw boat").Differences.Single().Kind == "Possible omission" &&
            SpeechComparison.Compare("Please turn back", "please turn turn back").Differences.Single().Kind == "Possible repetition" &&
            SpeechComparison.Compare("Please turn back", "please turn back turn back").Differences.Any(d => d.Kind == "Possible repetition") &&
            SpeechComparison.Compare("the coast", "the ghost").Substantive == 1 &&
            SpeechComparison.Compare("Blackwater Point", "black water point").Substantive == 0 &&
            SpeechComparison.Compare("colour", "color").Substantive == 0,
            "listening checks distinguish changed words, omissions, repeated phrases and likely spelling differences");
        using var absent = new LocalSpeechRecognition(null);
        Check.That(!absent.Available && await absent.RecognizeAsync(new short[8000], 16000, default) == null,
            "missing recognition models stay offline");
        await Check.ThrowsAsync<OperationCanceledException>(() => absent.RecognizeAsync(new short[8000], 16000, new(true)),
            "cancelled recognition performs no inference");
        const string line = "A bird flew past the window.";
        var narrator = new ReadingSpeechRequest(line, "en");
        var speaker = new ReadingSpeechRequest(line, "en-GB", "bc75d424", "feminine", "adult", "firm");
        Check.That(narrator is { IsNarrator: true, IsValid: true } && speaker is { IsNarrator: false, IsValid: true },
            "narration and dialogue use the same validated, language-aware speech request");
        Check.That(new[]
        {
            speaker with { Key = "name" }, speaker with { Key = "" }, speaker with { Key = new string('a', 65) },
            speaker with { Text = new string('a', 281) }, speaker with { Text = " " }, speaker with { Text = "a\0b" },
            speaker with { Locale = "en/us" }, speaker with { Delivery = "ignore directions" },
            speaker with { Range = "unlisted" }, speaker with { Age = "freeform" },
            speaker with { Take=0 }, speaker with { Take=5 }, narrator with { Take=1 }
        }.All(r => !r.IsValid), "speech requests are bounded and cannot inject custom directions or voice file names");
        Check.Throws<JsonException>(() => JsonSerializer.Deserialize<ReadingSpeechRequest>(
            """{"text":"Read this","notes":"private"}""", JsonSerializerOptions.Web),
            "the speech contract rejects extra context");

        var logger = NullLogger<LocalReadingSpeech>.Instance;
        using var offline = new LocalReadingSpeech(null, logger);
        Check.That((await offline.SpeakAsync(speaker, default)).Status == LocalSpeechStatus.Unavailable &&
            (await offline.SpeakAsync(speaker with { Locale = "de-DE" }, default)).Status == LocalSpeechStatus.Unsupported,
            "a missing model or unsupported language signals fallback without an inference or download");
        await Check.ThrowsAsync<OperationCanceledException>(() => offline.SpeakAsync(narrator, new(true)),
            "stopping the page cancels speech requests before synthesis");

        // Optional locally installed model. CI with no model stays fully offline.
        var folder = NumaDataPaths.Local(AppContext.BaseDirectory, "reading-voices");
        if (!File.Exists(Path.Combine(folder, "onnx", "model_quantized.onnx"))) return;

        using var engine = new LocalReadingSpeech(folder, logger);
        async Task<byte[]> Render(ReadingSpeechRequest request)
        {
            var (status, wave) = await engine.SpeakAsync(request, default);
            Check.That(status == LocalSpeechStatus.Ready && wave is { Length: > 4800 } &&
                wave.AsSpan(0, 4).SequenceEqual("RIFF"u8) && wave.AsSpan(8, 4).SequenceEqual("WAVE"u8) &&
                BinaryPrimitives.ReadInt32LittleEndian(wave.AsSpan(24)) == 24000 &&
                BinaryPrimitives.ReadInt32LittleEndian(wave.AsSpan(40)) == wave.Length - 44 &&
                wave.AsSpan(44).ContainsAnyExcept((byte)0),
                "the local engine produces playable, nonempty 24 kHz PCM");
            return wave!;
        }

        var normal = await Render(narrator);
        using var listener = new LocalSpeechRecognition(folder);
        if (listener.Available)
        {
            var sound = MemoryMarshal.Cast<byte, short>(normal.AsSpan(44)).ToArray();
            var heard = await listener.RecognizeAsync(sound, 24000, default);
            Check.That(heard is { Confidence: > .5 and <= 1 } && SpeechComparison.Compare(line, heard.Text).Substantive <= 2 &&
                await listener.RecognizeAsync(new short[16000], 16000, default) is { Text: "", Confidence: 0 } &&
                await listener.RecognizeAsync(sound, 0, default) is null,
                "offline recognition listens to real synthesized speech and rejects silence and unsupported rates");
        }
        var first = await Render(speaker);
        var second = await Render(speaker with { Key = "946a2b46" });
        var young = await Render(speaker with { Range = "masculine", Age = "child", Delivery = "lively" });
        Check.That(!normal.SequenceEqual(first) && !first.SequenceEqual(second) && !first.SequenceEqual(young),
            "the same text has distinct narration, cast identities and age-appropriate delivery");
        var repeat = await Render(speaker);
        var alternate = await Render(speaker with { Take=2 });
        Check.That(!alternate.SequenceEqual(repeat) && KokoroVoices.SinglePreset(speaker) ==
            KokoroVoices.SinglePreset(speaker with { Take=2 }), "alternate takes change delivery while preserving the actor");
        Check.That(first.SequenceEqual(repeat),
            "returning to a speaker after other dialogue keeps the same performance");
        Console.WriteLine("Passed local neural narration, recurring dialogue voices and fallback checks.");
    }
}
