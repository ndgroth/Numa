using Numa.BookStudio;
using Numa.Web.Components.Pages;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingRecoveryChecks
{
    internal static async Task RunAsync()
    {
        var catalog = new BookCatalog(Program.Fixture("station"));
        var book = catalog.Current("station-at-dawn");
        var store = new InterruptedStore();
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        const string owner = "station-reader";
        var library = new ReaderLibrary(catalog, store, new TestIdentity(owner), writer, menus);
        var seed = PreviewNavigation.Open(book, book.StartReading(null));
        var id = seed.State.Id;
        await store.WriteAsync(owner, book, seed, null);
        var recovery = new ReadingRecovery();
        store.Failure = new IOException("internal connection detail");
        Check.That(await recovery.LoadAsync(library, id, null) is null && recovery is
            { Blocked: true, Checking: false, Status: "Unconfirmed" }, "initial interruption leaves retry available");
        store.Failure = null;
        var first = (await recovery.LoadAsync(library, id, null))!;
        Check.That(!recovery.Blocked && first.Revision == 0, "a read retry reopens the existing reading");

        recovery.Interrupt();
        store.Failure = new TimeoutException();
        Check.That(await recovery.LoadAsync(library, id, first) is null && recovery.Blocked,
            "a failed check never confirms the save");
        store.Failure = null;
        var marked = await library.BookmarkAsync(id, first.Revision, 0);
        store.Pause = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var checking = recovery.LoadAsync(library, id, first);
        Check.That(recovery is { Checking: true, Blocked: true } && await recovery.LoadAsync(library, id, first) is null,
            "an outstanding check excludes repeated clicks");
        store.Pause.SetResult();
        var same = (await checking)!;
        Check.That(!recovery.Blocked && marked.Revision == same.Revision && !ReadingRecovery.Changed(first, same) &&
            same.Bookmarks.Count == 1, "a bookmark-only revision keeps the draft scope and current panel");

        var next = await library.CustomAsync(id, same.Revision, "wait 1 minute", same.SubmissionId);
        recovery.Interrupt();
        var current = (await recovery.LoadAsync(library, id, same))!;
        Check.That(ReadingRecovery.Changed(same, current) && current.History.SequenceEqual(next.History) &&
            current.Revision == next.Revision && store.Writes == 3 && provider.Calls == 0,
            "a check after a lost response retrieves the saved turn without submitting again");
        Check.That(ReadingRecovery.Changed(current, current with { Ended = true }) &&
            ReadingRecovery.Changed(current, current with { ViewpointId = "another" }),
            "ending or changing viewpoint resets stale tools even with the same history length");
        recovery.Interrupt();
        await Check.ThrowsAsync<KeyNotFoundException>(() => recovery.LoadAsync(library, Guid.NewGuid(), null),
            "a missing reading remains distinct from an interruption");
        Check.That(!recovery.Blocked, "a missing reading ends the pending check");
        Console.WriteLine("Passed interrupted opening, retry, bookmark and stale-tab recovery.");
    }

    private sealed class InterruptedStore : MemoryStore
    {
        public Exception? Failure { get; set; }
        public TaskCompletionSource? Pause { get; set; }
        public int Writes { get; private set; }

        public override async Task<StoredRun> GetAsync(string owner, Guid id)
        {
            if (Failure is { } failure) throw failure;
            if (Pause is { } pause) await pause.Task.WaitAsync(TimeSpan.FromSeconds(5));
            return await base.GetAsync(owner, id);
        }

        public override Task<StoredRun> WriteAsync(string owner, PublishedBook book, SavedRun save, int? expected, CancellationToken token = default)
        {
            Writes++;
            return base.WriteAsync(owner, book, save, expected, token);
        }
    }
}
