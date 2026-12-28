namespace Numa.Web.Services;

public interface IReadingStore
{
    Task<bool> IsAccountActiveAsync(string id, int passwordVersion, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> OwnedBookIdsAsync(string id, IReadOnlyList<string>? includedBooks = null);
    Task GrantBookAsync(string owner, string bookId, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<string, long>> BookOwnerCountsAsync(IReadOnlyList<string> bookIds);
    Task<StoredRun> GetAsync(string owner, Guid id);
    Task<StoredRun> GetAsync(string owner, Guid id, StoredRun? known, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return GetAsync(owner, id);
    }
    async Task<ReadingEdition> ReadEditionAsync(string owner, Guid id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return ReadingEdition.From((await GetAsync(owner, id)).Save);
    }

    async Task<JournalWindow> ReadWindowAsync(string owner, Guid id, int? firstTurn, int count, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return JournalWindow.From(await GetAsync(owner, id), firstTurn, count);
    }
    Task<IReadOnlyList<RunCard>> ListAsync(string owner);
    Task<IReadOnlyList<RatingDisplay>> RatingMatrixAsync();
    Task<IReadOnlyList<BookFeedback>> BookFeedbackAsync(string owner, IReadOnlyList<string> bookIds);
    Task SetBookFavoriteAsync(string owner, string bookId, bool favorite);
    Task SetBookRatingAsync(string owner, string bookId, int rating);
    Task ImportBookFavoritesAsync(string owner, IReadOnlyList<string> bookIds);
    Task<IReadOnlyDictionary<string, long>> ReviewCountsAsync(IReadOnlyList<string> bookIds);
    Task<IReadOnlyList<BookReview>> ReviewsAsync(string owner, string bookId, int offset, int limit);
    Task<BookReview?> OwnReviewAsync(string owner, string bookId);
    Task SaveReviewAsync(string owner, string bookId, string reviewer, string text);
    Task DeleteAsync(string owner, Guid id, CancellationToken token = default);
    Task<StoredRun> WriteAsync(string owner, PublishedBook book, SavedRun save, int? expected, CancellationToken token = default);
}
