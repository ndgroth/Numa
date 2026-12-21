using System.Security.Cryptography;
using System.Text;

namespace Numa.Web.Services;

// Some hosted versions of Kokoro only accept a single preset. Keep the same
// language and casting policy even if a weighted blend cannot be requested.
public static class KokoroVoices
{
    public static string? SinglePreset(ReadingSpeechRequest request)
    {
        var blend = NeuralVoice.Select(request) ??
            NeuralVoice.Select(request with { Locale = request.Locale?.Split('-')[0] });
        if (blend is null) return null;
        return blend.Weight >= .50f || blend.First[0] != blend.Second[0] ? blend.First : blend.Second;
    }
}

// Voice features come from Kokoro v1.0. Keep model-specific names out of books.
// Every language has a fixed narration blend. A role's two voices and their
// relative weight depend on its opaque key, independent of order of appearance.
internal sealed record NeuralVoice(string Language, string First, string Second, float Weight, float Speed)
{
    private sealed record Voices(string[] Higher, string[] Lower, string[]? Youthful = null);
    private static readonly Dictionary<string, Voices> Library = new()
    {
        ["en-us"] = new(["af_heart", "af_aoede", "af_bella", "af_kore", "af_nova", "af_sarah", "af_sky"],
            ["am_michael", "am_onyx", "am_fenrir", "am_puck"], ["af_heart", "af_bella", "af_sarah"]),
        ["en-gb"] = new(["bf_emma", "bf_isabella", "bf_alice", "bf_lily"],
            ["bm_george", "bm_fable", "bm_daniel", "bm_lewis"]),
        ["es"] = new(["ef_dora"], ["em_alex"]),
        // The French pack has only one voice. Blend with a lower register,
        // keeping the French phonemes for both parts of the performance.
        ["fr-fr"] = new(["ff_siwis"], ["am_michael", "bm_george"]),
        ["hi"] = new(["hf_alpha", "hf_beta"], ["hm_omega", "hm_psi"]),
        ["it"] = new(["if_sara"], ["im_nicola"]),
        ["ja"] = new(["jf_alpha", "jf_gongitsune", "jf_nezumi", "jf_tebukuro"], ["jm_kumo"]),
        ["pt-br"] = new(["pf_dora"], ["pm_alex"])
    };

    internal static NeuralVoice? Select(ReadingSpeechRequest request)
    {
        var language = request.Locale?.ToLowerInvariant() switch
        {
            null or "en" or "en-us" => "en-us",
            "es-es" => "es", "fr" => "fr-fr", "pt" => "pt-br",
            "hi-in" => "hi", "it-it" => "it", "ja-jp" => "ja",
            var other => other
        };
        if (!Library.TryGetValue(language, out var voices)) return null;
        if (request.Key is null)
            return new(language, voices.Higher[0], voices.Lower[0], .50f, .92f);

        var seed = SHA256.HashData(Encoding.ASCII.GetBytes(request.Key));
        var upper = request.Age == "child" ? voices.Youthful ?? voices.Higher : voices.Higher;
        var higher = upper[seed[0] % upper.Length];
        var lower = voices.Lower[seed[1] % voices.Lower.Length];
        var weight = request.Range switch
        {
            "masculine" when request.Age == "child" => .74f,
            "masculine" when request.Age == "teen" => .26f,
            "masculine" => .12f,
            "feminine" when request.Age == "child" => .92f,
            "feminine" => .88f,
            _ when request.Age == "child" => .83f,
            _ => .50f
        };
        var variation = request.Range == "unknown" && request.Age != "child" ? .40f : .16f;
        weight += (seed[2] / 255f - .5f) * variation;
        if (request.Register is int register) weight = register / 100f;
        var pace = request.Delivery switch
        {
            "gentle" => .94f, "calm" => .93f, "measured" => .90f,
            "whisper" => .88f, "shout" => 1.09f, "hesitate" => .81f, "strain" => .86f,
            "interrupt" => 1.14f, "overlap" => 1.08f, "indirect" => .95f,
            "embarrassed" => .91f, "angry" => 1.08f, "exhausted" => .83f, "authoritative" => .95f,
            "brisk" => 1.10f, "lively" => 1.06f, "firm" => 1.02f, _ => 1f
        };
        // Account for the browser increasing the playback pitch for young voices.
        pace *= request.Age switch { "child" => .91f, "teen" => .98f, _ => 1f };
        pace += (seed[3] / 255f - .5f) * .075f;
        // Keep the cast and register stable. Vary articulation at synthesis,
        // then let the listener's controls and performance envelope follow.
        pace *= request.Take switch { 1 => .915f, 2 => 1.095f, 3 => .955f, 4 => .975f, _ => 1f };
        return new(language, higher, lower, weight, pace);
    }
}
