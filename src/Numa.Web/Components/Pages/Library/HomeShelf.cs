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

    internal HomeShelf(IReadOnlyList<ShelfListing> books, IReadOnlyDictionary<string, BookFeedback> feedback)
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
            .OrderByDescending(item => item.Matches).Take(RowLimit).ToArray();
        Add(suggestions.Any(item => item.Matches > 0) ? "You might like" : "From your library",
            "/bookshelf", suggestions.Select(item => item.Entry));
        Add("Read together", "/bookshelf?view=together", books.Where(item => item.CanReadTogether)
            .Select(item => new Entry(item.Book, item.Open(together: true)))
            .Where(entry => entry != Featured)
            .OrderByDescending(entry => entry.Target.Activity));
        Add("Favourites", "/bookshelf?view=favourites", entries.Where(Favourite));
        Rows = rows;
    }
}
