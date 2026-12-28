using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal sealed class TestIdentity(string owner, string? name = null, bool registered = false, int? passwordVersion = null) : AuthenticationStateProvider
{
    public override Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var claim = new Claim(ClaimTypes.NameIdentifier, owner);
        var claims = new List<Claim> { claim };
        if (name is not null) claims.Add(new Claim(ClaimTypes.Name, name));
        if (registered) claims.Add(new Claim("numa.account", "true"));
        if (passwordVersion is int version) claims.Add(ReaderSession.PasswordVersionClaim(version));
        return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(claims, "checks"))));
    }
}

// Each read goes through the same serialization boundary as a persisted reading.
internal class MemoryStore : IReadingStore, IUploadAccess
{
    public string? PersonalBook { get; set; }
    public Task<bool> IsAdministratorAsync(string owner) => Task.FromResult(owner == "reviewer");
    public Task<IReadOnlyList<string>> VisibleUploadIdsAsync(string owner) =>
        Task.FromResult<IReadOnlyList<string>>(owner == "author" && PersonalBook is { } id ? [id] : []);
    public Task<bool> CanReadUploadAsync(string? owner,string bookId) =>
        Task.FromResult(PersonalBook != bookId || owner is "author" or "reviewer");
    public int PasswordVersion { get; set; }
    public Task<bool> IsAccountActiveAsync(string id, int passwordVersion, CancellationToken cancellationToken = default) =>
        Task.FromResult(passwordVersion == PasswordVersion);
    internal async Task<TestIdentity> BookOwnerAsync(string id, string bookId)
    {
        await GrantBookAsync(id, bookId, default);
        return new TestIdentity(id, registered: true);
    }

    private readonly HashSet<(string Account, string Book)> ownership = [("reader-a", "gold-rush")];
    public Task<IReadOnlyList<string>> OwnedBookIdsAsync(string id, IReadOnlyList<string>? includedBooks = null)
    {
        lock (gate)
        {
            foreach (var book in includedBooks ?? []) ownership.Add((id, book));
            return Task.FromResult<IReadOnlyList<string>>(ownership.Where(row => row.Account == id).Select(row => row.Book).ToArray());
        }
    }
    public Task GrantBookAsync(string owner, string bookId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) ownership.Add((owner, bookId));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyDictionary<string, long>> BookOwnerCountsAsync(IReadOnlyList<string> bookIds)
    {
        lock (gate)
            return Task.FromResult<IReadOnlyDictionary<string, long>>(ownership.Where(row => bookIds.Contains(row.Book))
                .GroupBy(row => row.Book).ToDictionary(group => group.Key, group => group.LongCount()));
    }
    public Task<IReadOnlyList<RatingDisplay>> RatingMatrixAsync() => Task.FromResult<IReadOnlyList<RatingDisplay>>([]);
    private sealed record Entry(string Json, RunCard Card, int Revision);
    private readonly Dictionary<(string Owner, Guid Id), Entry> entries = [];
    private readonly Dictionary<(string Owner, string BookId), (bool Favorite, int? Rating)> feedback = [];
    private readonly HashSet<string> favoriteImports = [];
    private readonly Dictionary<(string Owner, string BookId), BookReview> reviews = [];
    private readonly object gate = new();

    public Task<IReadOnlyList<BookFeedback>> BookFeedbackAsync(string owner, IReadOnlyList<string> bookIds)
    {
        lock (gate)
        {
            var result = feedback.Where(pair => bookIds.Contains(pair.Key.BookId))
                .GroupBy(pair => pair.Key.BookId)
                .Select(group => new BookFeedback(group.Key,
                    group.Any(pair => pair.Key.Owner == owner && pair.Value.Favorite),
                    group.LongCount(pair => pair.Value.Favorite),
                    group.Where(pair => pair.Key.Owner == owner).Select(pair => pair.Value.Rating).FirstOrDefault(),
                    group.Where(pair => pair.Value.Rating.HasValue).Select(pair => (double?)pair.Value.Rating).Average(),
                    group.LongCount(pair => pair.Value.Rating.HasValue))).ToList();
            return Task.FromResult<IReadOnlyList<BookFeedback>>(result);
        }
    }

