using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

public sealed class ElevenLabsBalance(IHttpClientFactory clients, IConfiguration config)
{
    private const int MaximumBytes = 64 * 1024;
    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 16 };

    // Only the remaining included credits are relevant. Ignore extensions,
    // invoice details and any other account information in the response.
    public async Task<int?> RemainingAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var key = ContextSoundEffects.ApiKey(config);
        if (string.IsNullOrWhiteSpace(key)) return null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var client = clients.CreateClient(nameof(ContextSoundEffects));
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.elevenlabs.io/v1/user/subscription");
            request.Headers.Add("xi-api-key", key);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaximumBytes) return null;
            await response.Content.LoadIntoBufferAsync(MaximumBytes, timeout.Token);
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token), Options);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("character_limit", out var limit) || limit.ValueKind != JsonValueKind.Number ||
                !limit.TryGetInt32(out var included) || included < 0 ||
                !root.TryGetProperty("character_count", out var count) || count.ValueKind != JsonValueKind.Number ||
                !count.TryGetInt32(out var used) || used < 0) return null;
            return Math.Max(0, included - used);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or FormatException) { return null; }
    }
}
