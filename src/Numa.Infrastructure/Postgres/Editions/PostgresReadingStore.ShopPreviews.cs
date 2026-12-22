using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private static async Task<byte[]> ReadPreviewFile(string path, int limit, CancellationToken token)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < 4 || info.Length > limit || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException($"Missing or invalid preview file {info.Name}.");
        await using var file = info.OpenRead();
        var bytes = new byte[info.Length];
        await file.ReadExactlyAsync(bytes, token);
        return bytes;
    }

    private static async Task<byte[]> PreviewPhoto(string directory, int index, CancellationToken token)
    {
        var name = index == 0 ? "cover.jpg" : $"scene-{index}.jpg";
        var image = await ReadPreviewFile(Path.Combine(directory, name), 4 * 1024 * 1024, token);
        if (image[0] != 255 || image[1] != 216 || image[2] != 255 || image[^2] != 255 || image[^1] != 217)
            throw new InvalidDataException($"Expected JPEG for {Path.GetFileName(directory)}/{name}.");
        return image;
    }

    private static async Task<byte[]> PreviewClip(string folder, int index, string hash, CancellationToken token)
    {
        var bytes = await ReadPreviewFile(Path.Combine(folder, $"scene-{index}.mp4"), BookPresentation.MediaLimit, token);
        if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(hash)))
            throw new InvalidDataException($"Video for scene {index} has changed since review.");
        using var stream = new MemoryStream(bytes, writable: false);
        BookPresentation.CheckMedia(stream, BookPresentation.Movie);
        return bytes;
    }

    public async Task ImportEditionTeaserAsync(string folder, CancellationToken token)
    {
        var manifest = await ReadPreviewFile(Path.Combine(folder, "teaser.json"), 32768, token);
        var teaser = EditionTeaser.Parse(manifest);
        var files = new List<StoredFile> { new("teaser.json", manifest) };
        foreach (var frame in teaser.Frames)
        {
            var bytes = await PreviewPhoto(folder, frame.Image, token);
            if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(frame.Sha256)))
                throw new InvalidDataException($"Scene {frame.Image} has changed since review.");
            files.Add(new($"scene-{frame.Image}.jpg", bytes));
        }

        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockBookPublicationAsync(connection, tx, teaser.BookId, token);
        await using var check = new NpgsqlCommand("""
            SELECT edition, digest, metadata_bytes FROM numa_reader.book_editions
            WHERE book_id=$1 ORDER BY string_to_array(edition,'.')::integer[] DESC LIMIT 1
            """, connection, tx);
        check.Parameters.AddWithValue(teaser.BookId);
        await using (var row = await check.ExecuteReaderAsync(token))
        {
            if (!await row.ReadAsync(token) || IsUploadBookId(teaser.BookId) ||
                CatalogMetadata.Parse(row.GetFieldValue<byte[]>(2)).Unlisted)
                throw new InvalidOperationException("Choose a listed editorial edition.");
            _ = teaser.For(teaser.BookId, row.GetString(0), row.GetString(1));
        }
        await using var clear = new NpgsqlCommand("""
            DELETE FROM numa_reader.book_files
            WHERE book_id=$1 AND edition=$2 AND kind='teaser' AND name LIKE '%.mp4'
            """, connection, tx);
        clear.Parameters.AddWithValue(teaser.BookId);
        clear.Parameters.AddWithValue(teaser.Edition);
        await clear.ExecuteNonQueryAsync(token);

        foreach (var file in files)
            await SaveFile(file);
        // Keep only one clip in memory while attaching a sequence.
        foreach (var frame in teaser.Frames)
            if (frame.VideoSha256 is { } hash)
                await SaveFile(new($"scene-{frame.Image}.mp4", await PreviewClip(folder, frame.Image, hash, token)));
        await AdvanceCatalogRevisionAsync(connection, tx);
        await tx.CommitAsync(token);

        async Task SaveFile(StoredFile file)
        {
            await using var command = new NpgsqlCommand("""
                INSERT INTO numa_reader.book_files(book_id,edition,kind,name,content,content_hash)
                VALUES($1,$2,'teaser',$3,$4,$5)
                ON CONFLICT (book_id,edition,kind,name) DO UPDATE
                SET content=excluded.content, content_hash=excluded.content_hash
                """, connection, tx);
            command.Parameters.AddWithValue(teaser.BookId);
            command.Parameters.AddWithValue(teaser.Edition);
            command.Parameters.AddWithValue(file.Name);
            command.Parameters.AddWithValue(file.Content);
            command.Parameters.AddWithValue(SHA256.HashData(file.Content));
            await command.ExecuteNonQueryAsync(token);
        }
    }

    public async Task<byte[]?> EditionTeaserMediaAsync(string id, string edition, int index, string hash, bool video, CancellationToken token)
    {
        if (index is < 1 or > ShopPreviewPackage.MaxScenes) return null;
        var extension = video ? "mp4" : "jpg";
        var bytes = await EditionFileAsync(id, edition, "teaser", $"scene-{index}.{extension}", token);
        return bytes != null && Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase)
            ? bytes : null;
    }

    public async Task<int> ImportShopPreviewsAsync(string folder, CancellationToken token)
    {
        var package = ShopPreviewPackage.Parse(await ReadPreviewFile(Path.Combine(folder, "shop.json"), 512000, token));
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        var sceneCount = ShopPreviewPackage.SceneCount(package.Version);
        await using var tx = await connection.BeginTransactionAsync(token);
        for (var order = 0; order < package.Books.Length; order++)
        {
            var preview = package.Books[order];
            var directory = Path.Combine(folder, preview.Id);
            if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Preview directories cannot be links.");
            await using var command = new NpgsqlCommand("""
                INSERT INTO numa_reader.shop_previews (id, position, metadata, cover, first_scene, second_scene, third_scene)
                VALUES ($1,$2,$3,$4,$5,$6,$7)
                ON CONFLICT (id) DO UPDATE SET position=excluded.position, metadata=excluded.metadata,
                    cover=excluded.cover, first_scene=excluded.first_scene, second_scene=excluded.second_scene,
                    third_scene=excluded.third_scene
                """, connection, tx);
            command.Parameters.AddWithValue(preview.Id);
            command.Parameters.AddWithValue(order);
            command.Parameters.AddWithValue(JsonSerializer.Serialize(preview, JsonSerializerOptions.Web));
            // The original three slots remain readable without rewriting legacy listings.
            for (int index = 0; index <= Math.Min(3, sceneCount); index++)
                command.Parameters.AddWithValue(await PreviewPhoto(directory, index, token));
            if (package.Version == 1) command.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Bytea, DBNull.Value);
            await command.ExecuteNonQueryAsync(token);
            await using var clear = new NpgsqlCommand(
                """
                WITH removed AS (DELETE FROM numa_reader.shop_preview_clips WHERE preview_id=$1)
                DELETE FROM numa_reader.shop_preview_photos WHERE preview_id=$1
                """, connection, tx);
            clear.Parameters.AddWithValue(preview.Id);
            await clear.ExecuteNonQueryAsync(token);
            foreach (var frame in preview.Teaser ?? [])
            {
                if (frame.VideoSha256 is not { } hash) continue;
                var clip = await PreviewClip(directory, frame.Image, hash, token);
                await using var save = new NpgsqlCommand("""
                    INSERT INTO numa_reader.shop_preview_clips(preview_id,scene,content_hash,content) VALUES ($1,$2,$3,$4)
                    """, connection, tx);
                save.Parameters.AddWithValue(preview.Id);
                save.Parameters.AddWithValue(frame.Image);
                save.Parameters.AddWithValue(Convert.FromHexString(hash));
                save.Parameters.AddWithValue(clip);
                await save.ExecuteNonQueryAsync(token);
            }
            for (var index = 4; index <= sceneCount; index++)
            {
                await using var insert = new NpgsqlCommand(
                    "INSERT INTO numa_reader.shop_preview_photos(preview_id, scene, photo) VALUES ($1,$2,$3)", connection, tx);
                insert.Parameters.AddWithValue(preview.Id);
                insert.Parameters.AddWithValue(index);
                insert.Parameters.AddWithValue(await PreviewPhoto(directory, index, token));
                await insert.ExecuteNonQueryAsync(token);
            }
        }
        await tx.CommitAsync(token);
        return package.Books.Length;
    }

    public async Task<IReadOnlyList<ShopPreview>> ShopPreviewsAsync(CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var command = new NpgsqlCommand("""
            SELECT metadata FROM numa_reader.shop_previews ORDER BY position, id
            """, connection);
        await using var rows = await command.ExecuteReaderAsync(token);
        var result = new List<ShopPreview>();
        while (await rows.ReadAsync(token))
            result.Add(JsonSerializer.Deserialize<ShopPreview>(rows.GetString(0), JsonSerializerOptions.Web)!);
        return result;
    }

    public async Task<byte[]?> ShopClipAsync(string id, int index, string hash, CancellationToken token)
    {
        if (index is < 1 or > ShopPreviewPackage.MaxScenes || hash.Length != 64 || !hash.All(Uri.IsHexDigit)) return null;
        await using var connection = await OpenAsync(token);
        await using var command = new NpgsqlCommand("""
            SELECT content FROM numa_reader.shop_preview_clips WHERE preview_id=$1 AND scene=$2 AND content_hash=$3
            """, connection);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(index);
        command.Parameters.AddWithValue(Convert.FromHexString(hash));
        return await command.ExecuteScalarAsync(token) as byte[];
    }

    public async Task<byte[]?> ShopArtAsync(string id, int index, CancellationToken token)
    {
        if (index is < 0 or > ShopPreviewPackage.MaxScenes) return null;
        await using var connection = await OpenAsync(token);
        await using var command = new NpgsqlCommand(index > 3
            ? "SELECT photo FROM numa_reader.shop_preview_photos WHERE preview_id=$1 AND scene=$2"
            : """
            SELECT CASE $2 WHEN 0 THEN cover WHEN 1 THEN first_scene WHEN 2 THEN second_scene ELSE third_scene END
            FROM numa_reader.shop_previews WHERE id=$1
            """, connection);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(index);
        return await command.ExecuteScalarAsync(token) as byte[];
    }
}
