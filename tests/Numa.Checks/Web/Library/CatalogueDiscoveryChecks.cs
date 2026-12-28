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
        var preview = new ShopPreview("preview-bay", owned.Title, owned.Author, "French", 7,
            ["Mystery"], "Intro", "Blurb", "Excerpt", ["A", "B"], owned.Id);
        var merged = ShopPreviewPackage.Merge(books, [preview]);
        Check.That(merged.Count == books.Length && merged[0] is { PreviewOnly: true, CatalogueOnly: true,
            FreeToRead: false, Shareable: false, PriceCents: null, Teasers.Count: 2, Sections: 7 } &&
            !merged.Contains(owned) && !owned.PreviewOnly, "a shop preview replaces only the listing, preserving library access");
        foreach (var filter in new[] { CatalogueDiscovery.Access.Purchase, CatalogueDiscovery.Access.Free, CatalogueDiscovery.Access.Shelf })
            Check.That(!new CatalogueDiscovery { Availability = filter }.Results(merged, feedback).Contains(merged[0]),
                "a locked preview cannot be purchased, started or owned");
        Check.That(new CatalogueDiscovery { Availability = CatalogueDiscovery.Access.Preview, Query = "French" }
            .Results(merged, feedback).Single().Id == preview.Id, "locked previews are searchable by language");
        Check.That(ShopPreviewPackage.Merge(books, [preview with { Id = paid.Id }]).Contains(paid),
            "an actual edition takes precedence over a preview of the same ID");
        var sequence = preview with { Captions = null, Teaser = [new(3, "Opening"), new(1, "Next"), new(2, "Last")] };
        ShopPreviewPackage Read(ShopPreviewPackage input) => ShopPreviewPackage.Parse(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(input, System.Text.Json.JsonSerializerOptions.Web));
        var legacy = sequence with { Teaser = [new(0, "Cover"), .. sequence.Teaser!, new(1, "Repeated")] };
        Check.That(Read(new(1, [preview])).Books.Single().Card().Teasers.Count == 2 &&
            Read(new(2, [legacy])).Books.Single().Card().Teasers.Select(t => t.Text)
                .SequenceEqual(["Next", "Last", "Opening"]),
            "legacy previews play each numbered scene once without inserting a cover");
        try
        {
            Read(new(2, [sequence with { Teaser = [new(4, "Unknown"), new(1, "Next"), new(2, "Last")] }]));
            throw new InvalidOperationException("Accepted an unavailable teaser image.");
        }
        catch (InvalidDataException) { }
        var eight = sequence with { Teaser = Enumerable.Range(1, 8).Reverse()
            .Select(i => new ShopTeaserFrame(i, $"Scene {i}")).ToArray() };
        var card = Read(new(3, [eight with { PriceCents = 999 }])).Books.Single().Card();
        Check.That(card is { PriceCents: 999, Currency: "EUR", PreviewOnly: true, CatalogueOnly: true, FreeToRead: false } &&
            new CatalogueDiscovery { Availability = CatalogueDiscovery.Access.Purchase }.Results([card], feedback).Count == 0,
            "a preview list price does not make the book purchasable");
        var backdrop = BookBackdrop.From([card, card with { Personal = true },
            owned with { Teasers = [new("Cover", owned.CoverUrl)] }], [eight]).Single();
        Check.That(backdrop.Id == card.Id && backdrop.LibraryId == owned.Id && backdrop.Photos.Length == 8 &&
            backdrop.Photos.SequenceEqual(Enumerable.Range(1, 8).Select(i => $"/shop-art/preview-bay/{i}")) &&
            !backdrop.Photos.Contains(card.CoverUrl),
            "backgrounds use public scene photos in number order, never covers or private books");
        foreach (var invalid in new[] { 0, 1, 9 })
        {
            var frames = eight.Teaser!.ToArray();
            frames[0] = new(invalid, "Invalid frame");
            try
            {
                Read(new(3, [eight with { Teaser = frames }]));
                throw new InvalidOperationException("Accepted a duplicate, cover or unavailable scene.");
            }
            catch (InvalidDataException) { }
        }
        var digest = new string('A', 64);
        var movieFrames = eight.Teaser!.ToArray();
        movieFrames[0] = movieFrames[0] with { VideoSha256 = digest };
        var movieCard = Read(new(3, [eight with { Teaser = movieFrames }])).Books.Single().Card();
        var movieBackdrop = BookBackdrop.From([movieCard]).Single();
        Check.That(movieBackdrop.Videos?.Count == 1 &&
            movieBackdrop.Videos[movieCard.Teasers[^1].ImageUrl] == movieCard.Teasers[^1].VideoUrl &&
            movieCard.Teasers[^1].Text == "Scene 8" && movieCard.Teasers[0].VideoUrl == null,
            "sorting keeps clips and captions attached to their own public photos");
        movieFrames[0] = movieFrames[0] with { VideoSha256 = "unverified" };
        try
        {
            Read(new(3, [eight with { Teaser = movieFrames }]));
            throw new InvalidOperationException("Accepted an invalid video checksum.");
        }
        catch (InvalidDataException) { }
        var attachment = new EditionTeaser(1, owned.Id, owned.Edition, digest,
            eight.Teaser!.Select(frame => new EditionTeaser.Frame(frame.Image, frame.Text, digest)).ToArray());
        attachment.Frames[0] = attachment.Frames[0] with { VideoSha256 = digest };
        var reviewed = EditionTeaser.Parse(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(attachment,
            System.Text.Json.JsonSerializerOptions.Web));
        var playback = reviewed.For(owned.Id, owned.Edition, digest);
        Check.That(playback[^1].VideoUrl?.EndsWith("/8/" + digest + ".mp4", StringComparison.Ordinal) == true &&
            playback[^1].ImageUrl.EndsWith("/8/" + digest, StringComparison.Ordinal) && playback[0].VideoUrl == null,
            "edition video is bound to the reviewed frame and digest");
        Check.That(playback.Select(t => t.Text).SequenceEqual(Enumerable.Range(1,8).Select(i => $"Scene {i}")) &&
            reviewed.Frames.Select(t => t.Image).SequenceEqual(Enumerable.Range(1,8).Reverse()),
            "an edition teaser plays in scene number order without changing its reviewed register");
        var shortEdition = reviewed with { Version = 2, Frames = [reviewed.Frames[1], reviewed.Frames[6]] };
        Check.That(shortEdition.For(owned.Id, owned.Edition, digest).Select(f => f.Text)
            .SequenceEqual(["Scene 2", "Scene 7"]), "sparse teaser numbers play in order without synthetic scenes");
        try
        {
            reviewed.For(owned.Id, owned.Edition, new string('B', 64));
            throw new InvalidOperationException("Applied a teaser to another edition digest.");
        }
        catch (InvalidDataException) { }
        Console.WriteLine("Passed catalogue search, genre, ownership, favourites, ratings and shared links.");
        return Task.CompletedTask;
    }
}
