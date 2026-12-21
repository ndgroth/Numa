using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Numa.Web.Services;

public sealed class OllamaMemoryRanker(IHttpClientFactory clients, string model, ILogger<OllamaMemoryRanker> logger,
    PostgresReadingStore? database = null)
    : IStoryMemoryRanker, IFoleySemanticSearch, IDisposable
{
    public const string ClientName = "numa-story-embeddings";
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 2048 });

    private static string ContentHash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    // Warm the same seven-day cache consulted by SoundCatalogue. A cold library
    // can take several batches. Commit each one so an interruption is resumable.
    public async Task<int> IndexFoleyAsync(CancellationToken cancellationToken = default)
    {
        if (database is null || await database.MemoryVectorIndexAsync(cancellationToken) is not { } index) return 0;
        var texts = await database.SharedFoleyDescriptionsAsync(cancellationToken);
        if (texts.Length == 0) return 0;
        using var http = clients.CreateClient(ClientName);
        if (http.BaseAddress is not { IsLoopback: true, Scheme: "http" })
            throw new InvalidOperationException("Foley indexing requires the local embedding service.");
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http, model, cancellationToken);
        var keys = texts.Select(ContentHash).ToArray();
        // Avoid loading a model merely to learn its output width on a repeat sync.
        var dimensions = await index.KnownDimensionsAsync(installed.Digest, cancellationToken);
        var missing = dimensions is int width
            ? await index.MissingAsync(installed.Digest, width, keys, cancellationToken)
            : Enumerable.Range(0, texts.Length).ToArray();
        var added = 0;
        foreach (var batch in missing.Chunk(16))
        {
            var vectors = await OllamaStoryEmbeddings.EmbedAsync(http, installed.Name,
                batch.Select(i => texts[i]).ToArray(), cancellationToken);
            dimensions ??= vectors[0].Length;
            if (vectors.Any(v => v.Length != dimensions || v.All(component => component == 0)))
                throw new InvalidDataException("A Foley description has an invalid cosine embedding.");
            added += await index.StoreAsync(installed.Digest, dimensions.Value, keys, batch.Zip(vectors).ToArray(),
                cancellationToken);
        }
        return added;
    }

    // A user search embeds one query. Never regenerate an entire library on
    // the request path or let a private recording enter the candidate set.
    public async Task<IReadOnlyList<FoleyPackClip>?> SearchFoleyAsync(string query,
        IEnumerable<FoleyPackClip> candidates, CancellationToken token)
    {
        if (database is null || await database.MemoryVectorIndexAsync(token) is not { } index) return null;
        var groups = candidates.Where(c => c.SharedEligible).Take(20000)
            .GroupBy(c => ContentHash($"{c.Keywords} {c.Title}".Trim())).ToArray();
        if (groups.Length == 0) return [];
        using var http = clients.CreateClient(ClientName);
        if (http.BaseAddress is not { IsLoopback: true, Scheme: "http" }) return null;
        var installed = await OllamaStoryEmbeddings.InstalledAsync(http, model, token);
        var vector = (await OllamaStoryEmbeddings.EmbedAsync(http, installed.Name, [query], token))[0];
        if (vector.All(v => v == 0)) return null;
        var keys = groups.Select(g => g.Key).ToArray();
        var order = await index.RankAsync(installed.Digest, keys, vector, 30, [], token);
        // Show one example per description before alternate takes.
        return order?.Select(i => groups[i].First()).ToArray();
    }

    // Editorial callers provide compact acoustic descriptions. Look up distinct
    // requests once per build, without caching private queries in PostgreSQL.
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<FoleyMatch>>> SearchAsync(
        IReadOnlyList<string> descriptions, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var matches = new Dictionary<string, IReadOnlyList<FoleyMatch>>(StringComparer.Ordinal);
        if (database is null || descriptions.Count == 0) return matches;
        var requests = descriptions.Where(s => s is { Length: > 0 and <= 1250 } && !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal).Take(256).ToArray();
        if (requests.Length == 0) return matches;
        try
        {
            if (await database.MemoryVectorIndexAsync(token) is not { } index ||
                !await index.HasFoleyCatalogueAsync(token)) return matches;
            using var http = clients.CreateClient(ClientName);
            if (http.BaseAddress is not { IsLoopback: true, Scheme: "http" }) return matches;
            var installed = await OllamaStoryEmbeddings.InstalledAsync(http, model, token);
            foreach (var batch in requests.Chunk(16))
            {
                var vectors = await OllamaStoryEmbeddings.EmbedAsync(http, installed.Name, batch, token);
                var ranked = await index.MatchFoleyAsync(installed.Digest, vectors, token);
                for (var i = 0; i < batch.Length; i++)
                    if (ranked[i].Count > 0) matches.Add(batch[i], ranked[i]);
            }
        }
        catch (Exception error) when (!token.IsCancellationRequested && error is HttpRequestException or
            IOException or InvalidDataException or JsonException or OperationCanceledException or
            NpgsqlException or InvalidOperationException or TimeoutException)
        {
            // An optional lookup must never prevent deterministic preparation.
            logger.LogDebug("Editorial Foley matching unavailable ({Failure}).", error.GetType().Name);
        }
        token.ThrowIfCancellationRequested();
        return matches;
    }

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
            var keys = candidates.Select(ContentHash).ToArray();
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
