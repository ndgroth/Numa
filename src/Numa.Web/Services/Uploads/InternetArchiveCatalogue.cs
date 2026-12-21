using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

internal sealed partial class InternetArchiveCatalogue(BookDownloads downloads)
{
    private const int PageSize = 10;
    private const int MaxResults = 10_000; // Advanced Search's sorted paging limit.
    private const string Fields = "identifier,title,creator,subject,mediatype,format,language,licenseurl,collection,access-restricted-item";
    private const string Filter = "mediatype:texts AND (language:eng OR language:en OR language:English) " +
        "AND licenseurl:http*publicdomain* AND format:DjVuTXT AND NOT access-restricted-item:true AND NOT collection:gutenberg";

    internal async Task<BookPage> SearchAsync(BookSearch search, int page, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page);
        if (page > MaxResults / PageSize) return new(false, []);
        var sort = search.Sort switch
        {
            "descending" => "publicdate desc",
            "ascending" => "publicdate asc",
            _ => "downloads desc"
        };
        // Only literal words enter the Archive's fielded query language.
        var query = Filter;
        foreach (Match word in Words().Matches(search.Words))
            query += $" AND (title:\"{word.Value}\" OR creator:\"{word.Value}\")";
        foreach (Match word in Words().Matches(search.Topic))
            query += $" AND subject:\"{word.Value}\"";
        var uri = $"https://archive.org/advancedsearch.php?q={Uri.EscapeDataString(query)}" +
            $"&fl[]={Fields.Replace(",", "&fl[]=")}&sort[]={Uri.EscapeDataString(sort)}&sort[]=identifier%20asc" +
            $"&rows={PageSize}&page={page}&output=json";
        using var data = await MetadataAsync(uri, token);
        var response = Field(data.RootElement, "response");
        var docs = Field(response, "docs");
        var count = Field(response, "numFound");
        if (docs.ValueKind != JsonValueKind.Array || docs.GetArrayLength() > PageSize ||
            count.ValueKind != JsonValueKind.Number || !count.TryGetInt64(out var total) || total < 0)
            throw new InvalidDataException("Unexpected Internet Archive response.");
        var books = docs.EnumerateArray().Where(item => Values(item, "format").Contains("DjVuTXT"))
            .Select(ReadBook).OfType<FreeBook>().DistinctBy(book => book.Id).ToArray();
        return new(page * PageSize < Math.Min(total, MaxResults), books);
    }

    internal async Task<(FreeBook Book, byte[] Bytes)> DownloadAsync(string id, CancellationToken token)
    {
        if (!Identifier().IsMatch(id)) throw new InvalidDataException("Invalid Internet Archive identifier.");
        using var data = await MetadataAsync($"https://archive.org/metadata/{id}", token);
        var root = data.RootElement;
        var files = Field(root, "files");
        if (Restricted(root, "is_dark") || ReadBook(Field(root, "metadata")) is not { } book ||
            book.Id != id || files.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("This Internet Archive edition is unavailable.");

        // A public item can include private files. Accept a text derivative only,
        // never the metadata's server, external links or a second book's path.
        var names = files.EnumerateArray().Where(file => !Restricted(file, "private") &&
                Field(file, "format").ToString() == "DjVuTXT" &&
                long.TryParse(Field(file, "size").ToString(), out var size) && size is > 0 and <= BookDownloads.TextLimit)
            .Select(file => Field(file, "name").ToString())
            .Where(name => name.Length <= 255 && name.EndsWith("_djvu.txt", StringComparison.OrdinalIgnoreCase) &&
                !name.Any(char.IsControl) && name.IndexOfAny(['/', '\\', '%']) < 0)
            .Take(2).ToArray();
        if (names is not [var fileName])
            throw new InvalidDataException("This item does not have a single readable book text.");
        var uri = $"https://archive.org/download/{id}/{Uri.EscapeDataString(fileName)}";
        var bytes = await downloads.FetchAsync(uri, BookDownloads.TextLimit,
            TimeSpan.FromSeconds(45), token, target => DeliveryHost().IsMatch(target.IdnHost) &&
                Uri.UnescapeDataString(target.AbsolutePath).EndsWith($"/items/{id}/{fileName}", StringComparison.Ordinal));
        return (book, bytes);
    }

    private async Task<JsonDocument> MetadataAsync(string uri, CancellationToken token) =>
        JsonDocument.Parse(await downloads.FetchAsync(uri, BookDownloads.MetadataLimit, TimeSpan.FromSeconds(15), token));

    private static FreeBook? ReadBook(JsonElement item)
    {
        var id = Field(item, "identifier").ToString();
        var title = FreeBook.Clean(Values(item, "title").FirstOrDefault(), 200);
        if (!Identifier().IsMatch(id) || title.Length == 0 || Field(item, "mediatype").ToString() != "texts" ||
            Restricted(item, "access-restricted-item") || Restricted(item, "private") ||
            Values(item, "collection").Any(name => name.Contains("gutenberg", StringComparison.OrdinalIgnoreCase)) ||
            !Values(item, "language").Select(value => value.Trim().ToLowerInvariant()).DefaultIfEmpty("")
                .All(value => value is "en" or "eng" or "english") ||
            !Values(item, "licenseurl").DefaultIfEmpty("").All(value => PublicDomain().IsMatch(value.Trim()))) return null;

        var author = FreeBook.Clean(Values(item, "creator").FirstOrDefault(), 160);
        var subjects = Values(item, "subject").Select(value => FreeBook.Clean(value, 120))
            .Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray();
        return new("archive", id, title, author.Length > 0 ? author : "Unknown author", subjects,
            "This text comes from a scan. Character recognition can introduce errors in the text and chapter headings.");
    }

    private static JsonElement Field(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? value : default;

    private static bool Restricted(JsonElement item, string key) =>
        Field(item, key).ToString().ToLowerInvariant() is not ("" or "false" or "0");

    private static IEnumerable<string> Values(JsonElement item, string key)
    {
        var value = Field(item, key);
        if (value.ValueKind == JsonValueKind.String) yield return value.GetString()!;
        if (value.ValueKind == JsonValueKind.Array)
            foreach (var part in value.EnumerateArray())
                if (part.ValueKind == JsonValueKind.String) yield return part.GetString()!;
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.NonBacktracking)]
    private static partial Regex Words();
    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9_.-]{0,99}\z", RegexOptions.NonBacktracking)]
    private static partial Regex Identifier();
    [GeneratedRegex(@"\Ahttps?://creativecommons\.org/publicdomain/(?:mark|zero)/1\.0/?\z", RegexOptions.NonBacktracking)]
    private static partial Regex PublicDomain();
    [GeneratedRegex(@"\A(?:ia|dn)[0-9]+\.[a-z]{2}\.archive\.org\z", RegexOptions.NonBacktracking)]
    private static partial Regex DeliveryHost();
}
