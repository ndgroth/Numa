using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

internal sealed class CatalogueDiscovery
{
    internal enum Access { All, Shelf, Free, Purchase, Preview }
    internal enum Order { Default, HighestRated }

    internal string Query { get; set; } = "";
    internal string Genre { get; set; } = "";
    internal Access Availability { get; set; }
    internal Order Sort { get; set; }
    internal bool Favourites { get; set; }
    internal bool Active => Query.Length != 0 || Genre.Length != 0 || Availability != Access.All ||
        Sort != Order.Default || Favourites;

    internal static string[] Genres(IEnumerable<BookCard> books) => books
        .SelectMany(book => book.Genres ?? []).Where(genre => !string.IsNullOrWhiteSpace(genre))
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal IReadOnlyList<BookCard> Results(IReadOnlyList<BookCard> books,
        IReadOnlyDictionary<string, BookFeedback> feedback, string? sharedBook = null)
    {
        // A shared URL still requires a public shareable card. It never inherits
        // the search or filters from a previous visit to the catalogue.
        if (!string.IsNullOrWhiteSpace(sharedBook))
            return books.Where(book => book.Shareable && book.Id == sharedBook).ToArray();
        if (!Active) return books;

        var term = Query.Trim();
        bool Contains(string value) => ReaderDiscovery.Contains(value, term);
        bool Matches(BookCard book) =>
            Accessible(book) && (!Favourites || feedback.GetValueOrDefault(book.Id)?.IsFavorite == true) &&
            (Genre.Length == 0 || book.Genres?.Contains(Genre, StringComparer.OrdinalIgnoreCase) == true) &&
            (term.Length == 0 || Contains(book.Title) || Contains(book.Author) || Contains(book.Language ?? "") || book.Genres?.Any(Contains) == true ||
                Contains(book.Tagline) || Contains(book.Description));

        var matches = books.Where(Matches);
        // OrderByDescending is stable. Unrated titles follow every scored title.
        if (Sort == Order.HighestRated)
            matches = matches.OrderByDescending(book =>
                feedback.GetValueOrDefault(book.Id) is { RatingCount: > 0 } rating ? rating.AverageRating : null);
        return matches.ToArray();
    }

    // CatalogueOnly already accounts for this reader's ownership. A free
    // title can also be on the shelf, and a purchased title stays on it.
    private bool Accessible(BookCard book) => Availability switch
    {
        Access.Shelf => !book.CatalogueOnly,
        Access.Free => book.FreeToRead,
        Access.Purchase => book.CatalogueOnly && !book.FreeToRead && !book.PreviewOnly,
        Access.Preview => book.PreviewOnly,
        _ => true
    };
}
