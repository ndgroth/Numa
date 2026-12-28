using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Both reading operations share a non-queued local inference slot. Empty
// scores are an abstention. A null result keeps the offline behavior.
internal sealed class OllamaObservations
{
    private static readonly SemaphoreSlim Capacity = new(1, 1);
    private const string Settings = "Numa:Ai:LocalProfiles:";
    private readonly string instruction;
    private readonly object format;
    private readonly bool conduct;
    private readonly int limit;

    internal static string Describe(IEnumerable<ProfileCharacteristic> traits) =>
        string.Join('\n', traits.Select(trait =>
            $"{trait.Key} | {(trait.Directed ? "directed" : "personal")} | " +
            $"{(trait.RequiresExplicitEvidence ? "explicit" : "excerpt")} | {trait.Description ?? trait.Label}"));

    internal OllamaObservations(string instruction, IReadOnlyList<string> keys, bool conduct)
    {
        this.instruction = instruction;
        this.conduct = conduct;
        limit = conduct ? 3 : 4;
        var fields = new Dictionary<string, object>();
        if (conduct) fields.Add("performer", new { type = "string", minLength = 1, maxLength = 120 });
        else
        {
            fields.Add("isReply", new { type = "boolean" });
            fields.Add("speakerView", new { type = "string", @enum = new[] { "expression", "self", "intended", "expected" } });
        }
        fields.Add("trait", new { type = "string", @enum = keys });
        if (conduct) fields.Add("line", new { type = "integer", minimum = 1, maximum = 16 });
        else fields.Add("evidence", new { type = "string", minLength = 1, maxLength = 160 });
        fields.Add("value", new { type = "integer", minimum = 0, maximum = 100 });
        fields.Add("confidence", new { type = "integer", minimum = 1, maximum = 100 });
        var item = new
        {
            type = "object", properties = fields, required = fields.Keys.ToArray(), additionalProperties = false
        };
        format = new
        {
            type = "object",
            properties = new { scores = new { type = "array", maxItems = limit, items = item } },
            required = new[] { "scores" }, additionalProperties = false
        };
    }

    private static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 8, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
    private sealed record Envelope(bool Done, [property: JsonPropertyName("done_reason")] string Reason, string Response);
    private sealed record Analysis<T>(T[] Scores);

    internal async Task<T[]?> ReadAsync<T>(IHttpClientFactory factory, IConfiguration configuration,
        OllamaProfileReader profiles, object input, CancellationToken token) where T : class
    {
        if (!await Capacity.WaitAsync(0, token)) return null;
        try
        {
            if (!profiles.Enabled || !configuration.GetValue(Settings + "ExchangeAnalysis", true) ||
                conduct && !configuration.GetValue(Settings + "ConductAnalysis", true)) return null;
            using var client = factory.CreateClient(OllamaProfileReader.ClientName);
            if (client.BaseAddress is not { IsLoopback: true, UserInfo.Length: 0 }) return null;
            client.MaxResponseContentBufferSize = Math.Min(client.MaxResponseContentBufferSize, 32 * 1024);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            // An ordinary prepared decision is on the page-turn path. A cold
            // local model must not hold up the next chapter while it loads.
            deadline.CancelAfter(TimeSpan.FromMilliseconds(conduct ? 3600 : 8000));
            using var response = await client.PostAsJsonAsync("api/generate", new
            {
                model = profiles.ModelName, system = instruction,
                prompt = JsonSerializer.Serialize(input, Strict),
                format, stream = false, think = false,
                options = new { temperature = 0, num_ctx = 6144, num_predict = 384 }
            }, deadline.Token);
            if (!response.IsSuccessStatusCode) return null;
            var raw = await response.Content.ReadAsByteArrayAsync(deadline.Token);
            if (JsonSerializer.Deserialize<Envelope>(raw, Strict) is not
                { Done: true, Reason: "stop", Response: { Length: > 1 and <= 4096 } json } ||
                JsonSerializer.Deserialize<Analysis<T>>(json, Strict)?.Scores is not { } scores ||
                scores.Length > limit || scores.Any(s => s == null)) return null;
            return scores;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or
            InvalidOperationException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
        finally { Capacity.Release(); }
    }
}
