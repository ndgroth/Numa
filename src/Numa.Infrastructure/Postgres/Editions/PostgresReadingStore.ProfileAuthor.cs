using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Numa.Core;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore : IProfileAuthorStore, IProfileDiscoveryStore
{
    public async Task<ProfileAuthorSettings> LoadAuthorProfilesAsync(PublishedBook book, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!book.DatabaseBacked || book.UploadStatus != null) return new(0, []);
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var command = new NpgsqlCommand("""
            SELECT s.revision, s.points, s.discoveries FROM numa_reader.profile_author_settings s
            JOIN numa_reader.book_editions e USING (book_id, edition, digest)
            WHERE s.book_id=$1 AND s.edition=$2 AND s.digest=$3
                AND NOT EXISTS (SELECT 1 FROM numa_reader.personal_uploads WHERE book_id=$1)
            """, connection);
        ProfileEditionKey(command, book);
        await using var rows = await command.ExecuteReaderAsync(token);
        if (!await rows.ReadAsync(token)) return new(0, []);
        var points = JsonSerializer.Deserialize<ProfilePoint[]>(rows.GetString(1), Json)
            ?? throw new InvalidDataException("A saved author profile needs a point list.");
        var validator = new ProfilePointValidator(book.Book);
        validator.ValidateAuthorPoints(points);
        var discoveries = ReadDiscoveries(rows.GetString(2), validator);
        return new(rows.GetInt64(0), Array.AsReadOnly(points)) { Discoveries = discoveries };
    }

    public async Task<ProfileAuthorSettings> SaveAuthorProfilesAsync(PublishedBook book, long expected,
        IReadOnlyList<ProfilePoint> points, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!book.DatabaseBacked || book.UploadStatus != null || expected < 0)
            throw new InvalidOperationException("Select a published catalogue edition and current author revision.");
        if (points.Count > ProfilePointValidator.AuthorLimit) throw new InvalidDataException("Too many author adjustments.");
        var snapshot = points.ToArray();
        new ProfilePointValidator(book.Book).ValidateAuthorPoints(snapshot);

        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockProfileEditionAsync(connection, tx, book, token);
        // Keep a revision even when clearing the last point so a stale editor
        // cannot mistake the reset for a first save.
        await using var command = new NpgsqlCommand(expected == 0 ? """
            INSERT INTO numa_reader.profile_author_settings (book_id, edition, digest, points, revision)
            VALUES ($1, $2, $3, $4, 1) ON CONFLICT DO NOTHING RETURNING revision, discoveries
            """ : """
            UPDATE numa_reader.profile_author_settings SET points=$4, revision=revision+1
            WHERE book_id=$1 AND edition=$2 AND digest=$3 AND revision=$5 RETURNING revision, discoveries
            """, connection, tx);
        ProfileEditionKey(command, book);
        command.Parameters.AddWithValue(NpgsqlDbType.Jsonb, JsonSerializer.Serialize(snapshot, Json));
        if (expected != 0) command.Parameters.AddWithValue(expected);
        ProfileAuthorSettings result;
        await using (var row = await command.ExecuteReaderAsync(token))
        {
            if (!await row.ReadAsync(token))
                throw new InvalidOperationException("The author profile changed. Reopen it before saving.");
            result = new(row.GetInt64(0), Array.AsReadOnly(snapshot))
                { Discoveries = ReadDiscoveries(row.GetString(1), new ProfilePointValidator(book.Book)) };
        }
        await tx.CommitAsync(token);
        return result;
    }

    private static IReadOnlyList<ApprovedTrait> ReadDiscoveries(string json, ProfilePointValidator validator)
    {
        var traits = JsonSerializer.Deserialize<ApprovedTrait[]>(json, Json)
            ?? throw new InvalidDataException("A saved trait register needs a list.");
        validator.ValidateDiscoveries(traits);
        return Array.AsReadOnly(traits);
    }

    public async Task<long> SaveDiscoveriesAsync(PublishedBook book, long expected,
        IReadOnlyList<ApprovedTrait> discoveries, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!book.DatabaseBacked || book.UploadStatus != null || expected is < 0 or >= long.MaxValue - 1)
            throw new InvalidOperationException("Select a published catalogue edition and current author revision.");
        new ProfilePointValidator(book.Book).ValidateDiscoveries(discoveries);
        var encoded = JsonSerializer.Serialize(discoveries, Json);
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockProfileEditionAsync(connection, tx, book, token);
        await using var command = new NpgsqlCommand(expected == 0 ? """
            INSERT INTO numa_reader.profile_author_settings (book_id, edition, digest, points, revision, discoveries)
            VALUES ($1, $2, $3, '[]'::jsonb, 1, $4) ON CONFLICT DO NOTHING RETURNING revision
            """ : """
            UPDATE numa_reader.profile_author_settings SET discoveries=$4, revision=revision+1
            WHERE book_id=$1 AND edition=$2 AND digest=$3 AND revision=$5 RETURNING revision
            """, connection, tx);
        ProfileEditionKey(command, book);
        command.Parameters.AddWithValue(NpgsqlDbType.Jsonb, encoded);
        if (expected != 0) command.Parameters.AddWithValue(expected);
        if (await command.ExecuteScalarAsync(token) is not long revision)
            throw new InvalidOperationException("The author profile changed. Reopen it before saving.");
        await tx.CommitAsync(token);
        return revision;
    }
}
