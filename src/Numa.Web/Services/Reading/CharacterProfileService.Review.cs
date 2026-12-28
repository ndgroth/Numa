using System.Runtime.CompilerServices;
using Numa.Core;

namespace Numa.Web.Services;

internal sealed record ProfileReviewSession(ProfileReviewIndex Index, int Revision, long AuthorRevision, string? ContactWarning = null);

internal sealed partial class CharacterProfileService
{
    // The publication key expires with the catalogue entry. Author edits
    // and newly approved estimates invalidate its shared review separately.
    private static readonly ConditionalWeakTable<BookEdition, ReviewCache> Reviews = new();

    internal async Task<ProfileReviewSession> OpenReviewAsync(Guid id, int revision, CancellationToken token)
    {
        var owner = await access.OwnerAsync(token);
        var row = await store.GetAsync(owner, id, last, token);
        if (row.Revision != revision) throw new InvalidOperationException("The reading changed. Reopen the character profile.");
        var published = catalog.For(row.Save);
        var editor = await profiles.OpenAsync(published, token);
        var cache = Reviews.GetValue(published.Book, static _ => new());
        var index = await cache.LoadAsync(editor, token);
        return new(index, row.Revision, editor.AuthorRevision, editor.ContactWarning);
    }

    internal sealed class ReviewCache
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        private object? baseline;
        private long revision;
        private ProfileReviewIndex? value;

        internal async Task<ProfileReviewIndex> LoadAsync(ProfileEditions.Editor editor, CancellationToken token)
        {
            await gate.WaitAsync(token);
            try
            {
                var book = editor.Edition.Book;
                if (value != null && revision == editor.AuthorRevision && ReferenceEquals(baseline, book.ProfileBaseline))
                    return value;
                var result = new ProfileReviewIndex(book, editor.Cast, token, editor.Discoveries);
                token.ThrowIfCancellationRequested();
                revision = editor.AuthorRevision;
                baseline = book.ProfileBaseline;
                return value = result;
            }
            finally { gate.Release(); }
        }
    }
}
