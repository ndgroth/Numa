using Numa.Web.Services;

namespace Numa.Checks;

internal static class BookmarkChecks
{
    internal static async Task RunAsync(BookCatalog catalog)
    {
        await StationAsync();
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new MemoryStore();
        var reader = new ReaderLibrary(catalog, store, await store.BookOwnerAsync("marks", Program.NikaId), writer, menus);
        var start = await reader.StartAsync(Program.NikaId, "as-karla-reich");
        var first = await reader.ChooseAsync(start.Id, start.Revision, "view-karla-reich-1-a", start.SubmissionId);
        Task<ReadingView> Continue() => reader.ChooseAsync(first.Id, first.Revision, "view-karla-reich-2-a", first.SubmissionId);
        var later = await Continue();
        var marked = await reader.SetBookmarkAsync(later.Id, later.Revision, 2, 1, true);
        var replay = await Continue();
        Check.That(marked.Bookmarks is [{ Index: 1 }] && marked.Context!.Checkpoints.Value.Count(c => c.Bookmarked) == 1 &&
            replay.Revision == marked.Revision && replay.Chapter == 22 && replay.Bookmarks.SequenceEqual(marked.Bookmarks),
            "marking an earlier Karla passage preserves the saved chapter and its turn receipt");
        var removed = await reader.SetBookmarkAsync(marked.Id, marked.Revision, 2, 1, false);
        var again = await Continue();
        Check.That(removed.Context!.Checkpoints.Value.All(c => !c.Bookmarked) && again.Bookmarks.Count == 0 &&
            again.Revision == removed.Revision && again.History.SequenceEqual(later.History) &&
            again.Choices.SequenceEqual(later.Choices) && again.Minute == later.Minute && provider.Calls == 0,
            "removing the pin clears its chapter marker and preserves the recorded choices, history and clock");
        Console.WriteLine("Passed earlier passage bookmarks, removal, ownership, lost acknowledgements and fork isolation.");
    }

    private static async Task StationAsync()
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var catalog = new BookCatalog(Program.Fixture("station"));
        var store = new InterruptedStore();
        var reader = new ReaderLibrary(catalog, store, await store.BookOwnerAsync("marks", "station-at-dawn"), writer, menus);
        var opening = await reader.StartAsync("station-at-dawn");
        Task<ReadingView> Wait(ReadingView view) =>
            reader.CustomAsync(view.Id, view.Revision, "wait 1 minute", view.SubmissionId);
        Task<ReadingView> Set(ReadingView view, int target, bool saved) =>
            reader.WithSnapshot(view).SetBookmarkAsync(view.Id, view.Revision, view.History.Count - 1, target, saved);

        var first = await Wait(opening);
        var second = await Wait(first);
        var current = await reader.BookmarkAsync(second.Id, second.Revision, 2);
        store.LoseReply = true;
        var early = await Set(current, 0, true);
        var all = await Set(early, 1, true);
        Check.That(all.Bookmarks.Select(b => b.Index).SequenceEqual([0, 1, 2]) &&
            (await Set(early, 1, true)).Revision == all.Revision && (await Set(all, 1, true)).Revision == all.Revision,
            "bookmarks stay in reading order and repeated requests cannot add duplicate entries");
        var branch = await reader.ForkAsync(all.Id, 1);
        Check.That(branch.Bookmarks.Select(b => b.Index).SequenceEqual([0, 1]),
            "the branch inherits only bookmarks through its starting passage");

        store.LoseReply = true;
        var remaining = await Set(all, 1, false);
        Check.That(remaining.Revision == all.Revision + 1 && remaining.Bookmarks.Select(b => b.Index).SequenceEqual([0, 2]) &&
            (await Set(all, 1, false)).Revision == remaining.Revision && (await Set(remaining, 1, false)).Revision == remaining.Revision,
            "an uncertain or repeated removal cannot restore a pin or change another one");
        await Check.ThrowsAsync<InvalidOperationException>(() => Set(all, 1, true), "a stale tab cannot undo the removal");
        await Check.ThrowsAsync<InvalidOperationException>(() => Set(remaining, -1, false), "a negative turn cannot be removed");
        await Check.ThrowsAsync<InvalidOperationException>(() => Set(remaining, 3, true), "a future turn cannot be bookmarked");
        var other = new ReaderLibrary(catalog, store, await store.BookOwnerAsync("other", "station-at-dawn"), writer, menus);
        await Check.ThrowsAsync<KeyNotFoundException>(() =>
            other.WithSnapshot(remaining).SetBookmarkAsync(remaining.Id, remaining.Revision, 2, 0, false),
            "ownership of the same edition gives no access to another reader’s bookmarks");
        var next = await Wait(remaining);
        await Check.ThrowsAsync<InvalidOperationException>(() => Set(remaining, 1, false),
            "a stale request cannot confirm a removal after another story turn");
        var unpinned = await Set(branch, 1, false);
        var cleared = await Set(unpinned, 0, false);
        var original = await reader.GetAsync(next.Id);
        Check.That(unpinned.Bookmarks is [{ Index: 0 }] && cleared.Bookmarks.Count == 0 &&
            original.Bookmarks.SequenceEqual(remaining.Bookmarks) &&
            original.Revision == remaining.Revision + 1 && original.Minute == opening.Minute + 3 && provider.Calls == 0,
            "clearing current and earlier bookmarks on a branch leaves the original reading independent");
    }

    private sealed class InterruptedStore : MemoryStore
    {
        internal bool LoseReply { get; set; }

        public override async Task<StoredRun> WriteAsync(string owner, PublishedBook book, SavedRun save, int? expected, CancellationToken token = default)
        {
            var stored = await base.WriteAsync(owner, book, save, expected, token);
            if (!LoseReply) return stored;
            LoseReply = false;
            throw new TimeoutException("Lost bookmark reply.");
        }
    }
}
