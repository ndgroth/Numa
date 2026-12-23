using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private const int EditorialFileLimit = 8 * 1024 * 1024;
    private static readonly string[] ReviewFiles = ["arc.json", "references.json", "illustrations.json", "AUTHORING.md"];

    public async Task ImportEditorialAsync(string editionFolder, string sourceRoot, CancellationToken token = default)
    {
        var book = new BookCatalog(editionFolder).Latest.Single();
        if (IsUploadBookId(book.Book.Id))
            throw new InvalidOperationException("Use the personal upload workflow to store an uploaded book.");

        var snapshot = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var name in ReviewFiles)
        {
            if (await ReadEditorialInputAsync(Path.Combine(editionFolder,name),token) is { } content)
                snapshot.Add(name,content);
        }
        if (snapshot.TryGetValue("references.json",out var references))
        {
            using var manifest = JsonDocument.Parse(references);
            if (manifest.RootElement.TryGetProperty("manuscript",out var manuscript) &&
                manuscript.TryGetProperty("path",out var reference) && reference.GetString() is { } path)
            {
                var name = Path.GetFileName(Uri.UnescapeDataString(path).Replace('\\','/'));
                if (!name.EndsWith(".md",StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException("A manuscript reference must name a Markdown file.");
                var output = Path.Combine(sourceRoot,"output");
                if (await ReadEditorialInputAsync(Path.Combine(output,name),token) is not { } source)
                    throw new FileNotFoundException("The referenced manuscript was not found in the selected source output folder.",name);
                snapshot.Add("manuscript.md",source);
            }
        }
        if (await ReadEditorialInputAsync(Path.Combine(sourceRoot,"cast","README.md"),token) is { } cast)
            snapshot.Add("cast.md",cast);
        if (snapshot.Count == 0) throw new InvalidDataException("There is no editorial material to import.");

        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await using var check = new NpgsqlCommand("""
            SELECT digest FROM numa_reader.book_editions WHERE book_id=$1 AND edition=$2 FOR UPDATE
            """,connection,tx);
        check.Parameters.AddWithValue(book.Book.Id);
        check.Parameters.AddWithValue(book.Book.Edition);
        if (await check.ExecuteScalarAsync(token) as string != book.Digest)
            throw new InvalidOperationException("Publish the matching playable edition before storing its source snapshot.");
        await using var replace = new NpgsqlCommand("""
            DELETE FROM numa_reader.book_files WHERE book_id=$1 AND edition=$2 AND kind='editorial' AND name=ANY($3)
            """,connection,tx);
        replace.Parameters.AddWithValue(book.Book.Id);
        replace.Parameters.AddWithValue(book.Book.Edition);
        replace.Parameters.AddWithValue(ReviewFiles.Concat(["manuscript.md","cast.md"]).ToArray());
        await replace.ExecuteNonQueryAsync(token);
        foreach (var (name,content) in snapshot)
            await StoreEditionFileAsync(connection,tx,book,"editorial",name,content,token);
        // The inline editorial snapshot may replace a shared package payload.
        await using var prune = new NpgsqlCommand(PruneUnusedPayloads, connection, tx);
        prune.Parameters.AddWithValue("book", book.Book.Id);
        await prune.ExecuteNonQueryAsync(token);
        await tx.CommitAsync(token);
    }

    private static async Task<byte[]?> ReadEditorialInputAsync(string path,CancellationToken token)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return null;
        CheckEditorialInput(info);
        await using var stream = info.OpenRead();
        var bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes,token);
        return bytes;
    }

    private static void CheckEditorialInput(FileInfo info)
    {
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            info.Directory is { } parent && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Editorial input must be a regular file in the selected folder.");
        if (info.Length is 0 or > EditorialFileLimit) throw new InvalidDataException("Editorial files must be between 1 byte and 8 MiB.");
    }

    private static async Task StoreEditionFileAsync(NpgsqlConnection connection,NpgsqlTransaction tx,PublishedBook book,
        string kind,string name,byte[] content,CancellationToken token = default)
    {
        await using var add = new NpgsqlCommand("INSERT INTO numa_reader.book_files VALUES ($1,$2,$3,$4,$5,$6)", connection,tx);
        add.Parameters.AddWithValue(book.Book.Id);
        add.Parameters.AddWithValue(book.Book.Edition);
        add.Parameters.AddWithValue(kind);
        add.Parameters.AddWithValue(name);
        add.Parameters.AddWithValue(content);
        add.Parameters.AddWithValue(SHA256.HashData(content));
        await add.ExecuteNonQueryAsync(token);
    }
}