    public Task SetBookFavoriteAsync(string owner, string bookId, bool favorite)
    {
        lock (gate)
        {
            feedback.TryGetValue((owner, bookId), out var prior);
            feedback[(owner, bookId)] = (favorite, prior.Rating);
        }
        return Task.CompletedTask;
    }

    public Task SetBookRatingAsync(string owner, string bookId, int rating)
    {
        if (rating is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(rating));
        lock (gate)
        {
            feedback.TryGetValue((owner, bookId), out var prior);
            feedback[(owner, bookId)] = (prior.Favorite, rating);
        }
        return Task.CompletedTask;
    }

    public Task ImportBookFavoritesAsync(string owner, IReadOnlyList<string> bookIds)
    {
        lock (gate)
            if (favoriteImports.Add(owner))
                foreach (var bookId in bookIds)
                    feedback.TryAdd((owner, bookId), (true, null));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyDictionary<string, long>> ReviewCountsAsync(IReadOnlyList<string> bookIds)
    {
        lock (gate) return Task.FromResult<IReadOnlyDictionary<string, long>>(reviews.Keys.Where(k => bookIds.Contains(k.BookId)).GroupBy(k => k.BookId).ToDictionary(g => g.Key, g => g.LongCount()));
    }
    public Task<IReadOnlyList<BookReview>> ReviewsAsync(string owner, string bookId, int offset, int limit)
    {
        lock (gate) return Task.FromResult<IReadOnlyList<BookReview>>(reviews.Where(p => p.Key.BookId == bookId).OrderByDescending(p => p.Value.Updated).ThenBy(p => p.Key.Owner).Skip(offset).Take(limit).Select(p => p.Value with { IsMine = p.Key.Owner == owner }).ToList());
    }
    public Task<BookReview?> OwnReviewAsync(string owner, string bookId)
    {
        lock (gate) return Task.FromResult(reviews.TryGetValue((owner, bookId), out var review) ? review : null);
    }
    public Task SaveReviewAsync(string owner, string bookId, string reviewer, string text)
    {
        lock (gate) reviews[(owner, bookId)] = new(reviewer, text, DateTimeOffset.UtcNow, true);
        return Task.CompletedTask;
    }

    public virtual Task<StoredRun> GetAsync(string owner, Guid id)
    {
        lock (gate)
        {
            if (!entries.TryGetValue((owner, id), out var entry)) throw new KeyNotFoundException();
            return Task.FromResult(new StoredRun(JsonSerializer.Deserialize<SavedRun>(entry.Json)!,
                entry.Revision, entry.Card.Updated));
        }
    }

    public Task<IReadOnlyList<RunCard>> ListAsync(string owner)
    {
        lock (gate)
            return Task.FromResult<IReadOnlyList<RunCard>>(entries.Where(pair => pair.Key.Owner == owner)
                .Select(pair => pair.Value.Card).ToList());
    }

    public Task DeleteAsync(string owner, Guid id, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        lock (gate)
            if (!entries.Remove((owner, id))) throw new KeyNotFoundException();
        return Task.CompletedTask;
    }

    public virtual Task<StoredRun> WriteAsync(string owner, PublishedBook book, SavedRun save, int? expected, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        lock (gate)
        {
            var key = (owner, save.State.Id);
            entries.TryGetValue(key, out var previous);
            if (previous?.Revision != expected) throw new InvalidOperationException("Stale revision.");
            var revision = (expected ?? -1) + 1;
            var scene = book.Scene(save.State.SceneId);
            var detour = save.Moments[^1].Detour;
            var card = new RunCard(save.State.Id,book.Book.Id,book.Book.Title,detour?.Title ?? scene.Title,
                DateTimeOffset.UtcNow,scene.Ending || detour?.Ending == true) { IsDebug = save.DebugSourceId.HasValue };
            entries[key] = new Entry(JsonSerializer.Serialize(save), card, revision);
            return Task.FromResult(new StoredRun(save, revision, card.Updated));
        }
    }
}

internal static class PersistenceChecks
{
    internal static async Task RunAsync(BookCatalog catalog, PublishedBook published)
    {
        using var stub = new ProviderStub();
        using var http = new HttpClient(stub);
        var (writer, menus) = ProviderStub.Services(http, true);
        var (offlineWriter, offlineMenus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var me = new TestIdentity("reader-a", registered: true);
        var reader = new ReaderLibrary(catalog, store, me, writer, menus);
        var other = new ReaderLibrary(catalog, store, new TestIdentity("reader-b"), offlineWriter, offlineMenus);
        const string prose = "Max kept his hand on the folded edge of the photograph.";
        stub.Reply = (instruction, input) =>
        {
            if (input.TryGetProperty("candidatePassage", out _))
                return WritingQualityChecks.Literary;
            if (input.TryGetProperty("approvedOutcome", out _))
            {
                // Use distinct drafts for the two outcomes. Repeating the previous
                // paragraph verbatim now triggers a continuity repair or fallback.
                var previous=input.GetProperty("previous").GetString();
                return JsonSerializer.Serialize(new { passage = previous==prose ? "The gate swung inward." : prose });
            }
            if (input.TryGetProperty("observations", out _))
                return """{"choices":["choice-2","choice-1"]}""";
            return """{"action":"not-an-authored-outcome"}""";
        };
        var card = (await reader.BooksForReaderAsync()).Single(b => b.Id == published.Book.Id);
        Check.That(card.Author == (published.Metadata.Author ?? published.Book.Author), "catalogue metadata provides the displayed author");
        Check.That((await reader.BookOwnerCountsAsync())[card.Id] == 1, "catalogue owner counts use the ownership records");
        Check.That((await reader.CatalogueForReaderAsync()).Single(b => b.Id == card.Id).CatalogueOnly == false,
            "an owned book is unlocked in the catalogue");
        var named = new ReaderLibrary(catalog, store, new TestIdentity("named-reader", "Camille Laurent"), offlineWriter, offlineMenus);
        await named.SaveReviewAsync(card.Id, "First version");
        await named.SaveReviewAsync(card.Id, "Updated review");
        for (var index = 0; index < 6; index++)
            await new ReaderLibrary(catalog, store, new TestIdentity($"reviewer-{index}"), offlineWriter, offlineMenus).SaveReviewAsync(card.Id, $"Review {index}");
        var firstPage = await named.ReviewsAsync(card.Id, 0);
        var secondPage = await named.ReviewsAsync(card.Id, 1);
        var ownReview = await named.OwnReviewAsync(card.Id);
        Check.That((await named.ReviewCountsAsync())[card.Id] == 7 && firstPage.Count == 5 && secondPage.Count == 2 &&
            ownReview?.Text == "Updated review" && ownReview.Reviewer == "Camille Laurent", "reviews use account names, update in place and paginate");
        Check.That((await other.OwnReviewAsync(card.Id)) is null, "review ownership is isolated");
        await Check.ThrowsAsync<ArgumentException>(() => named.SaveReviewAsync(card.Id, "  "), "empty reviews are rejected");
        var legacyReader = new ReaderLibrary(catalog, store, new TestIdentity("reader-a"), offlineWriter, offlineMenus);
        await legacyReader.ImportFavoritesAsync([card.Id]);
        var ownFeedback = (await reader.FeedbackAsync()).Single(f => f.BookId == card.Id);
        var otherFeedback = (await other.FeedbackAsync()).Single(f => f.BookId == card.Id);
        Check.That(ownFeedback.IsFavorite && !otherFeedback.IsFavorite && otherFeedback.FavoriteCount == 1,
            "favourites are personal while counts are shared");
        await other.SetFavoriteAsync(card.Id, true);
        await reader.SetRatingAsync(card.Id, 5);
        await other.SetRatingAsync(card.Id, 3);
        ownFeedback = (await reader.FeedbackAsync()).Single(f => f.BookId == card.Id);
        Check.That(ownFeedback.FavoriteCount == 2 && ownFeedback.RatingCount == 2 &&
            ownFeedback.AverageRating == 4 && ownFeedback.MyRating == 5,
            "ratings and favourite counts aggregate across readers");
        var unrated = new ReaderLibrary(catalog, store, new TestIdentity("reader-c"), offlineWriter, offlineMenus);
        await unrated.SetFavoriteAsync(card.Id, true);
        var afterUnrated = (await reader.FeedbackAsync()).Single(f => f.BookId == card.Id);
        Check.That(afterUnrated.FavoriteCount == 3 && afterUnrated.RatingCount == 2 && afterUnrated.AverageRating == 4,
            "an unrated reader is excluded from the average");
        await unrated.SetFavoriteAsync(card.Id, false);
        await reader.SetFavoriteAsync(card.Id, false);
        await legacyReader.ImportFavoritesAsync([card.Id]);
        ownFeedback = (await reader.FeedbackAsync()).Single(f => f.BookId == card.Id);
        Check.That(!ownFeedback.IsFavorite && ownFeedback.FavoriteCount == 1 && ownFeedback.MyRating == 5,
            "one-time migration does not restore a removed favourite or erase a rating");
        await Check.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.SetRatingAsync(card.Id, 6), "rating must be within one to five stars");
        var sample = reader.Catalogue().FirstOrDefault(b => b.Sample && b.CatalogueOnly);
        if (sample is not null)
        {
            Check.That(reader.Books().All(b => b.Id != sample.Id), "locked catalogue samples stay off the bookshelf");
            await Check.ThrowsAsync<InvalidOperationException>(() => reader.StartAsync(sample.Id), "locked samples cannot be started directly");
        }
        Check.That(card.CoverUrl.StartsWith("/book-covers/", StringComparison.Ordinal) &&
            card.Scenarios.Any(s => s.Id == "away-dependent"), "published shelf card, cover and optional later scenario");
        var opening = await reader.StartAsync(card.Id);
        var activeBook=catalog.Edition(opening.BookId,card.Edition);
        var openingState=activeBook.StartReading(null);
        Check.That(opening.Choices.SequenceEqual(MenuComposer.Local(activeBook,openingState)) && stub.Calls==0 &&
            opening.Inventory.Count > 0 && opening.History.Count == 1, "initial menu and inventory are local");
        var hidden=StoryEngine.Available(activeBook.Book,openingState).FirstOrDefault(a=>opening.Choices.All(c=>c.Id!=a.Id));
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.ChooseAsync(opening.Id, opening.Revision, hidden?.Id ?? "not-offered"),
            "button submission must use an offered ID");
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.CustomAsync(opening.Id, opening.Revision, "Teleport into the vault"),
            "unknown input cannot advance a save");
        var unchanged = await reader.GetAsync(opening.Id);
        Check.That(unchanged.Revision == opening.Revision && unchanged.History.Count == 1, "rejected input leaves revision and history intact");

