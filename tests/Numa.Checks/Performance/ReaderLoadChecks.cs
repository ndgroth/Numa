using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReaderLoadChecks
{
    private const int PoolSize = 6;

    internal static async Task RunAsync(int readers, int turns)
    {
        if (readers is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(readers));
        if (turns is < 1 or > 50) throw new ArgumentOutOfRangeException(nameof(turns));

        var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(), Environment.CurrentDirectory);
        PostgresReadingStore Store(string name) => new(new NpgsqlConnectionStringBuilder(connection)
        {
            ApplicationName = "numa-reader-load-" + name,
            MaxPoolSize = PoolSize
        }.ConnectionString);
        await using var first = Store("first");
        await using var second = Store("second");
        await first.InitializeCatalogAsync();
        await second.InitializeCatalogAsync();

        var catalog = new BookCatalog(Program.Fixture("station"));
        var book = catalog.Current("station-at-dawn");
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        ReaderLibrary Library(PostgresReadingStore store, string owner)
        {
            var credit = new AiCreditAccess(store);
            var (writer, menus) = ProviderStub.Services(http, false, credit, store);
            return new ReaderLibrary(catalog, store, new TestIdentity(owner), writer, menus, credit);
        }

        var samples = new double[readers * turns];
        var retries = new double[samples.Length];
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessions = new List<(ReaderLibrary Local, ReaderLibrary Peer, ReadingView Opening)>(readers);
        var created = new List<(string Owner, Guid Id)>(readers);
        try
        {
            // Initialise both stores and all private fixture readings before the
            // timed phase. A known ID permits cleanup even after an uncertain insert.
            for (var i = 0; i < readers; i++)
            {
                var owner = "reader-load-" + Guid.NewGuid().ToString("N");
                var opening = PreviewNavigation.Open(book, book.StartReading(null));
                created.Add((owner, opening.State.Id));
                var local = i % 2 == 0 ? first : second;
                var peer = i % 2 == 0 ? second : first;
                await local.WriteAsync(owner, book, opening, null);
                var library = Library(local, owner);
                sessions.Add((library, Library(peer, owner), await library.GetAsync(opening.State.Id)));
            }
            await Check.ThrowsAsync<KeyNotFoundException>(() =>
                second.GetAsync("unrelated-" + created[0].Owner, created[0].Id), "the other instance enforces ownership");

            var runs = Enumerable.Range(0, readers).Select(ExerciseAsync).ToArray();
            var clock = Stopwatch.StartNew();
            start.SetResult();
            await Task.WhenAll(runs);
            clock.Stop();
            Check.That(provider.Calls == 0, "offline reader load dispatched no provider requests");
            Console.WriteLine($"PostgreSQL · {readers} readers · two pools of {PoolSize} · {samples.Length} committed turns " +
                $"and {retries.Length} cross-instance retries in {clock.Elapsed.TotalSeconds:F3} s · " +
                $"{samples.Length / clock.Elapsed.TotalSeconds:F2} committed turns/s including retries and final reloads.");
            Report("Turn", samples);
            Report("Retry", retries);
        }
        finally
        {
            await Task.WhenAll(created.Select(async row =>
            {
                try { await first.DeleteAsync(row.Owner, row.Id); }
                catch (KeyNotFoundException) { /* The seed insert never committed. */ }
            }));
        }

        async Task ExerciseAsync(int index)
        {
            var (local, peer, view) = sessions[index];
            await start.Task;
            for (var i = 0; i < turns; i++)
            {
                var sample = index * turns + i;
                var begin = Stopwatch.GetTimestamp();
                var committed = await local.WithSnapshot(view).CustomAsync(view.Id, view.Revision,
                    "wait 1 minute", view.SubmissionId);
                samples[sample] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                begin = Stopwatch.GetTimestamp();
                var retry = await peer.CustomAsync(view.Id, view.Revision, "wait 1 minute", view.SubmissionId);
                retries[sample] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                Check.That(committed.Revision == view.Revision + 1 && committed.Minute == view.Minute + 1 &&
                    retry.Id == view.Id && retry.Revision == committed.Revision && retry.Minute == committed.Minute &&
                    retry.History.Count == i + 2 && retry.History[^1] == committed.History[^1] &&
                    retry.Choices.SequenceEqual(committed.Choices), "the peer replays the same committed turn exactly once");
                view = retry;
                (local, peer) = (peer, local);
            }
            var restored = await peer.GetAsync(view.Id);
            Check.That(restored.Revision == turns && restored.History.SequenceEqual(view.History) &&
                restored.Choices.SequenceEqual(view.Choices), "the final reading and journal reopen on the other instance");
        }
    }

    private static void Report(string operation, double[] samples)
    {
        Array.Sort(samples);
        double Percentile(int percent) => samples[(int)Math.Ceiling(samples.Length * percent / 100d) - 1];
        Console.WriteLine($"{operation} latency (ms) · p50 {Percentile(50):F2} · p95 {Percentile(95):F2} · p99 {Percentile(99):F2}");
    }
}
