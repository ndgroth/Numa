using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Numa.Web.Services;

[Flags]
internal enum BookSources { None = 0, Gutenberg = 1, Archive = 2, Both = Gutenberg | Archive }
internal sealed record BookSearch(string Words = "", string Topic = "", string Sort = "popular")
{
    internal const int MaximumWordsLength = 160;
    internal const int MaximumTopicLength = 100;
    internal bool IsValid => Words.Length <= MaximumWordsLength && Topic.Length <= MaximumTopicLength;
}
internal sealed record BookPage(bool HasNext, IReadOnlyList<FreeBook> Books);
internal sealed record BookResults(BookSources Next, BookSources Unavailable, IReadOnlyList<FreeBook> Books,
    BookSources Unresolved = BookSources.None);

internal sealed partial record FreeBook(string Provider, string Id, string Title, string Author, string[] Subjects, string Summary)
{
    internal bool IsGutenberg => Provider == "gutenberg";
    internal string SourceName => IsGutenberg ? "Project Gutenberg" : "Internet Archive";
    internal string Source => IsGutenberg ? $"https://www.gutenberg.org/ebooks/{Id}" : $"https://archive.org/details/{Id}";
    internal string FileName => IsGutenberg ? $"pg{Id}.txt" : $"archive-{Id}_djvu.txt";

    // Both indexes contain variant punctuation, inverted names and lifespan dates.
    // Keep volume numbers and meaningful subtitles to avoid merging distinct works.
    internal string WorkKey
    {
        get
        {
            var title = Words(Title.Replace("&", " and ", StringComparison.Ordinal));
            if (title.StartsWith("the ", StringComparison.Ordinal)) title = title[4..];
            if (title.EndsWith(" a novel", StringComparison.Ordinal)) title = title[..^8];
            var name = Dates().Replace(Author.Split('·', 2)[0], "").Trim();
            var parts = name.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var author = Words(parts.Length >= 2 ? $"{parts[1]} {parts[0]}" : name);
            if (title.Length == 0) return $"{Provider}/{Id}";
            return $"{title}|{author}";
        }
    }

    [GeneratedRegex(@"\b\d{4}\b\s*[-–—]?\s*\d{0,4}\??", RegexOptions.NonBacktracking)]
    private static partial Regex Dates();

    private static string Words(string value)
    {
        var result = new StringBuilder();
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
            else if (char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && c is not ('\'' or '’') &&
                     result.Length > 0 && result[^1] != ' ') result.Append(' ');
        }
        return result.ToString().TrimEnd();
    }

    internal static string Clean(string? value, int limit)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= limit) return text;
        var end = char.IsHighSurrogate(text[limit - 2]) ? limit - 2 : limit - 1;
        return text[..end].TrimEnd() + "…";
    }
}

internal sealed class FreeBookCatalogue(GutenbergCatalogue gutenberg, InternetArchiveCatalogue archive)
{
    internal async Task<BookResults> SearchAsync(BookSearch search, int page, BookSources sources, CancellationToken token)
    {
        if (!search.IsValid) throw new ArgumentException("Search filter is too long.");
        // A failure in either collection leaves the other's results available.
        var primary = Query(BookSources.Gutenberg, gutenberg.SearchAsync);
        var supplement = Query(BookSources.Archive, archive.SearchAsync);
        await Task.WhenAll(primary, supplement);
        var first = await primary;
        var second = await supplement;
        return new(first.Next | second.Next, first.Unavailable | second.Unavailable,
            first.Books.Concat(second.Books).DistinctBy(book => book.WorkKey).ToArray(),
            first.Unresolved | second.Unresolved);

        async Task<BookResults> Query(BookSources source, Func<BookSearch, int, CancellationToken, Task<BookPage>> find)
        {
            if ((sources & source) == 0) return new(BookSources.None, BookSources.None, []);
            try
            {
                var result = await find(search, page, token);
                return new(result.HasNext ? source : BookSources.None, BookSources.None, result.Books);
            }
            catch (Exception ex) when (ex is HttpRequestException or
                IOException or InvalidDataException or OperationCanceledException or JsonException or ArgumentException)
            {
                // Leaving the free-book tab can race a transport failure. A cancelled
                // search must still reach the component as cancellation in that case.
                token.ThrowIfCancellationRequested();
                var unresolved = ex is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError };
                return new(BookSources.None, source, [], unresolved ? source : BookSources.None);
            }
        }
    }

    internal Task<(FreeBook Book, byte[] Bytes)> DownloadAsync(string provider, string id, CancellationToken token) =>
        provider switch
        {
            "gutenberg" when int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
                => gutenberg.DownloadAsync(number, token),
            "archive" => archive.DownloadAsync(id, token),
            _ => throw new InvalidDataException("Unknown book source or identifier.")
        };
}

// Each work keeps its first position. Retain the full entry only if a later
// Gutenberg result should replace an earlier scan when the reader goes back.
internal sealed class BookSearchHistory
{
    private readonly Dictionary<string, (int Page, bool Gutenberg, FreeBook? Replacement)> seen = new(StringComparer.Ordinal);

    internal BookResults Merge(int page, BookResults results)
    {
        var unique = new List<FreeBook>();
        foreach (var book in results.Books)
        {
            var key = book.WorkKey;
            if (!seen.TryGetValue(key, out var match) || page < match.Page)
            {
                seen[key] = (page, book.IsGutenberg, null);
                unique.Add(book);
            }
            else if (page == match.Page)
            {
                if (book.IsGutenberg) seen[key] = (page, true, null);
                unique.Add(book.IsGutenberg ? book : match.Replacement ?? book);
            }
            else if (book.IsGutenberg && !match.Gutenberg)
                seen[key] = (match.Page, true, book);
        }
        return results with { Books = unique };
    }
}