        var recalled = await reader.CustomAsync(opening.Id, opening.Revision, "recall-photo");
        var recalledRow = await store.GetAsync("reader-a", opening.Id);
        Check.That(recalledRow.Save.State.Facts.Contains("booth-memory") &&
            recalledRow.Save.Moments[^1].Source == "ai" && recalled.History[^1].Text == prose, "custom input can request a reviewed rendering of a legal action");
        var crossing = await Numa.BookStudio.PreviewNavigation.AdvanceAsync(catalog.For(recalledRow.Save), recalledRow.Save,
            null, "use keys", () => writer);
        var export = ReaderLibrary.Export(crossing);
        Check.That(export.Contains("edition · turn 0") && export.Contains("live AI prose · turn 1") &&
            export.Contains("live AI prose + edition scene · turn 2"),
            "the reading export distinguishes an edition opening, generated prose and a generated transition into an edition scene");
        var savedCalls = stub.Calls;
        var resumed = new ReaderLibrary(catalog, store, me, offlineWriter, offlineMenus);
        var reload = await resumed.GetAsync(opening.Id);
        Check.That(stub.Calls == savedCalls && reload.Choices.SequenceEqual(recalled.Choices) &&
            reload.History.SequenceEqual(recalled.History) && reload.Minute == recalled.Minute, "reload preserves the exact generated menu, text and time");
        Check.That((await other.RunsAsync()).Count == 0, "library listing isolates readers");
        await Check.ThrowsAsync<KeyNotFoundException>(() => other.GetAsync(opening.Id), "another profile cannot open this reading");
        await Check.ThrowsAsync<KeyNotFoundException>(() => other.DeleteAsync(opening.Id), "another profile cannot delete this reading");
        await Check.ThrowsAsync<KeyNotFoundException>(() => other.ForkAsync(opening.Id, 0), "another profile cannot branch this reading");
        await Check.ThrowsAsync<InvalidOperationException>(() => resumed.BookmarkAsync(opening.Id, opening.Revision),
            "out-of-date revision is rejected");
        var marked = await resumed.BookmarkAsync(opening.Id, reload.Revision);
        Check.That(marked.Bookmarks.Count == 1 && marked.History.Count == reload.History.Count, "bookmark is separate from story history");
        var hall = await resumed.CustomAsync(opening.Id, marked.Revision, "use keys");
        var branched = await resumed.ForkAsync(hall.Id, 0);
        var branchRow = await store.GetAsync("reader-a", branched.Id);
        Check.That(branched.Id != hall.Id && branchRow.Save.ParentId == hall.Id && branchRow.Save.ParentTurn == 0 &&
            branched.Choices.SequenceEqual(opening.Choices) && branched.Bookmarks.Count == 0 &&
            !branchRow.Save.State.Facts.Contains("booth-memory") && !StoryEngine.Visited(branchRow.Save.State).Contains("hall"),
            "fork retains the earlier menu and removes later memories, visits and bookmarks");
        Check.That((await resumed.GetAsync(hall.Id)).History.Count == 3, "fork leaves the original reading in place");

