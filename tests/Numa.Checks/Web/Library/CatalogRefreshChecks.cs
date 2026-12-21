using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class CatalogRefreshChecks
{
    private sealed class Clock : TimeProvider
    {
        public long Milliseconds { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }

    internal static async Task RunAsync()
    {
        var root = Program.Fixture("station");
        var record = CatalogStorageChecks.ReadPackages(root, new BookCatalog(root)).Single();
        var catalog = new BookCatalog();
        var clock = new Clock();
        long revision = 1;
        int loads = 0;
        IReadOnlyList<StoredEdition> records = [record];
        using var service = new CatalogRefreshService(
            _ => { clock.Milliseconds += 5; return Task.FromResult(revision); },
            _ => { loads++; return Task.FromResult(records); },
            catalog, NullLogger<CatalogRefreshService>.Instance, clock);

        using var listener = new MeterListener();
        var counts = new List<string>();
        var durations = new List<(string Outcome, double Milliseconds)>();
        static string Outcome(ReadOnlySpan<KeyValuePair<string, object?>> tags) =>
            tags is [{ Key: "outcome", Value: string outcome }] ? outcome : "unexpected tags";
        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument.Meter.Name == "Numa.Story" && instrument.Name is "numa.catalog.refreshes" or "numa.catalog.refresh.duration")
                source.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((_, count, tags, _) => counts.Add(count == 1 ? Outcome(tags) : "invalid count"));
        listener.SetMeasurementEventCallback<double>((_, elapsed, tags, _) => durations.Add((Outcome(tags), elapsed)));
        listener.Start();

        await service.RefreshAsync();
        var original = catalog.Current(record.Id);
        clock.Milliseconds += 30_000;
        await service.RefreshAsync();
        clock.Milliseconds += 20_000;
        Check.That(service.Heartbeat.Fresh && loads == 1, "an unchanged revision renews readiness without loading every book");
        revision++;
        records = [record with { Digest = "incomplete" }];
        Check.That(!await service.TryRefreshAsync(), "a local refresh failure leaves a committed update pending");
        await Check.ThrowsAsync<InvalidOperationException>(() => service.RefreshAsync(),
            "startup and preview still require a valid catalogue");
        clock.Milliseconds += 25_000;
        await Check.ThrowsAsync<OperationCanceledException>(() => service.TryRefreshAsync(new CancellationToken(true)),
            "shutdown interrupts a pending refresh");
        Check.That(!service.Heartbeat.Fresh && ReferenceEquals(catalog.Current(record.Id), original),
            "failures and cancellations retain the usable snapshot without extending readiness");
        records = [record with { Metadata = """{"unlisted":true}"""u8.ToArray() }];
        Check.That(await service.TryRefreshAsync() && service.Heartbeat.Fresh && loads == 4 &&
            catalog.Latest.Count == 0 && catalog.Edition(record.Id, record.Edition).Digest == original.Digest,
            "the next poll retries the same revision and retains saved edition access");
        Check.That(counts.SequenceEqual(["reloaded", "unchanged", "failed", "failed", "cancelled", "reloaded"]) &&
            durations.Select(row => row.Outcome).SequenceEqual(counts) &&
            durations.All(row => row.Milliseconds == (row.Outcome == "cancelled" ? 0 : 5)),
            $"one count and duration per attempt carry only the refresh outcome. Saw {string.Join(", ", counts)} and {string.Join(", ", durations)}");
        Console.WriteLine("Passed catalogue recovery, cancellation, strict preview and refresh metrics.");
    }
}
