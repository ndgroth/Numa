using System.Text.Json.Nodes;
using Npgsql;

namespace Numa.Web.Services;

public sealed record ReadingMapUpdate(string BookId,string Edition,string Digest,byte[] Before,byte[] After);

public sealed partial class PostgresReadingStore
{
    // One transaction for the selected titles. No story modules, editions,
    // accounts, reading rows, shared fingerprints or launch settings change.
    public async Task<int> ApplyReadingMapsAsync(IReadOnlyList<ReadingMapUpdate> updates,CancellationToken token)
    {
        if (!SupportsLocalRecovery || updates.Count is <1 or >64 ||
            updates.DistinctBy(u=>u.BookId).Count()!=updates.Count)
            throw new InvalidOperationException("Select distinct local development publications.");
        var books=NumaDataPaths.Books(NumaDataPaths.Root(AppContext.BaseDirectory,modelConfig));
        var staged=new List<(string Temp,string Path,ReadingMapUpdate Update)>();
        await using var connection=await OpenAsync(token);
        await using var tx=await connection.BeginTransactionAsync(token);
        var changed=0;
        try
        {
            foreach (var update in updates.OrderBy(x=>x.BookId,StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (IsUploadBookId(update.BookId)) throw new InvalidOperationException("Use the upload workflow.");
                await LockBookPublicationAsync(connection,tx,update.BookId,token);
                var row=(await ReadEditionsAsync(connection,tx,update.BookId,null,token)).Single();
                var local=NumaDataPaths.FindPublication(books,update.BookId);
                var deployed=row.Metadata.AsSpan().SequenceEqual(update.After);
                if (local?.Edition!=update.Edition || row.Edition!=update.Edition || row.Digest!=update.Digest ||
                    !deployed && !row.Metadata.AsSpan().SequenceEqual(update.Before) || update.After.Length>8*1024*1024)
                    throw new InvalidOperationException($"Publication changed during review for {update.BookId}.");
                var path=Path.Combine(local.Folder,"catalog.json");
                NumaDataPaths.CheckAncestors(path);
                if (!(await File.ReadAllBytesAsync(path,token)).AsSpan().SequenceEqual(update.Before))
                    throw new InvalidOperationException("The on-disk catalogue no longer matches the database.");
                var before=WithoutMap(update.Before);
                var after=WithoutMap(update.After);
                if (!JsonNode.DeepEquals(before,after))
                    throw new InvalidDataException("A map update cannot modify other catalogue settings.");
                var check=new BookCatalog();
                check.Replace([row with { Metadata=update.After }],token);
                var current=check.Current(row.Id);
                var map=current.Metadata.ReadingMap??throw new InvalidDataException("Missing map update.");
                GeographyCoverage.RequireRetention(CatalogMetadata.Parse(row.Metadata).ReadingMap,map);
                if (deployed && update.Before.AsSpan().SequenceEqual(update.After)) continue;
                var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                staged.Add((temp,path,update));
                await File.WriteAllBytesAsync(temp,update.After,token);
                if (deployed) continue;
                await using var write=new NpgsqlCommand("""
                    UPDATE numa_reader.book_editions SET metadata_bytes=$1
                    WHERE book_id=$2 AND edition=$3 AND digest=$4 AND metadata_bytes=$5
                    """,connection,tx);
                write.Parameters.AddWithValue(update.After);
                write.Parameters.AddWithValue(row.Id);
                write.Parameters.AddWithValue(row.Edition);
                write.Parameters.AddWithValue(row.Digest);
                write.Parameters.AddWithValue(row.Metadata);
                if (await write.ExecuteNonQueryAsync(token)!=1) throw new InvalidOperationException("Concurrent catalogue edit.");
                changed++;
            }
            if (changed>0) await AdvanceCatalogRevisionAsync(connection,tx);
            token.ThrowIfCancellationRequested();
            // PostgreSQL is authoritative. Only mirror committed data.
            // A retry after a lost commit reply or file error recognises the
            // exact deployed bytes and can finish an interrupted mirror.
            await tx.CommitAsync(CancellationToken.None);
            if (staged.Count>0)
            {
                await using var verify=await connection.BeginTransactionAsync(CancellationToken.None);
                foreach (var item in staged)
                {
                    await LockBookPublicationAsync(connection,verify,item.Update.BookId,CancellationToken.None);
                    await using var check=new NpgsqlCommand("""
                        SELECT metadata_bytes FROM numa_reader.book_editions
                        WHERE book_id=$1 AND edition=$2 AND digest=$3
                        """,connection,verify);
                    check.Parameters.AddWithValue(item.Update.BookId);
                    check.Parameters.AddWithValue(item.Update.Edition);
                    check.Parameters.AddWithValue(item.Update.Digest);
                    if (await check.ExecuteScalarAsync() is not byte[] live ||
                        !live.AsSpan().SequenceEqual(item.Update.After) ||
                        !(await File.ReadAllBytesAsync(item.Path)).AsSpan().SequenceEqual(item.Update.Before))
                        throw new InvalidOperationException("The map was committed, but a concurrent update changed its deployment. Check the catalogue.");
                    File.Move(item.Temp,item.Path,true);
                }
                await verify.CommitAsync(CancellationToken.None);
            }
            return changed;
        }
        finally
        {
            foreach (var item in staged) File.Delete(item.Temp);
        }

        static JsonObject WithoutMap(byte[] bytes)
        {
            var value=JsonNode.Parse(bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? bytes.AsSpan(3) : bytes)
                ?.AsObject()??throw new InvalidDataException("Missing catalogue.");
            value.Remove("readingMap");
            return value;
        }
    }
}
