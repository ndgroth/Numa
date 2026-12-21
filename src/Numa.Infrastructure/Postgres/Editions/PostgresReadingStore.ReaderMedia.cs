using System.Security.Cryptography;
using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    // Editorial media corrections may supplement a published edition without
    // changing the text, save identity, or immutable package asset hashes.
    public async Task ApplyReaderMediaAsync(string path,CancellationToken token)
    {
        var file=new FileInfo(path);
        if (!file.Exists || file.Length is <2 or >524288) throw new InvalidDataException("Invalid media guide size.");
        var bytes=await File.ReadAllBytesAsync(path,token);
        var guide=ReaderMediaGuide.Parse(bytes);
        await using var connection=await OpenAsync(token);
        await EnsureCatalogAsync(connection,token);
        await using var tx=await connection.BeginTransactionAsync(token);
        await LockBookPublicationAsync(connection,tx,guide.BookId,token);
        var record=(await ReadEditionsAsync(connection,tx,guide.BookId,guide.Edition,token)).SingleOrDefault();
        if (record==null || record.Digest!=guide.Digest || record.UploadStatus!=null)
            throw new InvalidDataException("Select the exact published editorial edition.");
        var assets=record.Assets.ToDictionary(a=>a.Name,StringComparer.Ordinal);
        var additions=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach (var portrait in guide.Portraits)
        {
            if (assets.ContainsKey(portrait.File)) continue;
            if (additions.Count>=64) throw new InvalidDataException("Too many supplemental portraits.");
            var source=new FileInfo(Path.Combine(file.DirectoryName!,portrait.File));
            if (!source.Exists || source.Length is <16 or >8*1024*1024 ||
                source.Attributes.HasFlag(FileAttributes.ReparsePoint) || additions.Values.Sum(v=>v.Length)+source.Length>64*1024*1024)
                throw new InvalidDataException("Supply bounded portrait files next to the guide.");
            var image=await File.ReadAllBytesAsync(source.FullName,token);
            var hash=SHA256.HashData(image);
            if (!Convert.ToHexString(hash).Equals(portrait.Sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The portrait differs from the reviewed image.");
            assets.Add(portrait.File,new(portrait.File,hash));
            additions.Add(portrait.File,image);
        }
        var check=new BookCatalog();
        check.Replace([record with { ReaderMedia=bytes, Assets=assets.Values.ToArray() }],token);
        var edition=check.Edition(record.Id,record.Edition);
        if (record.ReaderMedia!=null && bytes.AsSpan().SequenceEqual(record.ReaderMedia) && additions.Count==0) return;
        foreach (var (name,image) in additions)
            await StoreEditionFileAsync(connection,tx,edition,"asset",name,image,token);
        await using var replace=new NpgsqlCommand("""
            DELETE FROM numa_reader.book_files WHERE book_id=$1 AND edition=$2
                AND kind='editorial' AND name='reader-media.json'
            """,connection,tx);
        replace.Parameters.AddWithValue(record.Id);
        replace.Parameters.AddWithValue(record.Edition);
        await replace.ExecuteNonQueryAsync(token);
        await StoreEditionFileAsync(connection,tx,edition,"editorial","reader-media.json",bytes,token);
        await AdvanceCatalogRevisionAsync(connection,tx);
        await tx.CommitAsync(token);
    }
}
