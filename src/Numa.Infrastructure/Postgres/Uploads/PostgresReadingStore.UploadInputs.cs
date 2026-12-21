using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private const int UploadPartSize = 1024 * 1024;
    private static readonly string[] UploadMetadata = ["project.json", "source.json"];
    private static readonly string[] UploadOriginals = ["original.pdf", "original.txt"];
    private static readonly string[] OptionalUploadInputs = [PersonalUploadInput.ApprovedArtwork, PersonalUploadInput.CastPackage];

    private static string[] UploadInputNames(Func<string, bool> available)
    {
        var originals = UploadOriginals.Where(available).ToArray();
        if (originals.Length != 1)
            throw new InvalidDataException("A personal upload must have exactly one original manuscript.");
        return [.. UploadMetadata, originals[0], .. OptionalUploadInputs.Where(available)];
    }

    private static async Task StoreUploadInputsAsync(NpgsqlConnection connection,NpgsqlTransaction tx,Guid id,string directory,
        CancellationToken token)
    {
        var names = UploadInputNames(name => File.Exists(Path.Combine(directory, name)));
        var buffer = new byte[UploadPartSize];
        foreach (var name in names)
        {
            await using var file = File.OpenRead(Path.Combine(directory,name));
            if (file.Length is 0 or > 512L * 1024 * 1024)
                throw new InvalidDataException("A manuscript input exceeds its supported size.");
            await using var insert = new NpgsqlCommand("""
                INSERT INTO numa_reader.upload_inputs(upload_id,name,part,content) VALUES($1,$2,$3,$4)
                """,connection,tx);
            insert.Parameters.AddWithValue(id);
            insert.Parameters.AddWithValue(name);
            var part = insert.Parameters.AddWithValue(0);
            var content = insert.Parameters.AddWithValue(buffer);
            for (var index = 0; ; index++)
            {
                var length = await file.ReadAtLeastAsync(buffer,buffer.Length,false,token);
                if (length == 0) break;
                part.Value = index;
                content.Value = length == buffer.Length ? buffer : buffer.AsSpan(0,length).ToArray();
                await insert.ExecuteNonQueryAsync(token);
            }
        }
    }

    public async Task RestoreUploadInputsAsync(Guid id,string directory,CancellationToken token)
    {
        bool Local(string name) => File.Exists(Path.Combine(directory, name));
        if (UploadMetadata.All(Local) && OptionalUploadInputs.All(Local) && UploadOriginals.Count(Local) == 1) return;
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection, token);
        // Discover the original format and attachments without loading manuscript bytes.
        // Older projects may have only a working copy on disk.
        var stored = new HashSet<string>(StringComparer.Ordinal);
        await using (var files = new NpgsqlCommand("SELECT DISTINCT name FROM numa_reader.upload_inputs WHERE upload_id=$1", connection))
        {
            files.Parameters.AddWithValue(id);
            await using var rows = await files.ExecuteReaderAsync(token);
            while (await rows.ReadAsync(token)) stored.Add(rows.GetString(0));
        }
        var names = UploadInputNames(name => stored.Contains(name) || Local(name));
        Directory.CreateDirectory(directory);
        foreach (var name in names)
        {
            if (Local(name)) continue;
            await using var command = new NpgsqlCommand("""
                SELECT part,content FROM numa_reader.upload_inputs WHERE upload_id=$1 AND name=$2 ORDER BY part
                """,connection);
            command.Parameters.AddWithValue(id);
            command.Parameters.AddWithValue(name);
            await using var reader = await command.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess,token);
            if (!await reader.ReadAsync(token))
                throw new FileNotFoundException("This older manuscript has no database copy of the missing input.",name);
            var destination = Path.Combine(directory,name);
            var partial = destination + $".{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var file = File.Create(partial))
                {
                    var expected = 0;
                    do
                    {
                        if (reader.GetInt32(0) != expected++) throw new InvalidDataException("The stored manuscript has a missing part.");
                        await using var part = reader.GetStream(1);
                        await part.CopyToAsync(file,token);
                    }
                    while (await reader.ReadAsync(token));
                }
                File.Move(partial,destination,overwrite:false);
            }
            finally { File.Delete(partial); }
        }
    }

}
