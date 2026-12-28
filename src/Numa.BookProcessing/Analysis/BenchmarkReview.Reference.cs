using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed partial record BenchmarkReview
{
    internal static string? ReferenceId(IConfiguration configuration)
    {
        var requested=configuration["Numa:Benchmark:ReferenceBook"];
        if (string.IsNullOrWhiteSpace(requested)) requested=configuration["Numa:Studio:PlaytestBook"];
        return requested?.Trim() is {Length:>0 and <=200} name &&
            name.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? name : null;
    }

    internal static async Task<PublishedBook?> LoadPublicAsync(PostgresReadingStore store,string id,
        string? edition,CancellationToken token)
    {
        var rows=await store.LoadTitleAsync(id,edition,token);
        if (rows is not [{UploadStatus:null}]) return null;
        var catalog=new BookCatalog();
        catalog.Replace(rows,token);
        return catalog.Latest.FirstOrDefault(b=>b.Book.Id==id && !b.Metadata.Unlisted && b.UploadStatus==null);
    }

    internal static async Task<EditionBenchmark?> ReferenceAsync(string? id,PostgresReadingStore? store,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (id==null || store==null) return null;
        try
        {
            var book=await LoadPublicAsync(store,id,null,token);
            return book==null ? null : await EditionBenchmark.MeasureAsync(book,token);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or TimeoutException or IOException or
            InvalidDataException or FormatException or System.Text.Json.JsonException or InvalidOperationException or
            KeyNotFoundException)
        {
            // An unavailable or malformed reference must not block an
            // unrelated reading. Keep the subject's own gaps available.
            token.ThrowIfCancellationRequested();
            return null;
        }
    }
}
