using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Keep the home page bounded. It needs only the public covers and summaries
// already used for the library, never the contents of a saved passage.
internal sealed class HomeShelf
{
    internal sealed record Entry(BookCard Book, ShelfTarget Target);
    internal sealed record Row(string Title, string Link, Entry[] Entries);
    internal Entry Featured { get; }
    internal IReadOnlyList<Row> Rows { get; }
    private const int RowLimit = 12;

    internal static IEnumerable<(string Genre, BookCard[] Books)> GenreRows(IEnumerable<BookCard> books)
    {
        var groups = books.SelectMany(book => (book.Genres ?? []).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(genre => (genre, book)))
            .GroupBy(item => item.genre, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() >= 2).OrderByDescending(group => group.Count());
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var titles = group.Take(RowLimit).Select(item => item.book).ToArray();
            if (!titles.Any(book => !seen.Contains(book.Id))) continue;
            seen.UnionWith(titles.Select(book => book.Id));
            yield return (group.Key, titles);
            if (seen.Count >= 36) yield break;
        }
    }

    internal HomeShelf(IReadOnlyList<ShelfListing> books, IReadOnlyDictionary<string, BookFeedback> feedback,
        IReadOnlyDictionary<string,double>? preferences=null)
    {
        bool Favourite(Entry entry) => feedback.GetValueOrDefault(entry.Book.Id)?.IsFavorite == true;
        var entries = books.Select(item => new Entry(item.Book, item.Open())).ToArray();
        var active = entries.Where(entry => entry.Target.Activity != null)
            .OrderByDescending(entry => entry.Target.Activity).Take(RowLimit + 1).ToArray();
        var unread = books.Where(item => item.Matches(ShelfFilter.Unstarted, false))
            .Select(item => item.Book.Id).ToHashSet(StringComparer.Ordinal);
        Featured = active.FirstOrDefault() ?? entries.FirstOrDefault(Favourite)
            ?? entries.FirstOrDefault(entry => unread.Contains(entry.Book.Id)) ?? entries.First();

        var rows = new List<Row>();
        void Add(string title, string link, IEnumerable<Entry> options)
        {
            var items = options.Take(RowLimit).ToArray();
            if (items.Length > 0) rows.Add(new(title, link, items));
        }

        Add("Continue reading", "/bookshelf?view=reading", active.Skip(1));
        var genres = entries.Where(entry => Favourite(entry) || entry.Target.Activity != null)
            .SelectMany(entry => entry.Book.Genres ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var suggestions = entries.Where(entry => entry != Featured && unread.Contains(entry.Book.Id))
            .Select(entry => (Entry: entry, Matches: entry.Book.Genres?.Count(genres.Contains) ?? 0))
            .OrderByDescending(item => item.Matches+(preferences?.GetValueOrDefault(item.Entry.Book.Id)??0)*2)
            .Take(RowLimit).ToArray();
        var candidates = entries.Where(e => e != Featured && unread.Contains(e.Book.Id)).ToArray();
        var shelves = GenreRows(candidates.Select(e => e.Book)).Take(4).ToArray();
        if (!shelves.Any(group => group.Books.Length == candidates.Length))
            Add(suggestions.Any(item => item.Matches > 0 || preferences?.GetValueOrDefault(item.Entry.Book.Id)>0)
                ? "You might like" : "From your library",
                "/bookshelf?view=unread", suggestions.Select(item => item.Entry));
        foreach (var group in shelves)
        {
            Add(group.Genre, "/bookshelf?view=unread&genre=" + Uri.EscapeDataString(group.Genre),
                candidates.Where(e => group.Books.Contains(e.Book)));
        }
        Add("Read together", "/bookshelf?view=together", books.Where(item => item.CanReadTogether)
            .Select(item => new Entry(item.Book, item.Open(together: true)))
            .Where(entry => entry != Featured)
            .OrderByDescending(entry => entry.Target.Activity));
        Add("Favourites", "/bookshelf?view=favourites", entries.Where(Favourite));
        Add("Finished", "/bookshelf?view=finished", books.Where(item => item.Matches(ShelfFilter.Finished, false))
            .Select(item => new Entry(item.Book, new("Your readings", "/bookshelf?title=" + Uri.EscapeDataString(item.Book.Id), null))));
        Rows = rows;
    }
}
