using Npgsql;
using System.Text.Json;

namespace Numa.Web.Services;

public sealed partial class PostgresReadingStore
{
    // Do not open the entire shelf (especially personal uploads) to build a
    // selector. Check listing status on the newest edition only.
    public async Task<IReadOnlyList<(string Id,string Title,string Edition)>> BenchmarkTitlesAsync(
        CancellationToken token)
    {
        await using var connection=await OpenAsync(token);
        await EnsureCatalogAsync(connection,token);
        await using var command=new NpgsqlCommand("""
            SELECT DISTINCT ON (e.book_id) e.book_id, e.edition, e.metadata_bytes,
                substring(e.book_bytes from 1 for 4096)
            FROM numa_reader.book_editions e
            WHERE NOT EXISTS (SELECT 1 FROM numa_reader.personal_uploads u WHERE u.book_id=e.book_id)
            ORDER BY e.book_id, string_to_array(e.edition,'.')::integer[] DESC
            LIMIT 512
            """,connection);
        await using var rows=await command.ExecuteReaderAsync(token);
        List<(string Id,string Title,string Edition)> available=[];
        while (await rows.ReadAsync(token))
        {
            try
            {
                if (CatalogMetadata.Parse(rows.GetFieldValue<byte[]>(2)).Unlisted) continue;
                string id=rows.GetString(0);
                available.Add((id,BenchmarkTitle(rows.GetFieldValue<byte[]>(3)) ?? id,rows.GetString(1)));
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                // A title with unverifiable listing terms cannot be selected.
            }
        }
        return available.OrderBy(t=>t.Title,StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string? BenchmarkTitle(byte[] prefix)
    {
        ReadOnlySpan<byte> json=prefix;
        if (HasSceneManifest(prefix))
        {
            int header=SceneManifestHeader.Length+2*sizeof(int);
            if (json.Length<header) return null;
            json=json[header..];
        }
        if (json.StartsWith("\uFEFF"u8)) json=json[3..];
        var reader=new Utf8JsonReader(json,isFinalBlock:false,state:default);
        while (reader.Read())
            if (reader.TokenType==JsonTokenType.PropertyName && reader.CurrentDepth==1 && reader.ValueTextEquals("title"u8))
                return reader.Read() && reader.TokenType==JsonTokenType.String ? reader.GetString() : null;
        return null;
    }
}
