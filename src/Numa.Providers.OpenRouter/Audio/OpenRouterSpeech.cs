using System.Data.Common;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Numa.Web.Services;

public sealed record SpeechAudio(byte[] Data, string MediaType, bool Directed);

// Speech responses contain audio bytes. Neither chat prompts nor the manuscript
// style model participate in this request.
public sealed partial class OpenRouterSpeech(IHttpClientFactory clients, IConfiguration config,
    IModelTaskSettings models, OpenRouterRequestGate gate, ILogger<OpenRouterSpeech> logger) : IDisposable
{
    internal const string Endpoint = "https://openrouter.ai/api/v1/audio/speech";
    private const int AudioLimit = 4 * 1024 * 1024;
    private readonly SemaphoreSlim capacity = new(2);
    private readonly SemaphoreSlim catalogue = new(1);
    private SpeechModel? current, previous;
    private readonly MemoryCache switched = new(new MemoryCacheOptions { SizeLimit = 256 });
    private sealed class DeclinedSpeechException() : HttpRequestException("The selected voice could not read this line.");
    private string? ApiKey => string.IsNullOrWhiteSpace(config["Numa:Ai:ApiKey"])
        ? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY") : config["Numa:Ai:ApiKey"];
    public bool Enabled => bool.TryParse(config["Numa:Ai:Tasks:TextToSpeech:Enabled"] ?? config["Numa:Ai:Enabled"],
        out var enabled) && enabled && !string.IsNullOrWhiteSpace(ApiKey);

    public async Task<SpeechAudio?> SpeakAsync(ReadingSpeechRequest speech, CancellationToken token, Guid playback = default)
    {
        if (!Enabled || !speech.IsValid || !await capacity.WaitAsync(0, token)) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            var settings = await models.GetAsync(StoryTask.TextToSpeech,limit.Token);
            using var client = clients.CreateClient(nameof(OpenRouterSpeech));
            var alternate = settings.AdultModel;
            bool eligible = speech.Age is not ("child" or "teen") &&
                alternate is { Length: >0 and <=200 } && ModelId().IsMatch(alternate) &&
                !string.Equals(settings.Model,alternate,StringComparison.OrdinalIgnoreCase);
            // Keep the replacement for this speaker and playback only. Neither
            // the playback ID nor the opaque cast key leaves the local server.
            var route = (playback,speech.Key,speech.Locale,settings.Model,alternate);
            if (eligible && playback!=Guid.Empty && switched.TryGetValue(route,out _))
                return await RenderAsync(client,alternate!,speech,limit.Token);
            try { return await RenderAsync(client,settings.Model,speech,limit.Token); }
            catch (DeclinedSpeechException) when (eligible)
            {
                limit.Token.ThrowIfCancellationRequested();
                var clip=await RenderAsync(client,alternate!,speech,limit.Token,fallback: true);
                if (clip!=null && playback!=Guid.Empty)
                    switched.Set(route,true,new MemoryCacheEntryOptions().SetSize(1).SetSlidingExpiration(TimeSpan.FromMinutes(15)));
                return clip;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or DbException or
            InvalidOperationException or KeyNotFoundException or FormatException or ModelReservationException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            logger.LogWarning("Speech model unavailable ({Failure}).", ex.GetType().Name);
            return null;
        }
        finally { capacity.Release(); }
    }

    private async Task<SpeechAudio?> RenderAsync(HttpClient client,string id,ReadingSpeechRequest speech,CancellationToken token,
        bool fallback = false)
    {
        using var activity = StoryMetrics.Provider(StoryTask.TextToSpeech, id)?.SetTag("outcome", "unusable");
        var model = await DescribeAsync(id, client, token);
        var fields = new Dictionary<string, string>
        {
            ["model"] = model.Id, ["input"] = speech.Text,
            ["voice"] = model.Select(speech), ["response_format"] = model.Format
        };
        if (model.Directions) fields["instructions"] = Directions(speech);
        using var result = await gate.SendAsync(async (_, ct) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey?.Trim());
            request.Content = JsonContent.Create(fields);
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }, 0, AudioLimit, token, task: StoryTask.TextToSpeech, activity: activity, fallback: fallback);
        if (await MediaRefusal.IsModelRefusalAsync(result,token)) throw new DeclinedSpeechException();
        result.EnsureSuccessStatusCode();
        var data = await result.Content.ReadAsByteArrayAsync(token);
        var type = result.Content.Headers.ContentType?.MediaType;
        if (model.Format == "wav" && type is "audio/wav" or "audio/x-wav" or "audio/wave" &&
            data.Length > 44 && data.AsSpan().StartsWith("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WAVE"u8))
        {
            activity?.SetTag("outcome", "usable");
            return new(data, "audio/wav", model.Directions);
        }
        if (model.Format == "mp3" && type is "audio/mpeg" or "audio/mp3" && data.Length > 10 &&
            (data.AsSpan().StartsWith("ID3"u8) || data[0] == 255 && (data[1] & 0xe0) == 0xe0))
        {
            activity?.SetTag("outcome", "usable");
            return new(data, "audio/mpeg", model.Directions);
        }
        return null;
    }

    private static string Directions(ReadingSpeechRequest line)
    {
        var direction = line.IsNarrator
            ? "Use a calm, gender-neutral audiobook voice, an even unhurried pace and natural pauses."
            : (line.Delivery switch
            {
                "whisper" => "Whisper quietly and close to the listener.",
                "shout" => "Project a strong, urgent call without distortion.",
                "hesitate" => "Speak tentatively with brief pauses between phrases.",
                "strain" => "Use short, effortful breaths and a strained voice.",
                "interrupt" => "Cut in with a quick, decisive onset.",
                "overlap" => "Speak quickly as if trying to get a word in.",
                "indirect" => "Use a restrained, oblique tone.",
                "embarrassed" => "Start tentatively and finish quietly, with a slight catch in the voice.",
                "angry" => "Use clipped consonants and controlled anger without shouting.",
                "exhausted" => "Speak slowly with tired, short phrases.",
                "authoritative" => "Speak deliberately, with a firm falling cadence.",
                _ => $"Speak with a {line.Delivery} delivery."
            }) +
                (line.Register is int register ? $" Use a relative vocal register of {register} on a scale from 0 (low) to 100 (high)." :
                    line.Range == "unknown" ? "" : $" Use a {line.Range} register.") +
                (line.Age == "unknown" ? "" : $" Voice age group: {line.Age}.");
        direction += line.Take switch
        {
            1 => " Hold the voice back and leave a little space around the words.",
            2 => " Answer promptly with short, clipped syllables.",
            3 => " Sound tentative and let the last word fall away quietly.",
            4 => " Weigh the words, then give a steady, deliberate answer.",
            _ => ""
        };
        return direction + (line.Locale is null ? "" : $" Use pronunciation appropriate to {line.Locale}.") +
            " Read the supplied text verbatim, without additions.";
    }

    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9._-]*/[a-zA-Z0-9][a-zA-Z0-9._:-]*\z")]
    private static partial Regex ModelId();

    // Keep at most two sets of public model capabilities. Each model
    // selects its own voice, audio format and supported instructions.
    private async Task<SpeechModel> DescribeAsync(string id, HttpClient client, CancellationToken token)
    {
        if (!ModelId().IsMatch(id)) throw new FormatException();
        await catalogue.WaitAsync(token);
        try
        {
            if (current?.Id == id) return current;
            if (previous?.Id == id)
            {
                (current,previous)=(previous,current);
                return current;
            }
            using var response = await client.GetAsync($"{Endpoint}/models/{id}", HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024, token);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
            var root = doc.RootElement;
            if (root.GetProperty("id").GetString() != id) throw new FormatException();
            var parameters = root.GetProperty("output_modalities").EnumerateArray()
                .First(m => m.GetProperty("type").GetString() == "speech").GetProperty("supported_parameters");
            var formats = parameters.GetProperty("response_format").GetProperty("values").EnumerateArray()
                .Select(v => v.GetString()).ToArray();
            var format = formats.Contains("mp3") ? "mp3" : formats.Contains("wav") ? "wav" : throw new FormatException();
            var voices = parameters.GetProperty("voice").GetProperty("values").EnumerateArray()
                .Select(v => v.GetString()).OfType<string>().Where(v => v.Length is > 0 and <= 200)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (voices.Length == 0) throw new FormatException();
            previous=current;
            return current = new(id, voices, format, parameters.TryGetProperty("instructions", out _));
        }
        finally { catalogue.Release(); }
    }

    private sealed record SpeechModel(string Id, string[] Voices, string Format, bool Directions)
    {
        public string Select(ReadingSpeechRequest line)
        {
            var candidates = Voices;
            if (line.Locale is { } locale)
            {
                var regional = Voices.Where(v => v.StartsWith(locale + "-", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (regional.Length != 0) candidates = regional;
            }
            if (Id == "hexgrad/kokoro-82m")
            {
                var name = KokoroVoices.SinglePreset(line);
                return name != null && Voices.Contains(name) ? name : throw new FormatException();
            }
            var narrator = candidates.Contains("Schedar") ? "Schedar" : candidates[0];
            if (line.Key is not { } key || candidates.Length == 1) return narrator;
            var pool = candidates.Where(v => v != narrator).ToArray();
            // The named Gemini voices are also used by other models in the
            // family. Intersect with the live list before choosing any preset.
            string[] preferred = (line.Age, line.Range) switch
            {
                ("child" or "teen", "masculine") => ["Puck", "Fenrir"],
                ("child" or "teen", _) => ["Leda", "Zephyr", "Callirrhoe"],
                (_, "masculine") => ["Charon", "Orus", "Algieba", "Iapetus", "Achird", "Alnilam", "Enceladus", "Rasalgethi"],
                (_, "feminine") => ["Kore", "Aoede", "Despina", "Sulafat", "Gacrux", "Erinome", "Vindemiatrix", "Achernar"],
                _ => []
            };
            var matched = preferred.Intersect(pool).ToArray();
            if (matched.Length > 0) pool = matched;
            return pool[Convert.ToUInt32(key[..Math.Min(key.Length, 8)], 16) % pool.Length];
        }
    }

    public void Dispose()
    {
        capacity.Dispose();
        catalogue.Dispose();
        switched.Dispose();
    }
}
