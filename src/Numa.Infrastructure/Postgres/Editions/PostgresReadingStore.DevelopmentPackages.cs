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

    public Task RefreshDevelopmentPackageAsync(string bookId, CancellationToken token = default) =>
        RefreshDevelopmentPackageAsync(bookId, null, token);

    private async Task RefreshDevelopmentPackageAsync(string bookId, RetiredPackage? retired, CancellationToken token)
    {
        if (!MirrorDevelopmentPackages || IsUploadBookId(bookId) || !SafeLeaf(bookId))
            throw new InvalidOperationException("Select a published title in a local Numa development library.");
        var root = NumaDataPaths.Root(AppContext.BaseDirectory,modelConfig);
        await using var connection = await OpenAsync(token);
        await EnsureCatalogAsync(connection, token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockBookPublicationAsync(connection,tx,bookId,token);
        // Promotional media may change without changing the reading digest.
        // Capture the manifest under the same title lock as the files.
        var current = (await ReadEditionsAsync(connection, tx, bookId, null, token)).SingleOrDefault()
            ?? throw new InvalidOperationException("This title is missing from the shelf.");
        _ = Version.Parse(current.Edition);
        var title = NumaDataPaths.ResolveTitle(NumaDataPaths.Books(root), bookId);
        var target = title.Package(current.Edition);
        Directory.CreateDirectory(title.Folder);
        NumaDataPaths.CheckAncestors(title.Folder);
        var replacing = title.Registered && retired != null && target == retired.Folder && Directory.Exists(target);

        if (replacing || !Directory.Exists(target))
        {
            var stage = LocalFolder(root,"local","package-staging",Guid.NewGuid().ToString("N"));
            try
            {
                await WriteDevelopmentPackageAsync(connection,tx,current,stage,title.Registered,token);
                VerifyDevelopmentPackage(stage,current);
                if (replacing)
                    retired = await retired!.ReplaceAsync(stage, current.Edition);
                else Directory.Move(stage,target);
            }
            finally
            {
                if (Directory.Exists(stage)) Directory.Delete(stage,recursive:true);
            }
        }
        else VerifyDevelopmentPackage(target,current);

        await tx.CommitAsync(token);
        if (retired != null) await retired.RemoveVerifiedFilesAsync();
    }

    // Capture only names and hashes from the previous publication. A numbered
    // folder alone cannot identify a deployment or authorize deleting a draft.
    private async Task<RetiredPackage?> IdentifyPreviousPackageAsync(NpgsqlConnection connection,
        NpgsqlTransaction tx, string id, string edition, CancellationToken token)
    {
        if (!SafeLeaf(id) || !Version.TryParse(edition, out _)) return null;
        var root = NumaDataPaths.Root(AppContext.BaseDirectory, modelConfig);
        var title = NumaDataPaths.ResolveTitle(NumaDataPaths.Books(root), id);
        var folder = title.Package(edition);
        if (!Directory.Exists(folder)) return null;
        NumaDataPaths.VerifyIdentity(folder, id, edition);
        var previous = (await ReadEditionsAsync(connection, tx, id, edition, token)).Single();
        var hashes = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["book.json"] = SHA256.HashData(previous.Book),
            ["catalog.json"] = SHA256.HashData(previous.Metadata),
            ["world.json"] = SHA256.HashData(previous.World)
        };
        if (previous.Teaser is { } teaser)
        {
            var sequence = teaser.ToSequence();
            hashes[Path.Combine(title.Registered ? "Teasers" : TeaserSequence.DirectoryName, TeaserSequence.Manifest)] =
                SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(sequence, JsonSerializerOptions.Web));
        }
        await using var query = new NpgsqlCommand("""
            SELECT kind, name, content_hash FROM numa_reader.book_files
            WHERE book_id=$1 AND edition=$2 AND kind IN ('asset','world','editorial','teaser')
              AND NOT (kind='editorial' AND name IN ('manuscript.md','reader-media.json'))
              AND NOT (kind='teaser' AND name='teaser.json')
            """, connection, tx);
        query.Parameters.AddWithValue(id);
        query.Parameters.AddWithValue(edition);
        await using var rows = await query.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token))
            hashes.Add(DevelopmentFile(rows.GetString(0), rows.GetString(1),title.Registered), rows.GetFieldValue<byte[]>(2));
        var previousPackage = new RetiredPackage(folder, id, edition, hashes);
        // A canonical target has no spare version directory. Confirm it can
        // be replaced before committing the publication to the database.
        if (title.Registered) await previousPackage.CheckReplacementAsync(token);
        return previousPackage;
    }

    internal sealed record RetiredPackage(string Folder,string Id,string Edition,IReadOnlyDictionary<string, byte[]> Files)
    {
        internal async Task CheckReplacementAsync(CancellationToken token)
        {
            var (files, directories) = await VerifiedAsync(token);
            // Validate one level at a time. Never walk into an unknown
            // subdirectory, even if it is empty or points outside the book.
            var known = files.Select(f => f.FullName).Concat(directories).ToHashSet(StringComparer.Ordinal);
            foreach (var dir in directories)
            foreach (var child in Directory.EnumerateFileSystemEntries(dir))
            {
                token.ThrowIfCancellationRequested();
                if (!known.Contains(child))
                    throw new IOException($"Retained an untracked file or directory at {child}.");
            }
        }

        internal async Task<RetiredPackage> ReplaceAsync(string stage, string nextEdition)
        {
            NumaDataPaths.VerifyIdentity(stage,Id,nextEdition);
            if (Version.Parse(nextEdition) <= Version.Parse(Edition))
                throw new InvalidDataException("A replacement must advance the publication.");
            await CheckReplacementAsync(default);
            var old = this with { Folder = stage + "-retired" };
            Directory.Move(Folder,old.Folder);
            try { Directory.Move(stage,Folder); }
            catch
            {
                Directory.Move(old.Folder,Folder);
                throw;
            }
            return old;
        }

        private async Task<(List<FileInfo> Files,HashSet<string> Directories)> VerifiedAsync(CancellationToken token)
        {
            var root = new DirectoryInfo(Folder);
            NumaDataPaths.VerifyIdentity(Folder,Id,Edition);
            var directories = new HashSet<string>();
            var deployed = new List<FileInfo>();
            foreach (var (relative, hash) in Files)
            {
                token.ThrowIfCancellationRequested();
                var file = new FileInfo(Path.Combine(Folder, relative));
                if (!file.FullName.StartsWith(root.FullName + Path.DirectorySeparatorChar,StringComparison.Ordinal))
                    throw new InvalidDataException("A retirement file is outside the publication.");
                if (!file.Exists) continue;
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException($"Retained linked file {file.FullName}.");
                for (var dir = file.Directory!; ; dir = dir.Parent!)
                {
                    if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException($"Retained linked folder {dir.FullName}.");
                    directories.Add(dir.FullName);
                    if (dir.FullName == root.FullName) break;
                }
                await using var stream = file.OpenRead();
                if (!(await SHA256.HashDataAsync(stream,token)).AsSpan().SequenceEqual(hash))
                    throw new IOException($"Retained locally changed package at {Folder}. Review its changes.");
                deployed.Add(file);
            }
            return (deployed, directories);
        }

        public async Task RemoveVerifiedFilesAsync()
        {
            if (!Directory.Exists(Folder)) return;
            var (deployed, directories) = await VerifiedAsync(default);
            // Untracked work in a deployment directory is never a cleanup target.
            foreach (var file in deployed) file.Delete();
            foreach (var dir in directories.OrderByDescending(path => path.Length))
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
    }

    private static string DevelopmentFile(string kind, string name, bool canonical)
    {
        var parts = name.Split('/');
        if (!parts.All(SafeLeaf)) throw new InvalidDataException("Unexpected package filename.");
        return (kind, parts) switch
        {
            ("asset", [_]) => Path.Combine(canonical ? "Assets" : "assets", name),
            ("world", [_]) => Path.Combine(canonical ? "World" : "world", name),
            ("teaser", [_]) => Path.Combine(canonical ? "Teasers" : TeaserSequence.DirectoryName, name),
            ("editorial", ["authoring", _]) => Path.Combine(canonical ? "Authoring" : "authoring",parts[1]),
            ("editorial", ["authoring", "cast", _]) => canonical ? Path.Combine("Authoring","Cast",parts[2]) : Path.Combine(parts),
            ("editorial", ["cast.md"]) => name,
            ("editorial", [_]) when ReviewFiles.Contains(name) => name,
            _ => throw new InvalidDataException("Unexpected file in a published package.")
        };
    }

    private static void VerifyDevelopmentPackage(string folder, StoredEdition current)
    {
        // A promo-only change leaves the reading digest intact. Verify the
        // reviewed sequence as well as the files validated by LoadEditionFolder.
        if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint) ||
            BookCatalog.LoadEditionFolder(folder).Edition is not { } package ||
            package.Book.Id != current.Id || package.Book.Edition != current.Edition || package.Digest != current.Digest ||
            package.Teaser?.Intro != current.Teaser?.Intro ||
            !(package.Teaser?.Frames ?? []).SequenceEqual(current.Teaser?.Frames ?? []))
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
        StoredEdition current,string folder,bool canonical,CancellationToken token)
    {
        await File.WriteAllBytesAsync(Path.Combine(folder,"book.json"),current.Book,token);
        await File.WriteAllBytesAsync(Path.Combine(folder,"world.json"),current.World,token);
        await File.WriteAllBytesAsync(Path.Combine(folder,"catalog.json"),current.Metadata,token);
        if (canonical && current.Teaser != null) LocalFolder(folder,"Teasers");
        if (current.Teaser is { } teaser)
            await teaser.ToSequence().WriteManifestAsync(folder, token);
        // Stream one file at a time. The master manuscript stays in the source
        // workspace. Only package references belong in the active library.
        await using var files = new NpgsqlCommand("""
            SELECT f.kind,f.name,f.content_hash,coalesce(f.content,p.content)
            FROM numa_reader.book_files f LEFT JOIN numa_reader.book_file_payloads p
              ON f.content IS NULL AND p.book_id=f.book_id AND p.content_hash=f.content_hash
            WHERE f.book_id=$1 AND f.edition=$2 AND (f.kind IN ('asset','world','editorial')
              OR (f.kind='teaser' AND f.name=ANY($3)))
              AND NOT (f.kind='editorial' AND f.name IN ('manuscript.md','reader-media.json'))
            """,connection,tx);
        files.Parameters.AddWithValue(current.Id);
        files.Parameters.AddWithValue(current.Edition);
        files.Parameters.AddWithValue(TeaserMedia.Files(current.Teaser?.Frames ?? [], current.Teaser?.Intro)
            .Select(f => f.Name).ToArray());
        await using var rows = await files.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess,token);
        while (await rows.ReadAsync(token))
        {
            var kind = rows.GetString(0);
            var name = rows.GetString(1);
            var relative = DevelopmentFile(kind, name,canonical);
            var parent = Path.GetDirectoryName(relative) is { Length: > 0 } directory
                ? LocalFolder(folder, directory.Split(Path.DirectorySeparatorChar)) : folder;
            var expected = rows.GetFieldValue<byte[]>(2);
            var bytes = await rows.GetFieldValueAsync<byte[]>(3,token);
            if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(expected))
                throw new InvalidDataException($"Stored package file failed verification: {name}");
            await using var output = new FileStream(Path.Combine(parent,Path.GetFileName(relative)),FileMode.CreateNew,
                FileAccess.Write,FileShare.None,81920,useAsync:true);
            await output.WriteAsync(bytes,token);
        }
    }
}
