using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    // Test stores must opt into their own external workspace. Production has
    // no filesystem library, and personal uploads never enter this workflow.
    private bool MirrorDevelopmentPackages => modelConfig is not null &&
        (database == "numa_reader_dev" || database == "numa_reader_test" &&
            !string.IsNullOrWhiteSpace(modelConfig["Numa:Data:Path"]));

    public bool CanPublishLocalPackage => database == "numa_reader_dev" && MirrorDevelopmentPackages;

    public async Task RefreshDevelopmentPackageAsync(string bookId, CancellationToken token = default)
    {
        if (!MirrorDevelopmentPackages || IsUploadBookId(bookId) || !SafeLeaf(bookId))
            throw new InvalidOperationException("Select a published title in a local Numa development library.");
        var root = NumaDataPaths.Root(AppContext.BaseDirectory,modelConfig);
        var current = (await LoadTitleAsync(bookId,token:token)).SingleOrDefault()
            ?? throw new InvalidOperationException("This title is missing from the shelf.");
        var version = Version.Parse(current.Edition);
        var title = LocalFolder(root,"books",bookId);
        var target = Path.Combine(title,current.Edition);
        await using var connection = await OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockBookPublicationAsync(connection,tx,bookId,token);
        await using var check = new NpgsqlCommand("""
            SELECT digest FROM numa_reader.book_editions WHERE book_id=$1
            ORDER BY string_to_array(edition,'.')::integer[] DESC,edition LIMIT 1
            """,connection,tx);
        check.Parameters.AddWithValue(bookId);
        if (await check.ExecuteScalarAsync(token) as string != current.Digest)
            throw new InvalidOperationException("The shelf changed during package recovery. Refresh the package again.");

        if (!Directory.Exists(target))
        {
            var stage = LocalFolder(root,"local","package-staging",Guid.NewGuid().ToString("N"));
            try
            {
                await WriteDevelopmentPackageAsync(connection,tx,current,stage,token);
                VerifyDevelopmentPackage(stage,current);
                Directory.Move(stage,target);
            }
            finally
            {
                if (Directory.Exists(stage)) Directory.Delete(stage,recursive:true);
            }
        }
        else VerifyDevelopmentPackage(target,current);

        // A package can contain private working files not published to the
        // database. Only move intact package directories from this title's
        // active library, after checking the ID and edition against the path.
        foreach (var folder in new DirectoryInfo(title).GetDirectories())
        {
            if (!Version.TryParse(folder.Name,out var old) || old >= version ||
                folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            var file = new FileInfo(Path.Combine(folder.FullName,"book.json"));
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            await using (var stream = file.OpenRead())
            using (var json = await JsonDocument.ParseAsync(stream,cancellationToken:token))
            {
                if (!json.RootElement.TryGetProperty("id",out var id) || id.GetString()!=bookId ||
                    !json.RootElement.TryGetProperty("edition",out var edition) || edition.GetString()!=folder.Name) continue;
            }
            var archive = LocalFolder(root,"local","archives",bookId,"published-package");
            var destination = Path.Combine(archive,folder.Name);
            if (Directory.Exists(destination)) destination += "-" + Guid.NewGuid().ToString("N");
            Directory.Move(folder.FullName,destination);
        }
        await tx.CommitAsync(token);
    }

    private static void VerifyDevelopmentPackage(string folder, StoredEdition current)
    {
        if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint) ||
            BookCatalog.LoadEditionFolder(folder).Edition is not { } package ||
            package.Book.Id != current.Id || package.Book.Edition != current.Edition || package.Digest != current.Digest)
            throw new InvalidDataException("Local files differ from the current shelf package. Local changes were preserved.");
    }

    private static bool SafeLeaf(string part) => part is not ("" or "." or "..") &&
        !part.EndsWith('.') && part.Trim() == part && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        !part.Contains('\\') && !part.Contains('/');

    private static string LocalFolder(string root, params string[] segments)
    {
        foreach (var segment in segments)
        {
            if (!SafeLeaf(segment)) throw new InvalidDataException("Invalid package directory.");
            root = Path.Combine(root,segment);
            if (Directory.CreateDirectory(root).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Cannot refresh a package through a directory link.");
        }
        return root;
    }

    private static async Task WriteDevelopmentPackageAsync(NpgsqlConnection connection,NpgsqlTransaction tx,
        StoredEdition current,string folder,CancellationToken token)
    {
        await File.WriteAllBytesAsync(Path.Combine(folder,"book.json"),current.Book,token);
        await File.WriteAllBytesAsync(Path.Combine(folder,"world.json"),current.World,token);
        await File.WriteAllBytesAsync(Path.Combine(folder,"catalog.json"),current.Metadata,token);
        // Stream one file at a time. The master manuscript stays in the source
        // workspace. Only package references belong in the active library.
        await using var files = new NpgsqlCommand("""
            SELECT f.kind,f.name,f.content_hash,coalesce(f.content,p.content)
            FROM numa_reader.book_files f LEFT JOIN numa_reader.book_file_payloads p
              ON f.content IS NULL AND p.book_id=f.book_id AND p.content_hash=f.content_hash
            WHERE f.book_id=$1 AND f.edition=$2 AND f.kind IN ('asset','world','editorial')
              AND NOT (f.kind='editorial' AND f.name='manuscript.md')
            """,connection,tx);
        files.Parameters.AddWithValue(current.Id);
        files.Parameters.AddWithValue(current.Edition);
        await using var rows = await files.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess,token);
        while (await rows.ReadAsync(token))
        {
            var kind = rows.GetString(0);
            var name = rows.GetString(1);
            var parts = name.Split('/');
            var parent = (kind,parts) switch
            {
                ("asset",[_]) => LocalFolder(folder,"assets"),
                ("world",[_]) => LocalFolder(folder,"world"),
                ("editorial",["authoring",_]) => LocalFolder(folder,"authoring"),
                ("editorial",["authoring","cast",_]) => LocalFolder(folder,"authoring","cast"),
                ("editorial",["cast.md"]) => folder,
                ("editorial",[_]) when ReviewFiles.Contains(name) => folder,
                _ => throw new InvalidDataException("Unexpected file in a published package.")
            };
            if (!SafeLeaf(parts[^1])) throw new InvalidDataException("Unexpected package filename.");
            var expected = rows.GetFieldValue<byte[]>(2);
            var bytes = await rows.GetFieldValueAsync<byte[]>(3,token);
            if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(expected))
                throw new InvalidDataException($"Stored package file failed verification: {name}");
            await using var output = new FileStream(Path.Combine(parent,parts[^1]),FileMode.CreateNew,
                FileAccess.Write,FileShare.None,81920,useAsync:true);
            await output.WriteAsync(bytes,token);
        }
    }
}
