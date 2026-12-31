using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private static async Task<byte[]> PreviewPhoto(string directory, int index, CancellationToken token)
    {
        var name = index == 0 ? "cover.jpg" : $"scene-{index}.jpg";
        var image = await TeaserMedia.ReadAsync(Path.Combine(directory, name), TeaserMedia.PhotoLimit, token);
        TeaserMedia.CheckPhoto(image);
        return image;
    }

    private static async Task<byte[]> PreviewClip(string folder, int index, string hash, CancellationToken token)
    {
        var name = $"scene-{index}.mp4";
        var bytes = await TeaserMedia.ReadAsync(Path.Combine(folder, name), BookPresentation.MediaLimit, token);
        TeaserMedia.Check(bytes, hash, name);
        return bytes;
    }

    public async Task ImportEditionTeaserAsync(string folder, CancellationToken token)
    {
        var manifest = await TeaserMedia.ReadAsync(Path.Combine(folder, "teaser.json"), TeaserMedia.ManifestLimit, token);
        var teaser = EditionTeaser.Parse(manifest);
        await AttachTeasersAsync(folder, teaser.BookId, (edition, digest) =>
        {
            _ = teaser.For(teaser.BookId, edition, digest);
            return teaser;
        }, token, manifest);
    }

    public Task ImportProjectTeasersAsync(string folder, TeaserSequence sequence, CancellationToken token) =>
        AttachTeasersAsync(folder, sequence.BookId,
            (edition, digest) => sequence.Bind(sequence.BookId, edition, digest), token);

    private async Task AttachTeasersAsync(string folder, string id, Func<string, string, EditionTeaser> bind,
        CancellationToken token, byte[]? manifest = null)
    {
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockBookPublicationAsync(connection, tx, id, token);
        await using var check = new NpgsqlCommand("""
            SELECT edition, digest, metadata_bytes FROM numa_reader.book_editions
            WHERE book_id=$1 ORDER BY string_to_array(edition,'.')::integer[] DESC LIMIT 1
            """, connection, tx);
        check.Parameters.AddWithValue(id);
        EditionTeaser teaser;
        await using (var row = await check.ExecuteReaderAsync(token))
        {
            if (!await row.ReadAsync(token) || IsUploadBookId(id) ||
                CatalogMetadata.Parse(row.GetFieldValue<byte[]>(2)).Unlisted)
                throw new InvalidOperationException("Choose a listed editorial edition.");
            teaser = bind(row.GetString(0), row.GetString(1));
        }
        await StoreTeasersAsync(connection, tx, folder, teaser, token, manifest);
        await AdvanceCatalogRevisionAsync(connection, tx);
        await tx.CommitAsync(token);
    }

    // The title lock and transaction belong to the caller. A changed or missing
    // file rolls back the entire publication, including any previous previews.
    private static async Task StoreTeasersAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        string folder, EditionTeaser teaser, CancellationToken token, byte[]? manifest = null)
    {
        var files = TeaserMedia.Files(teaser.Frames, teaser.Intro).ToArray();
        await using var clear = new NpgsqlCommand("""
            DELETE FROM numa_reader.book_files
            WHERE book_id=$1 AND edition=$2 AND kind='teaser' AND name <> ALL($3)
            """, connection, tx);
        clear.Parameters.AddWithValue(teaser.BookId);
        clear.Parameters.AddWithValue(teaser.Edition);
        clear.Parameters.AddWithValue(files.Select(f => f.Name).Append("teaser.json").ToArray());
        await clear.ExecuteNonQueryAsync(token);

        manifest ??= JsonSerializer.SerializeToUtf8Bytes(teaser, JsonSerializerOptions.Web);
        await SaveFile("teaser.json", manifest, SHA256.HashData(manifest));
        foreach (var (name, hash) in files)
        {
            var bytes = await TeaserMedia.ReadAsync(Path.Combine(folder, name), TeaserMedia.Limit(name), token);
            await SaveFile(name, bytes, TeaserMedia.Check(bytes, hash, name));
        }

        async Task SaveFile(string name, byte[] bytes, byte[] digest)
        {
            await using var command = new NpgsqlCommand("""
                INSERT INTO numa_reader.book_files AS f(book_id,edition,kind,name,content,content_hash)
                VALUES($1,$2,'teaser',$3,$4,$5)
                ON CONFLICT (book_id,edition,kind,name) DO UPDATE
                SET content=excluded.content, content_hash=excluded.content_hash
                WHERE f.content_hash<>excluded.content_hash OR f.content IS NULL
                """, connection, tx);
            command.Parameters.AddWithValue(teaser.BookId);
            command.Parameters.AddWithValue(teaser.Edition);
            command.Parameters.AddWithValue(name);
            command.Parameters.AddWithValue(bytes);
            command.Parameters.AddWithValue(digest);
            await command.ExecuteNonQueryAsync(token);
        }
    }

    public Task<byte[]?> EditionTeaserMediaAsync(string id, string edition, int index, string hash, bool video, CancellationToken token)
    {
        if (index is < 1 or > ShopPreviewPackage.MaxScenes) return Task.FromResult<byte[]?>(null);
        var extension = video ? "mp4" : "jpg";
        return ReadTeaserMediaAsync(id, edition, $"scene-{index}.{extension}", hash, token);
    }

    public Task<byte[]?> EditionTeaserTrackAsync(string id, string edition, string name, string hash, CancellationToken token) =>
        TeaserIntro.TrackNames.Contains(name)
            ? ReadTeaserMediaAsync(id, edition, name, hash, token)
            : Task.FromResult<byte[]?>(null);

    private async Task<byte[]?> ReadTeaserMediaAsync(string id, string edition, string name, string hash, CancellationToken token)
    {
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) return null;
        var bytes = await EditionFileAsync(id, edition, "teaser", name, token);
        return bytes != null && Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase)
            ? bytes : null;
    }

    public async Task<int> ImportShopPreviewsAsync(string folder, CancellationToken token)
    {
        var package = ShopPreviewPackage.Parse(await TeaserMedia.ReadAsync(Path.Combine(folder, "shop.json"), 512000, token));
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
