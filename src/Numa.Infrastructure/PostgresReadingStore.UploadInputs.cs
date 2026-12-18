using Npgsql;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    private const int UploadPartSize = 1024 * 1024;
    private static readonly string[] UploadInputNames = ["project.json","source.json","original.pdf"];

    private static readonly string[] OptionalUploadInputs = [PersonalUploadInput.ApprovedArtwork, PersonalUploadInput.CastPackage];

    private static async Task StoreUploadInputsAsync(NpgsqlConnection connection,NpgsqlTransaction tx,Guid id,string directory,
        CancellationToken token)
    {
        var buffer = new byte[UploadPartSize];
        var names = UploadInputNames.Concat(OptionalUploadInputs.Where(name => File.Exists(Path.Combine(directory, name))));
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
        var missing = UploadInputNames.Where(name => !File.Exists(Path.Combine(directory,name))).ToArray();
        var optional = OptionalUploadInputs.Where(name => !File.Exists(Path.Combine(directory, name))).ToArray();
        if (missing.Length == 0 && optional.Length == 0) return;
        await using var connection = await OpenAsync(token);
        await EnsureAccountsAsync(connection);
        Directory.CreateDirectory(directory);
        foreach (var name in missing)
            await RestoreAsync(name, required: true);
        foreach (var name in optional) await RestoreAsync(name, required: false);

        async Task RestoreAsync(string name, bool required)
        {
            await using var command = new NpgsqlCommand("""
                SELECT part,content FROM numa_reader.upload_inputs WHERE upload_id=$1 AND name=$2 ORDER BY part
                """,connection);
            command.Parameters.AddWithValue(id);
            command.Parameters.AddWithValue(name);
            await using var reader = await command.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess,token);
            if (!await reader.ReadAsync(token))
            {
                if (required) throw new FileNotFoundException("This older manuscript has no database copy of the missing input.",name);
                return;
            }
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
