using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using StbImageSharp;

namespace Numa.Web.Services;

public sealed partial class OpenRouterImages(HttpClient client, OpenRouterRequestGate? requestGate = null, IGeneratedImageCache? cache = null,
    IConfiguration? config = null, AiCreditAccess? creditAccess = null, IAiCreditStore? creditStore = null)
{
    private readonly OpenRouterRequestGate gate = requestGate ?? new();
    private const int ImageLimit = 12 * 1024 * 1024;
    private const int ResponseLimit = 17 * 1024 * 1024;

    public Task<CandidateImage> GenerateAsync(string model, string key, string brief, CancellationToken token = default) =>
        GenerateAsync(model, key, brief, null, token);

    public Task<CandidateImage> GenerateAsync(string model, string key, string brief, string? quality, CancellationToken token = default) =>
        GenerateAsync(model, key, brief, quality, null, [], token);

    public Task<CandidateImage> GenerateCachedAsync(string scope,string model,string key,string brief,string? quality,string? aspectRatio,
        IReadOnlyList<byte[]> referenceJpegs,CancellationToken token,Func<CancellationToken,Task<byte[]?>>? importExisting = null)
    {
        var hash = RequestHash(scope,model,brief,quality,aspectRatio,referenceJpegs);
        return cache is null ? CreateAsync(token) : cache.GetOrCreateImageAsync(hash,CreateAsync,token);

        async Task<CandidateImage> CreateAsync(CancellationToken ct)
        {
            if (importExisting is not null && await importExisting(ct) is { } prior)
                return ValidateImage(prior,mime:null) with { Reused = true };
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("Set Numa:Ai:ApiKey or OPENROUTER_API_KEY before generating an image.");
            return await GenerateAsync(model,key,brief,quality,aspectRatio,referenceJpegs,ct);
        }
    }

    private static byte[] RequestHash(string scope,string model,string brief,string? quality,string? aspectRatio,
        IReadOnlyList<byte[]> referenceJpegs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        return SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            format = "numa-openrouter-image-v1", scope, model, brief, quality, aspectRatio,
            references = referenceJpegs.Select(bytes => Convert.ToHexString(SHA256.HashData(bytes))).ToArray()
        }));
    }

    public async Task<CandidateImage> GenerateAsync(string model, string key, string brief, string? quality,
        string? aspectRatio, IReadOnlyList<byte[]> referenceJpegs, CancellationToken token = default) =>
        (await GenerateCoreAsync(model,key,brief,quality,aspectRatio,referenceJpegs,null,token)).Image;

    private async Task<(CandidateImage Image, string? GenerationId)> GenerateCoreAsync(string model, string key, string brief,
        string? quality, string? aspectRatio, IReadOnlyList<byte[]> referenceJpegs, string? providerTag, CancellationToken token,
        (int Width, int Height)? minimumSize = null, bool fallback = false)
    {
        using var activity = StoryMetrics.Provider(StoryTask.Image, model)?.SetTag("outcome", "unusable");
        if (!string.IsNullOrEmpty(quality) && quality is not ("auto" or "low" or "medium" or "high" or "xhigh" or "max"))
            throw new FormatException("Invalid image quality.");
        var references = referenceJpegs.Count == 0 ? null : referenceJpegs.Select(bytes =>
            new { type = "image_url", image_url = new { url = (Png(bytes) ? "data:image/png;base64," : "data:image/jpeg;base64,") +
                Convert.ToBase64String(bytes) } }).ToArray();
        using var response = await gate.SendAsync(async (_, ct) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://openrouter.ai/api/v1/images");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            request.Content = JsonContent.Create(new { model, prompt = brief, n = 1, output_format = "png", response_format = "b64_json", quality,
                aspect_ratio = aspectRatio, input_references = references,
                provider = providerTag is null ? null : new { only = new[] { providerTag }, allow_fallbacks = false } },
                options: new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }, 0, ResponseLimit, token, task: StoryTask.Image, activity: activity, fallback: fallback);
        if (response.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.UnprocessableEntity &&
            await MediaRefusal.IsModelRefusalAsync(response,token)) throw new DeclinedImageException(response.StatusCode);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"OpenRouter returned HTTP {(int)response.StatusCode}. Check the chosen image model and account.", null, response.StatusCode);
        // The gate has buffered the successful response. Keep completed work if the caller cancels during decoding.
        await using var stream = await response.Content.ReadAsStreamAsync(CancellationToken.None);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: CancellationToken.None);
        var root = json.RootElement;
        var cost = ProviderUsage.Record(root, StoryTask.Image, activity);
        if (MediaRefusal.IsModelRefusal(root)) throw new DeclinedImageException(response.StatusCode);
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var images) ||
            images.ValueKind != JsonValueKind.Array || images.GetArrayLength() != 1)
            throw new FormatException("Expected one image in the OpenRouter response.");
        var first = images[0];
        if (first.ValueKind != JsonValueKind.Object || !first.TryGetProperty("b64_json", out var inline) ||
            inline.ValueKind != JsonValueKind.String)
            throw new FormatException("The response did not contain an inline base64 image.");
        var encoded = inline.GetString()!;
        if (encoded.Length == 0 || encoded.Length > 4 * ((ImageLimit + 2) / 3))
            throw new FormatException("Candidate exceeds the 12 MiB image limit or has no data.");
        byte[] bytes = Convert.FromBase64String(encoded);
        var mime = first.TryGetProperty("media_type", out var media) && media.ValueKind == JsonValueKind.String
            ? media.GetString() : null;
        var generationId = response.Headers.TryGetValues("X-Generation-Id",out var identifiers) ? identifiers.FirstOrDefault() : null;
        var image = ValidateImage(bytes,mime,minimumSize) with { CostUsd = cost };
        activity?.SetTag("outcome", "usable");
        return (image,generationId is { Length: >0 and <=200 } ? generationId : null);
    }

    public static void ValidateReference(byte[] bytes,string mime = "image/jpeg") => ValidateImage(bytes,mime);

    private static bool Png(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]);

    private static CandidateImage ValidateImage(byte[] bytes,string? mime,(int Width, int Height)? minimumSize = null)
    {
        if (bytes.Length == 0 || bytes.Length > ImageLimit)
            throw new FormatException("Invalid candidate image size.");
        string extension;
        if (Png(bytes) &&
            bytes.AsSpan().EndsWith((ReadOnlySpan<byte>)[0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130]) &&
            mime is null or "image/png")
            extension = ".png";
        else if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[255, 216, 255]) &&
                 bytes.AsSpan().EndsWith((ReadOnlySpan<byte>)[255, 217]) && mime is null or "image/jpeg")
            extension = ".jpg";
        else
            throw new FormatException("Expected a complete PNG or JPEG with a matching media type.");
        using var picture = new MemoryStream(bytes, writable: false);
        var info = ImageInfo.FromStream(picture) ?? throw new FormatException("Unreadable image header.");
        if (info.Width < 1 || info.Height < 1 || info.Width > 8192 || info.Height > 8192 ||
            (long)info.Width * info.Height > 24_000_000)
            throw new FormatException("Image dimensions exceed the supported bounds.");
        if (minimumSize is { } minimum && (info.Width < minimum.Width || info.Height < minimum.Height))
            throw new InvalidDataException("The generated contact sheet is too small to illustrate the edition.");
        picture.Position = 0;
        try { _ = ImageResult.FromStream(picture, ColorComponents.Grey); }
        catch (InvalidOperationException ex) { throw new FormatException("The raster image did not decode.", ex); }
        return new(extension, bytes);
    }
}
