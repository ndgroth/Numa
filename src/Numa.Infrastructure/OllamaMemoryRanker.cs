using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Numa.Web.Services;

public sealed class OllamaMemoryRanker(IHttpClientFactory clients, string model, ILogger<OllamaMemoryRanker> logger,
    PostgresReadingStore? database = null)
    : IStoryMemoryRanker, IDisposable
{
    public const string ClientName = "numa-story-embeddings";
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 2048 });

    public async Task<IReadOnlyList<int>> RankAsync(string request, IReadOnlyList<string> candidates, int limit,
        CancellationToken cancellationToken = default)
    {
        if (candidates.Count == 0 || limit <= 0) return [];
        using var http = clients.CreateClient(ClientName);
        try
        {
            var installed = await OllamaStoryEmbeddings.InstalledAsync(http, model, cancellationToken);
            var query = (await OllamaStoryEmbeddings.EmbedAsync(http, installed.Name, [request], cancellationToken))[0];
            if (query.All(value => value == 0)) return [];
            var keys = candidates.Select(candidate => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(candidate)))).ToArray();
            async Task<(int Index, float[] Vector)[]> EncodeAsync(int[] indices)
            {
                var vectors = new (int Index, float[] Vector)[indices.Length];
                var misses = new List<(int Slot, string Key)>();
                for (var slot = 0; slot < indices.Length; slot++)
                {
                    var index = indices[slot];
                    var key = installed.Digest + ":" + query.Length + ":" + keys[index];
                    if (cache.TryGetValue<float[]>(key, out var vector) && vector is not null)
                        vectors[slot] = (index, vector);
                    else misses.Add((slot, key));
                }
                foreach (var batch in misses.Chunk(16))
                {
                    var encoded = await OllamaStoryEmbeddings.EmbedAsync(http, installed.Name,
                        batch.Select(entry => candidates[indices[entry.Slot]]).ToArray(), cancellationToken);
                    for (var i = 0; i < batch.Length; i++)
                    {
                        var entry = batch[i];
                        if (encoded[i].Length != query.Length || encoded[i].All(value => value == 0))
                            throw new InvalidDataException("A story memory has an invalid cosine embedding.");
                        vectors[entry.Slot] = (indices[entry.Slot], encoded[i]);
                        cache.Set(entry.Key, encoded[i], new MemoryCacheEntryOptions().SetSize(1));
                    }
                }
                return vectors;
            }
            if (database is not null)
            {
                try
                {
                    if (await database.MemoryVectorIndexAsync(cancellationToken) is { } index)
                    {
                        var missing = await index.MissingAsync(installed.Digest, query.Length, keys, cancellationToken);
                        var added = await EncodeAsync(missing);
                        var ranked = await index.RankAsync(installed.Digest, keys, query, limit, added, cancellationToken);
                        if (ranked is not null) return ranked;
                    }
                }
                catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
                    error is NpgsqlException or InvalidOperationException or TimeoutException)
                {
                    logger.LogDebug("PostgreSQL story memory ranking unavailable ({ErrorType}).", error.GetType().Name);
                }
            }
            var all = await EncodeAsync(Enumerable.Range(0, candidates.Count).ToArray());
            return all.Select(entry => (entry.Index, Score: OllamaStoryEmbeddings.Similarity(query, entry.Vector)))
                .OrderByDescending(entry => entry.Score).Take(limit).Select(entry => entry.Index).ToArray();
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException)
        {
            logger.LogDebug("Local story memory ranking unavailable ({ErrorType}).", error.GetType().Name);
            return [];
        }
    }

    public void Dispose() => cache.Dispose();
}
