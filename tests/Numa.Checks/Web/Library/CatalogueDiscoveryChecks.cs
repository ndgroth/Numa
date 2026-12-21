using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CatalogueDiscoveryChecks
{
    internal static Task RunAsync()
    {
        var owned = new BookCard("bay", "La baie", "André", "Un café dans l’avant-port.", "", "1.0", [],
            Genres: ["Mystery", "Adventure"], PriceCents: 500, Tagline: "Wait for the fête");
        var free = new BookCard("boat", "The skiff", "Lou", "A regatta", "", "2.0", [],
            Genres: ["mystery"], CatalogueOnly: true, PriceCents: 0) { Shareable = true };
        var paid = new BookCard("isle", "Alone", "Sam", "A crossing", "", "1.0", [],
            Genres: ["Historical mystery"], CatalogueOnly: true, PriceCents: 350);
        var unrated = new BookCard("train", "Last train", "Lou", "A station", "", "1.0", []);
        BookCard[] books = [unrated, owned, free, paid];
        Dictionary<string, BookFeedback> feedback = new()
        {
            [owned.Id] = new(owned.Id, false, 40, 5, 3.5, 2),
            [free.Id] = new(free.Id, true, 1, 3, 4.5, 6),
            [paid.Id] = new(paid.Id, true, 20, null, 4.5, 22)
        };
        var discovery = new CatalogueDiscovery();
        IReadOnlyList<BookCard> Results() => discovery.Results(books, feedback);
        Check.That(!discovery.Active && Results().SequenceEqual(books), "preserve default catalogue order");
        foreach (var query in new[] { "BAIE", "Andre", "  cafe dans l'avant-port ", "fete", "Adventure" })
        {
            discovery.Query = query;
            Check.That(Results().Single() == owned, "search title, author, description, tagline and genre with accents");
        }
        discovery = new() { Genre = "Mystery" };
        Check.That(CatalogueDiscovery.Genres(books).Length == 3 && Results().SequenceEqual([owned, free]),
            "genre names ignore casing while excluding partial matches");
        discovery = new() { Availability = CatalogueDiscovery.Access.Shelf };
        Check.That(Results().SequenceEqual([unrated, owned]), "a purchased book stays on the shelf regardless of price");
        discovery.Availability = CatalogueDiscovery.Access.Free;
        Check.That(Results().Single() == free, "the free filter follows the start-reading action");
        discovery.Availability = CatalogueDiscovery.Access.Purchase;
        Check.That(Results().Single() == paid, "exclude owned and free books from purchase options");
        discovery = new() { Sort = CatalogueDiscovery.Order.HighestRated };
        Check.That(Results().SequenceEqual([free, paid, owned, unrated]),
            "use average reader ratings, preserve tied order and put unrated books last");
        discovery.Favourites = true;
        discovery.Genre = "mystery";
        discovery.Query = "regatta";
        Check.That(Results().Single() == free, "combine favourites with genre and description");
        feedback[free.Id] = feedback[free.Id] with { IsFavorite = false };
        Check.That(Results().Count == 0 && discovery.Results(books, feedback, free.Id).Single() == free &&
            discovery.Results(books, feedback, owned.Id).Count == 0 && discovery.Results(books, feedback, "missing").Count == 0,
            "reflect changed favourites while targeted links bypass filters only for shareable entries");
        Console.WriteLine("Passed catalogue search, genre, ownership, favourites, ratings and shared links.");
        return Task.CompletedTask;
    }
}
