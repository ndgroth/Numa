using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private static ReadOnlySpan<byte> SceneManifestHeader => "NumaSceneChunks1\n"u8;
    private sealed record SceneStorage(byte[] Manifest, IReadOnlyList<ReadOnlyMemory<byte>> Scenes);

    // Keep exact UTF-8 bytes for the package digest. Each scene includes its leading
    // separator and whitespace. The manifest holds the bytes before and after the array.
    private static SceneStorage? SplitSceneBytes(byte[] book)
    {
        var bom = book.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
        var reader = new Utf8JsonReader(book.AsSpan(bom));
        while (reader.Read())
        {
            if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName ||
                !string.Equals(reader.GetString(), "scenes", StringComparison.OrdinalIgnoreCase)) continue;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) return null;
            var prefix = bom + (int)reader.BytesConsumed;
            var end = prefix;
            var scenes = new List<ReadOnlyMemory<byte>>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                reader.Skip();
                var next = bom + (int)reader.BytesConsumed;
                scenes.Add(book.AsMemory(end, next - end));
                end = next;
            }
            var header = SceneManifestHeader.Length;
            var manifest = new byte[header + 2 * sizeof(int) + prefix + book.Length - end];
            SceneManifestHeader.CopyTo(manifest);
            BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(header), prefix);
            BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(header + sizeof(int)), scenes.Count);
            book.AsSpan(0, prefix).CopyTo(manifest.AsSpan(header + 2 * sizeof(int)));
            book.AsSpan(end).CopyTo(manifest.AsSpan(header + 2 * sizeof(int) + prefix));
            return new(manifest, scenes);
        }
        return null;
    }

    private static string ScenePartName(int index) => index.ToString("D10", CultureInfo.InvariantCulture);

    private static async Task StoreScenesAsync(NpgsqlConnection connection, NpgsqlTransaction tx, PublishedBook book,
        IReadOnlyList<ReadOnlyMemory<byte>> scenes)
    {
        foreach (var batch in scenes.Select((scene, index) => (Scene: scene, Name: ScenePartName(index), Hash: SHA256.HashData(scene.Span))).Chunk(32))
        {
            var hashes = batch.Select(scene => scene.Hash).ToArray();
            var present = new HashSet<string>(StringComparer.Ordinal);
            await using (var existing = new NpgsqlCommand("""
                SELECT content_hash FROM numa_reader.book_file_payloads WHERE book_id=$1 AND content_hash=ANY($2)
                """, connection, tx))
            {
                existing.Parameters.AddWithValue(book.Book.Id);
                existing.Parameters.AddWithValue(hashes);
                await using var rows = await existing.ExecuteReaderAsync();
                while (await rows.ReadAsync()) present.Add(Convert.ToHexString(rows.GetFieldValue<byte[]>(0)));
            }
            var missing = batch.Where(scene => present.Add(Convert.ToHexString(scene.Hash))).ToArray();
            if (missing.Length > 0)
            {
                await using var add = new NpgsqlCommand("""
                    INSERT INTO numa_reader.book_file_payloads (book_id, content_hash, content)
                    SELECT $1, entry.hash, entry.content FROM unnest($2::bytea[], $3::bytea[]) AS entry(hash,content)
                    ON CONFLICT DO NOTHING
                    """, connection, tx);
                add.Parameters.AddWithValue(book.Book.Id);
                add.Parameters.AddWithValue(missing.Select(scene => scene.Hash).ToArray());
                add.Parameters.AddWithValue(missing.Select(scene => scene.Scene.ToArray()).ToArray());
                await add.ExecuteNonQueryAsync();
            }
            await using var link = new NpgsqlCommand("""
                INSERT INTO numa_reader.book_files (book_id, edition, kind, name, content_hash)
                SELECT $1,$2,'scene',entry.name,entry.hash FROM unnest($3::text[], $4::bytea[]) AS entry(name,hash)
                """, connection, tx);
            link.Parameters.AddWithValue(book.Book.Id);
            link.Parameters.AddWithValue(book.Book.Edition);
            link.Parameters.AddWithValue(batch.Select(scene => scene.Name).ToArray());
            link.Parameters.AddWithValue(hashes);
            await link.ExecuteNonQueryAsync();
        }
    }

    private static bool HasSceneManifest(byte[] book) => book.AsSpan().StartsWith(SceneManifestHeader);

    private static NpgsqlBatchCommand SceneChunks(string id, string edition)
    {
        var select = new NpgsqlBatchCommand("""
            SELECT f.name,p.content FROM numa_reader.book_files f JOIN numa_reader.book_file_payloads p
                ON p.book_id=f.book_id AND p.content_hash=f.content_hash
            WHERE f.book_id=$1 AND f.edition=$2 AND f.kind='scene' ORDER BY f.name COLLATE "C"
            """);
        select.Parameters.AddWithValue(id);
        select.Parameters.AddWithValue(edition);
        return select;
    }

    private static async Task<byte[]> ReadSceneBytesAsync(NpgsqlDataReader rows, byte[] manifest, CancellationToken token)
    {
        if (!await rows.NextResultAsync(token)) throw new InvalidDataException("Missing scene data in the catalogue response.");
        var header = SceneManifestHeader.Length;
        var start = header + 2 * sizeof(int);
        if (manifest.Length < start) throw new InvalidDataException("Invalid stored scene manifest.");
        var prefix = BinaryPrimitives.ReadInt32LittleEndian(manifest.AsSpan(header));
        var count = BinaryPrimitives.ReadInt32LittleEndian(manifest.AsSpan(header + sizeof(int)));
        if (prefix < 0 || prefix > manifest.Length - start || count < 0)
            throw new InvalidDataException("Invalid stored scene manifest.");

        using var output = new MemoryStream();
        output.Write(manifest.AsSpan(start, prefix));
        var index = 0;
        while (await rows.ReadAsync(token))
        {
            if (index >= count || rows.GetString(0) != ScenePartName(index++))
                throw new InvalidDataException("The stored edition contains an unexpected scene chunk.");
            output.Write(rows.GetFieldValue<byte[]>(1));
        }
        if (index != count) throw new InvalidDataException("The stored edition is missing scene chunks.");
        output.Write(manifest.AsSpan(start + prefix));
        return output.ToArray();
    }
}
