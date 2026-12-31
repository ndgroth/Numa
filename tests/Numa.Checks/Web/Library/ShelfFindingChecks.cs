using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ShelfFindingChecks
{
    internal static Task RunAsync()
    {
        var book = new BookCard("harbour", "L’été à Brest", "René", "Hidden synopsis", "", "1.0", [],
            Genres: ["Comédie"]);
        var saved = DateTimeOffset.UnixEpoch;
        var older = new RunCard(Guid.NewGuid(), book.Id, book.Title, "Le café", saved, false)
        {
            Viewpoint = "Hélène", PathName = "L’ancre", Chapter = 3, Preview = "Private excerpt"
        };
        var reopened = older with
        {
            Id = Guid.NewGuid(), SceneTitle = "The market", Viewpoint = "Éric", PathName = null,
            Opened = saved.AddDays(1)
        };
        var picker = older with
        {
            Id = Guid.NewGuid(), SceneTitle = "Choose", IsPicker = true, Updated = saved.AddDays(2),
            Viewpoint = null, PathName = null
        };
        var ending = picker with { Id = Guid.NewGuid(), IsPicker = false, Ended = true, SceneTitle = "Home" };
        var lobby = new TogetherReading(Guid.NewGuid(), "Inès", "Au théâtre", true, false);
        var unread = new ShelfListing(book, [], [], true);
        var waiting = unread with { Solo = [picker], Shared = [lobby] };
        Check.That(unread.Matches(ShelfFilter.Unstarted, false) && waiting.Matches(ShelfFilter.Unstarted, false) &&
            waiting.Resume is null && !(waiting with { Solo = [ending] }).Matches(ShelfFilter.Unstarted, false) &&
            !(waiting with { Shared = [lobby with { Waiting = false }] }).Matches(ShelfFilter.Unstarted, false),
            "a picker or waiting lobby alone leaves a book unstarted, unlike completed or active paths");
        Check.That(unread.Matches(ShelfFilter.Together, false) &&
            !(unread with { HasSharedRoute = false }).Matches(ShelfFilter.Together, false) &&
            !(unread with { Book = book with { Personal = true, Shareable = true } }).Matches(ShelfFilter.Together, false),
            "Read together uses route availability and excludes uploads even when shareable");

        var listing = waiting with { Solo = [picker, ending, reopened, older] };
        Check.That(listing.Resume == reopened && !listing.Matches(ShelfFilter.Unstarted, false) &&
            listing.Matches(ShelfFilter.Reading, false) && listing.Matches(ShelfFilter.Finished, false) &&
            listing.Matches(ShelfFilter.Favourites, true) && !listing.Matches(ShelfFilter.Favourites, false),
            "resume the most recently active solo path and skip newer completed and unstarted entries");
        foreach (var query in new[] { " L'ete ", "rene", "COMEDIE", "" })
            Check.That(listing.Search(query) == listing, "book metadata matches preserve all paths");
        foreach (var query in new[] { "CAFE", "helene", "l'ancre" })
            Check.That(listing.Search(query) is { MatchingReadings: true, Solo.Length: 1, Shared.Length: 0 } match &&
                match.Resume == older, "a scene, viewpoint or path name finds and resumes the exact matching save");
        foreach (var query in new[] { "ines", "theatre" })
            Check.That(listing.Search(query) is { MatchingReadings: true, Solo.Length: 0, Shared.Length: 1, Resume: null },
                "a shared role or route finds the invitation without offering an unrelated solo path");
        Check.That(listing.Search("Home") is { Solo.Length: 1, Resume: null } &&
            listing.Search("Private excerpt") == null && listing.Search("Hidden synopsis") == null &&
            listing.Search(" ")?.Resume == reopened, "search only visible labels and keep the original shelf unchanged");
        var playtest = reopened with { Id = Guid.NewGuid(), Updated = saved.AddDays(3), IsDebug = true };
        var trials = unread with { Solo = [playtest, ending with { IsDebug = true }] };
        Check.That(trials is { Resume: null, LastActive: null } && trials.Matches(ShelfFilter.Unstarted, false) &&
            !trials.Matches(ShelfFilter.Reading, false) && !trials.Matches(ShelfFilter.Finished, false),
            "active and completed debug readings leave ordinary bookshelf progress untouched");
        var mixed = unread with { Solo = [playtest, reopened] };
        Check.That(mixed.Resume == reopened && mixed.LastActive == reopened.LastActive &&
            mixed.Search("debug reading") is { Resume: null, Solo: [var found] } && found.Id == playtest.Id,
            "a newer debug reading remains searchable and individually deletable without replacing Resume or last activity");
        var room = lobby with { Waiting = false, Updated = saved.AddDays(2) };
        var shared = mixed with { Shared = [room] };
        Check.That(mixed.Open().Link == $"/read/{reopened.Id:D}" && listing.Open().Link == mixed.Open().Link &&
            shared.Open().Link == room.Link && (shared with { Shared = [room with { Finished = true }] }).Open() == mixed.Open() &&
            listing.Open(together: true).Link == lobby.Link && mixed.Open(together: true).Link == $"/together/start/{book.Id}",
            "covers open the latest active path, skip completed rooms and keep the shared shelf inside Read Together");
        Check.That((unread with { Solo = [picker] }).Open().Link == $"/read/{picker.Id:D}" &&
            unread.Open().Link == null && trials.Open().Link == null,
            "an unfinished viewpoint picker can be reused without sending a fresh reader into a playtest");
        var more = Enumerable.Range(0, 20).Select(i => unread with
        {
            Book = book with { Id = $"new-{i}", Title = $"Story {i}", Genres = i == 19 ? book.Genres : ["Voyage"] }
        }).ToArray();
        var home = new HomeShelf([.. more, shared], new Dictionary<string, BookFeedback>());
        var suggested = home.Rows.Single(row => row.Title == "You might like");
        var adaptive=new HomeShelf([.. more,shared],new Dictionary<string,BookFeedback>(),
            new Dictionary<string,double> { [more[10].Book.Id]=.65,[more[^1].Book.Id]=-.25 });
        Check.That(adaptive.Featured==home.Featured &&
            Array.FindIndex(adaptive.Rows.Single(r=>r.Title=="You might like").Entries,e=>e.Book.Id==more[10].Book.Id) is >=0 and <10,
            "Personal recommendations must help order the unread row without replacing Resume.");
        Check.That(home.Featured.Target.Link == room.Link && suggested.Entries.Length == 12 &&
            suggested.Entries[0].Book == more[^1].Book &&
            home.Rows.All(row => row.Entries.Length <= 12 && !row.Entries.Contains(home.Featured)),
            "the home screen prioritises active readings and bounds recommendations ranked by familiar genres");
        Check.That(home.Featured.Target.Run is null && mixed.Open().Run == reopened &&
            home.Rows.Single(r => r.Title == "Voyage").Entries.Length == 12,
            "only the selected solo reading supplies teasers and genre rows respect the cover limit");
        var groups = HomeShelf.GenreRows([book with { Genres = ["A", "B", "a"] },
            book with { Id = "other", Genres = ["A", "B"] }]).ToArray();
        Check.That(groups.Length == 1 && groups[0].Books.Length == 2, "duplicate genre shelves are suppressed");
        var station = new BookCatalog(Program.Fixture("station")).Latest.First();
        var edition = station.Book;
        var listingMetadata = new CatalogMetadata { Presentation = new(1, [new("Welcome", edition.Cover)]) };
        listingMetadata.ValidateReaderMetadata(edition);
        Check.That(new PresentationSlide("Public").Public && !new PresentationSlide("Later", Chapter: 2).Public &&
            !new PresentationSlide("Private", Viewpoint: "guide").Public, "only unrestricted slides are public");
        var legacy = station with
        {
            Metadata = listingMetadata with { Presentation = new(1, [
                new("Later", Chapter: 2), new("Platform", edition.Cover) { Video = "teaser-2.mp4" },
                new("Private", Viewpoint: "guide"), new("Train", edition.Cover)
            ]) }
        };
        Check.That(legacy.PublicTeasers is [{ Text: "Platform", VideoUrl: { } film }, { Text: "Train", ImageUrl: var image }] &&
            film.EndsWith("?slide=1&preview=clip", StringComparison.Ordinal) && image.EndsWith("?slide=3", StringComparison.Ordinal),
            "opening teasers preserve the public media order and source indexes without revealing later or private scenes");
        foreach (var invalid in new BookPresentation[] { new(2, []), new(1, [new("Missing", "../unpublished.jpg")]),
            new(1, [new("Wrong viewpoint", Viewpoint: "unknown-role")]), new(1, [], new string('x', 4001)) })
        {
            try
            {
                (listingMetadata with { Presentation = invalid }).ValidateReaderMetadata(edition);
                throw new InvalidOperationException("Accepted invalid book presentation.");
            }
            catch (Numa.Core.BookValidationException) { }
        }
        Console.WriteLine("Passed bookshelf filters, accent-insensitive saved path search and direct resume.");
        return Task.CompletedTask;
    }
}
