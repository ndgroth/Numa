using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Numa.Web.Services;

public sealed record LocalEmbeddingModel(string Name, string Digest);

public static class OllamaStoryEmbeddings
{
    public static async Task<LocalEmbeddingModel> InstalledAsync(HttpClient http, string model,
        CancellationToken cancellationToken = default, string? distinctFrom = null)
    {
        var installed = await http.GetFromJsonAsync<InstalledModels>("/api/tags", cancellationToken);
        LocalEmbeddingModel RequireLocal(string name)
        {
            var tag = name.Contains(':') ? name : $"{name}:latest";
            var local = installed?.Models?.SingleOrDefault(entry => entry?.Name == tag);
            if (local is not { Size: > 0, Digest.Length: > 0, RemoteHost: null or "", RemoteModel: null or "" })
                throw new InvalidDataException($"Install a local model for {tag} before requesting local inference.");
            return new(local.Name, local.Digest);
        }
        var result = RequireLocal(model);
        if (distinctFrom != null && string.Equals(RequireLocal(distinctFrom).Digest, result.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Independent review requires two distinct installed models.");
        return result;
    }

    public static async Task<float[][]> EmbedAsync(HttpClient http, string model, string[] texts,
        CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsJsonAsync("/api/embed", new { model, input = texts, truncate = false },
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadFromJsonAsync<EmbeddingResponse>(cancellationToken);
        if (payload?.Embeddings is not { Length: > 0 } vectors || vectors.Length != texts.Length ||
            vectors.Any(vector => vector is null || vector.Length == 0 || vector.Length != vectors[0].Length ||
                vector.Any(value => !float.IsFinite(value))))
            throw new InvalidDataException("Ollama returned invalid story embeddings.");
        return vectors;
    }

    public static double Similarity(float[] left, float[] right)
    {
        if (left.Length != right.Length) throw new InvalidDataException("Story embedding dimensions changed.");
        // Ollama /api/embed returns unit-length vectors.
        double score = 0;
        for (var i = 0; i < left.Length; i++) score += left[i] * right[i];
        return score;
    }

    private sealed record EmbeddingResponse(float[][] Embeddings);
    private sealed record InstalledModels(InstalledModel[] Models);
    private sealed record InstalledModel(string Name, long Size, string Digest,
        [property: JsonPropertyName("remote_host")] string? RemoteHost,
        [property: JsonPropertyName("remote_model")] string? RemoteModel);
}
