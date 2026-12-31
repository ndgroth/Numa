using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class TurnReplayChecks
{
    internal static async Task RecoveryAsync(BookCatalog catalog)
    {
        await CheckInterruptedWritesAsync();
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new InterruptedStore();
        var reader = new ReaderLibrary(catalog, store, await store.BookOwnerAsync("replay", Program.NikaId), writer, menus);
        var start = await reader.StartAsync(Program.NikaId, "as-karla-reich");
        Task<ReadingView> Send() => reader.ChooseAsync(start.Id, start.Revision, "view-karla-reich-1-a", start.SubmissionId);
        var sent = await Send();
        store.LoseAcknowledgement = true;
        var marked = await reader.BookmarkAsync(sent.Id, sent.Revision, 1);
        SameResult(marked, await Send());
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            reader.ChooseAsync(start.Id, start.Revision, "view-karla-reich-1-b", start.SubmissionId),
            "a bookmark cannot make another decision match the original submission");
        var later = await reader.ChooseAsync(marked.Id, marked.Revision, "view-karla-reich-2-a", marked.SubmissionId);
        await Check.ThrowsAsync<InvalidOperationException>(Send, "the next turn replaces the old receipt");
        Check.That(marked.Revision == sent.Revision + 1 && later.Bookmarks is [{ Index: 1 }] &&
            later.Chapter == 22 && provider.Calls == 0, "Karla's marked decision and next chapter survive a lost acknowledgement");
        Console.WriteLine("Passed lost write acknowledgements, bookmark races and exact turn recovery.");
    }

    private static async Task CheckInterruptedWritesAsync()
    {
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var store = new InterruptedStore();
        var reader = new ReaderLibrary(new BookCatalog(Program.Fixture("station")), store,
            await store.BookOwnerAsync("replay", "station-at-dawn"), writer, menus);
        var start = await reader.StartAsync("station-at-dawn");
        var id = start.Id;
        Activity? recovered = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Numa.Story",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == "turn" && Equals(activity.GetTagItem("submission"), start.SubmissionId))
                    recovered = activity;
            }
        };
        ActivitySource.AddActivityListener(listener);
        Task<ReadingView> Wait(ReadingView view) =>
            reader.WithSnapshot(view).CustomAsync(id, view.Revision, "wait 1 minute", view.SubmissionId);
        store.LoseAcknowledgement = true;
        var first = await Wait(start);
        Check.That(first.Revision == start.Revision + 1 && first.Minute == start.Minute + 1 &&
            recovered?.GetTagItem("replayed") is true && recovered.GetTagItem("outcome") is "replayed" &&
            recovered.GetTagItem("error") is null, "an acknowledged-on-reread turn records one replay and one elapsed minute");

        Task<ReadingView> Mark() => reader.WithSnapshot(first).BookmarkAsync(id, first.Revision, 1);
        store.BeforeWrite = Mark;
        var marked = await Mark();
        SameResult(marked, await Mark());
        SameResult(marked, await Wait(start));
        Check.That(marked.Revision == first.Revision + 1 && marked.Bookmarks is [{ Index: 1 }],
            "racing and repeated bookmarks change the storage revision once");
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.BookmarkAsync(id, first.Revision),
            "a caller without a passage index must still present the current revision");
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.BookmarkAsync(id, marked.Revision, 0),
            "the current revision cannot mark a different passage");
        await Check.ThrowsAsync<InvalidOperationException>(() =>
            reader.CustomAsync(id, start.Revision, "wait 2 minutes", start.SubmissionId),
            "a changed request cannot replay a bookmarked turn");
        var second = await Wait(marked);
        store.BeforeWrite = () => Wait(second);
        await Check.ThrowsAsync<InvalidOperationException>(() => reader.BookmarkAsync(id, second.Revision, 2),
            "a racing turn must not inherit the previous passage's bookmark");
        var latest = await reader.GetAsync(id);
        Check.That(latest.Minute == start.Minute + 3 && latest.Bookmarks is [{ Index: 1 }] && provider.Calls == 0,
            "only the requested passage was marked and each wait advanced the clock once");
    }

    private sealed class InterruptedStore : MemoryStore
    {
        internal bool LoseAcknowledgement { get; set; }
        internal Func<Task<ReadingView>>? BeforeWrite { get; set; }

        public override async Task<StoredRun> WriteAsync(string owner, PublishedBook book, SavedRun save, int? expected, CancellationToken token = default)
        {
            if (BeforeWrite is { } compete)
            {
                BeforeWrite = null;
                await compete();
            }
            var stored = await base.WriteAsync(owner, book, save, expected, token);
            if (!LoseAcknowledgement) return stored;
            LoseAcknowledgement = false;
            throw new TimeoutException("Connection interrupted after commit.");
        }
    }

    internal static async Task PostgresAsync()
    {
        if (Environment.GetEnvironmentVariable("NUMA_CHECK_LOCAL_POSTGRES") != "1") return;
        var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(),Environment.CurrentDirectory);
        await using var database = new PostgresReadingStore(connection);
        await SituationViewChecks.RunAsync(database);
        await DialogueInputChecks.RunAsync(database);
        await ActionFeasibilityChecks.RunAsync(database);
        await WorldRuleChecks.RunAsync(database);
        await SequenceAndVolumeChecks.RunAsync(database);
        await DivergenceChecks.RunAsync(database);
        await LawChecks.RunAsync(database);
        await EmergentChecks.RunAsync(database);
        await EnvironmentContinuityChecks.RunAsync(database);
        await AiCreditChecks.RunAsync(database,connection);
        await BookDatabaseChecks.RunAsync(database,connection);
        Console.WriteLine("Passed opt-in reading and catalogue checks in the local Numa PostgreSQL database.");
    }

    private static void SameResult(ReadingView first, ReadingView replay) =>
        Check.That(first.Id == replay.Id && first.Revision == replay.Revision && first.Minute == replay.Minute &&
            first.History.SequenceEqual(replay.History) && first.Choices.SequenceEqual(replay.Choices) &&
            first.Passage.SequenceEqual(replay.Passage) && first.Situations.SequenceEqual(replay.Situations) && first.ImageUrl == replay.ImageUrl,
            "replay returns the exact committed passage, art, journal and available choices");
}