        // Send the same observed revision twice. Whether scheduling overlaps in the service or
        // in the test store, exactly one request can append a turn for that revision.
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> Compete()
        {
            await signal.Task;
            try { await resumed.CustomAsync(branched.Id, branched.Revision, "text Karla"); return true; }
            catch (InvalidOperationException) { return false; }
        }
        var race = new[] { Compete(), Compete() };
        signal.SetResult();
        var outcomes = await Task.WhenAll(race);
        Check.That(outcomes.Count(won => won) == 1 && (await resumed.GetAsync(branched.Id)).History.Count == 2,
            "two submissions of the same revision append only one turn");

        var late = await resumed.StartAsync(card.Id, "away-dependent");
        foreach (var id in new[] { "rest-in-private", "refuse-contact", "confirm-unsupported" })
            late = await resumed.CustomAsync(late.Id, late.Revision, id);
        Check.That(late.Ended && late.Choices.Count == 0, "a confirmed failure remains an ending on reload");
        var retry = await resumed.ForkAsync(late.Id, 2);
        retry = await resumed.CustomAsync(retry.Id, retry.Revision, "ride-from-door");
        Check.That(retry.Ended && retry.SceneTitle != late.SceneTitle && (await resumed.GetAsync(late.Id)).Ended,
            "retry can reach a different authored ending without erasing the former one");
        await resumed.DeleteAsync(retry.Id);
        await Check.ThrowsAsync<KeyNotFoundException>(() => resumed.GetAsync(retry.Id), "deleted reading cannot be opened");
        Check.That((await resumed.GetAsync(late.Id)).Ended, "deleting a fork keeps its original reading");
        Console.WriteLine("Passed library save round-trip, profile isolation, stale/racing changes, bookmarks and replay forks with an in-memory store.");
    }
}
