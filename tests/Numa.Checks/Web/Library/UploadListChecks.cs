using Numa.Web.Components;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class UploadListChecks
{
    internal static async Task RunAsync()
    {
        using var list = new UploadManager.UploadList();
        var book = new PersonalUpload(Guid.NewGuid(), "owner", "Reader", "island", "The island",
            "Author", "processing", DateTimeOffset.UtcNow, null, 0) { Progress = "Preparing passages · 1 / 4" };
        await list.RefreshAsync(_ => throw new TimeoutException());
        Check.That(list.RetryPending && list.ShouldPoll(false) && list.ShouldPoll(true) && !list.Allowed,
            "a temporary first-read failure schedules recovery even when the list is empty");
        await list.RefreshAsync(_ => Task.FromResult<IReadOnlyList<PersonalUpload>>([book]));
        Check.That(list.Allowed && !list.RetryPending && list.ShouldPoll(false) && list.Items.Single() == book,
            "a successful read restores the server's progress and retires the retry notice");

        var late = new TaskCompletionSource<IReadOnlyList<PersonalUpload>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = list.RefreshAsync(_ => late.Task);
        list.Invalidate();
        late.SetException(new UnauthorizedAccessException());
        await previous;
        Check.That(list.Allowed && list.Items.Single() == book, "a superseded read cannot invalidate an action in progress");

        var ready = book with { Status = "private", Revision = 1, Progress = null };
        await list.RefreshAsync(_ => Task.FromResult<IReadOnlyList<PersonalUpload>>([ready]));
        Check.That(!list.ShouldPoll(false) && list.ShouldPoll(true), "only a review queue keeps polling completed books");
        await list.RefreshAsync(_ => throw new IOException());
        Check.That(list.ShouldPoll(false) && list.Items.Single() == ready, "a transient failure retains the last known list");
        await list.RefreshAsync(_ => throw new UnauthorizedAccessException());
        Check.That(!list.Allowed && !list.RetryPending && !list.ShouldPoll(true) && list.Items.Count == 0,
            "revoked access clears the list and stops retries");

        using var leaving = new UploadManager.UploadList();
        var pending = new TaskCompletionSource<IReadOnlyList<PersonalUpload>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken readToken = default;
        var read = leaving.RefreshAsync(token => { readToken = token; return pending.Task; });
        leaving.Dispose();
        pending.SetResult([book]);
        await read;
        Check.That(readToken.IsCancellationRequested && !leaving.ShouldPoll(true) && leaving.Items.Count == 0,
            "leaving the page cancels the active read and ignores late results");
        Console.WriteLine("Passed upload list recovery, authorization changes and cancellation.");
    }
}
