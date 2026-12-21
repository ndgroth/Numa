using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using static Numa.Web.Services.FreeBook;

namespace Numa.Web.Services;

internal sealed class GutenbergCatalogue(BookDownloads downloads)
{
    private const string Catalogue = "https://gutendex.com/books/?copyright=false&languages=en&mime_type=text%2Fplain";

    internal Task<BookPage> SearchAsync(BookSearch search, int page, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page);
        var uri = $"{Catalogue}&page={page}&sort={search.Sort switch
        {
            "descending" => "descending",
            "ascending" => "ascending",
            _ => "popular"
        }}";
        Add("search", search.Words);
        Add("topic", search.Topic);
        return FetchPageAsync(uri, token);

        void Add(string name, string input)
        {
            var value = input.Trim();
            if (value.Length > 0) uri += $"&{name}={Uri.EscapeDataString(value)}";
        }
    }

    internal async Task<(FreeBook Book, byte[] Bytes)> DownloadAsync(int id, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        // Recheck the selected edition and its rights at submission. Neither the browser
        // nor the third-party search index gets to choose a download URL.
        var page = await FetchPageAsync($"{Catalogue}&ids={id}", token);
        if (page.Books is not [var book] || book.Id != id.ToString(CultureInfo.InvariantCulture))
            throw new InvalidDataException("This edition is no longer available for import.");

        var uri = $"https://gutenberg.pglaf.org/cache/epub/{id}/pg{id}.txt";
        var bytes = await downloads.FetchAsync(uri, BookDownloads.TextLimit, TimeSpan.FromSeconds(45), token);
        return (book, bytes);
    }

    private async Task<BookPage> FetchPageAsync(string uri, CancellationToken token)
    {
        var data = await downloads.FetchAsync(uri, BookDownloads.MetadataLimit, TimeSpan.FromSeconds(15), token);
        var page = JsonSerializer.Deserialize<SearchResponse>(data, JsonSerializerOptions.Web);
        if (page?.Results is not { Length: <= 32 } items || page.Count < 0)
            throw new InvalidDataException("Unexpected catalogue response.");
        var books = items.OfType<Entry>()
            .Where(item => item.Id > 0 && item.Copyright is false && item.MediaType == "Text" && item.Languages is ["en"] &&
                           !string.IsNullOrWhiteSpace(item.Title) && item.Formats?.Keys.Any(IsPlainText) == true)
            .DistinctBy(item => item.Id)
            .Select(ToBook).ToArray();
        return new(!string.IsNullOrWhiteSpace(page.Next), books);
    }

    private static bool IsPlainText(string type) =>
        type.Split(';', 2)[0].Trim().Equals("text/plain", StringComparison.OrdinalIgnoreCase);

    private static FreeBook ToBook(Entry item)
    {
        var authors = (item.Authors ?? []).Select(person => Clean(person?.Name, 160))
            .Where(name => name.Length > 0).Take(5);
        var author = Clean(string.Join(" · ", authors), 160);
        var subjects = (item.Subjects ?? []).Select(value => Clean(value, 120)).Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray();
        return new("gutenberg", item.Id.ToString(CultureInfo.InvariantCulture), Clean(item.Title, 200),
            author.Length == 0 ? "Unknown author" : author, subjects, Clean(item.Summaries?.FirstOrDefault(), 1500));
    }

    private sealed record SearchResponse(int Count, string? Next, Entry?[]? Results);
    private sealed record Person(string? Name);
    private sealed record Entry(int Id, string? Title, Person?[]? Authors, string?[]? Subjects, string?[]? Languages,
        string?[]? Summaries, bool? Copyright, [property: JsonPropertyName("media_type")] string? MediaType,
        Dictionary<string, string?>? Formats);
}
