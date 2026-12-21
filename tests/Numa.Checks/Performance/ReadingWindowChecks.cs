using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ReadingWindowChecks
{
    internal static async Task RunAsync(bool rehearseRollback = false)
    {
        var catalog = new BookCatalog(Program.Fixture("station"));
        var book = catalog.Current("station-at-dawn");
        var owner = "windows-check-" + Guid.NewGuid().ToString("N");
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, menus) = ProviderStub.Services(http, false);
        var connection = NumaLocalConnection.Resolve(new ConfigurationBuilder().Build(), Environment.CurrentDirectory);
        await using var database = new PostgresReadingStore(connection);
        var library = new ReaderLibrary(catalog, database, new TestIdentity(owner), writer, menus);
        var source = PreviewNavigation.Open(book, book.StartReading(null));
        var id = source.State.Id;
        try
        {
            await database.WriteAsync(owner, book, source, null);
            var view = await library.GetAsync(id);
            await CompareAsync(view, 0, 1);
            await MeasureAsync();
            var turnTimes = new List<double>(8);
            const int longReading = 208;
            for (int turn = 1; turn <= longReading; turn++)
            {
                var start = Stopwatch.GetTimestamp();
                var reader = library.WithSnapshot(view);
                var action = turn switch { 63 => "follow-chen", 65 => "return-to-captain", _ => "wait 1 minute" };
                view = turn switch
                {
                    2 => await reader.ChangeEnvironmentAsync(id, view.Revision, "it starts raining", view.SubmissionId),
                    137 => await reader.ChangeEnvironmentAsync(id, view.Revision, "reset environment", view.SubmissionId),
                    _ => await reader.CustomAsync(id, view.Revision, action, view.SubmissionId)
                };
                if (turn <= 8 || turn > longReading - 8) turnTimes.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                if (turn is 8 or longReading)
                {
                    Console.WriteLine($"Through turn {turn}, median submission {Median(turnTimes):F2} ms over {turnTimes.Count} turns.");
                    turnTimes.Clear();
                    await MeasureAsync();
                }
            }

            var full = await database.GetAsync(owner, id);
            await ProfileAsync(database, owner, id, book);
            await CheckReadCancellationAsync(database, owner, id);
            var same = await database.GetAsync(owner, id, full);
            Check.That(ReferenceEquals(full, same), "an authorized unchanged tab reuses the loaded segmented snapshot");
            Check.That(await database.ReadEditionAsync(owner, id, default) == ReadingEdition.From(full.Save),
                "media gets the exact saved edition from the head");
            foreach (var first in new[] { 0, 1, 62, 64, 65, 66, 126, 128, 132, longReading })
                await CompareAsync(view, first, 12);

            var recent = await database.ReadWindowAsync(owner, id, null, SoundFrame.ContextMomentLimit, default);
            Check.That(recent.Save.Moments.Count == SoundFrame.ContextMomentLimit &&
                JsonSerializer.Serialize(SoundFrame.FromReading(book, recent.Save)) ==
                    JsonSerializer.Serialize(SoundFrame.FromReading(book, full.Save)),
                "the bounded sound frame keeps the same cues and recent audible evidence");
            var oldWeather = await database.ReadWindowAsync(owner, id, 63, 3, default);
            Check.That(StoryEnvironment.At(oldWeather.Save.State, 63) == StoryEnvironment.At(full.Save.State, 63) &&
                StoryEnvironment.At(oldWeather.Save.State, 63)?.Kind == "rain" &&
                StoryEnvironment.At(oldWeather.Save.State, 138) is null,
                "historical weather and later resets survive outside the selected delta block");
            await Check.ThrowsAsync<KeyNotFoundException>(() => database.ReadEditionAsync(owner + "-other", id, default),
                "edition lookup respects ownership");
            await Check.ThrowsAsync<KeyNotFoundException>(() => database.ReadWindowAsync(owner + "-other", id, 63, 3, default),
                "journal range respects ownership");
            await Check.ThrowsAsync<KeyNotFoundException>(() => database.GetAsync(owner + "-other", id, full),
                "a known snapshot cannot bypass authorization");
            view = await library.WithSnapshot(view).BookmarkAsync(id, view.Revision);
            var changed = await database.GetAsync(owner, id, full);
            Check.That(changed.Revision == full.Revision + 1 && changed.Save.Bookmarks.SequenceEqual([longReading]),
                "a changed storage revision invalidates a tab snapshot without advancing the story");
            await Check.ThrowsAsync<InvalidOperationException>(
                () => library.JournalPageAsync(id, full.Revision, 62, 12), "a stale page cannot mix reading revisions");
            if (rehearseRollback) await RehearseRollbackAsync(database, connection, owner, changed);

            var pinned = await library.WithSnapshot(view).SetBookmarkAsync(id, view.Revision, longReading, 63, true);
            var retry = await library.SetBookmarkAsync(id, view.Revision, longReading, 63, true);
            Check.That(pinned.Revision == retry.Revision && retry.Bookmarks.Select(b => b.Index).SequenceEqual([63, longReading]),
                "repeating an earlier bookmark keeps the stored journal in reading order");
            var unpinned = await library.WithSnapshot(retry).SetBookmarkAsync(id, retry.Revision, longReading, 63, false);
            var persisted = await database.GetAsync(owner, id);
            Check.That(persisted.Revision == unpinned.Revision && persisted.Save.Bookmarks.SequenceEqual([longReading]) &&
                persisted.Save.State.Revision == longReading && persisted.Save.LastSubmission == full.Save.LastSubmission &&
                persisted.Save.Moments[63].Text == full.Save.Moments[63].Text, "unpinning leaves the earlier turn and latest receipt intact");

            // Damage a sealed block outside the recent projection on this
            // disposable reading. A selected damaged block still fails.
            await using var inspection = new NpgsqlConnection(connection);
            await inspection.OpenAsync();
            var legacyId = Guid.NewGuid();
            try
            {
                var legacyTurns = full.Save.State.Turns.ToList();
                legacyTurns[1] = legacyTurns[1] with { ConditionChanges = new Dictionary<string, string?> { ["chart"] = "damp" } };
                legacyTurns[136] = legacyTurns[136] with { ConditionChanges = new Dictionary<string, string?> { ["chart"] = null } };
                var legacy = full.Save with { State = full.Save.State with { Id = legacyId, Turns = legacyTurns } };
                var forecast = book with { Metadata = new() {
                    WeatherByScene = new Dictionary<string,WeatherOutlook> { [legacy.State.SceneId]=new("wind","rain") }
                }};
                await database.WriteAsync(owner, forecast, legacy, null);
                var media = await database.ReadWindowAsync(owner, legacyId, null, 2, default);
                Check.That(media.Save.SceneArrivalMinute() == legacy.SceneArrivalMinute() &&
                    media.Save.SceneArrivalMinute() < media.Save.Moments[0].Minute,
                    "the compact weather projection retains the visit day beyond the audio window");
                var withIndex = await database.ReadWindowAsync(owner, legacyId, 63, 3, default);
                Check.That(WorldRules.ConditionsAt(withIndex.Save.State, 63)?.GetValueOrDefault("chart") == "damp" &&
                    WorldRules.ConditionsAt(withIndex.Save.State, 138) is null,
                    "the journal preserves historical item conditions and their removal outside the page");
                await using var strip = new NpgsqlCommand(
                    "UPDATE numa_reader.readings SET save_json=save_json #- '{1,journalMediaChanges}' WHERE id=$1", inspection);
                strip.Parameters.AddWithValue(legacyId);
                await strip.ExecuteNonQueryAsync();
                var page = await database.ReadWindowAsync(owner, legacyId, 63, 3, default);
                Check.That(page.FirstTurn == 63 && page.Save.Moments.Count == 3 &&
                    StoryEnvironment.At(page.Save.State, 63)?.Kind == "rain" &&
                    WorldRules.ConditionsAt(page.Save.State, 63)?.GetValueOrDefault("chart") == "damp",
                    "an earlier segmented head still projects the exact historical conditions");
            }
            finally { await database.DeleteAsync(owner, legacyId); }

            await using var damage = new NpgsqlCommand(
                "UPDATE numa_reader.reading_journal SET entry='{}'::bytea WHERE reading_id=$1 AND turn_no=1", inspection);
            damage.Parameters.AddWithValue(id);
            Check.That(await damage.ExecuteNonQueryAsync() == 1, "the disposable reading has sealed history to test");
            await Check.ThrowsAsync<InvalidDataException>(() => database.ReadWindowAsync(owner, id, 0, 4, default),
                "a selected corrupt block cannot display");
            Check.That((await database.ReadWindowAsync(owner, id, null, 2, default)).LastTurn == longReading &&
                await database.ReadEditionAsync(owner, id, default) == ReadingEdition.From(full.Save),
                "media does not read an unrelated sealed block");
            Check.That(provider.Calls == 0, "offline reader projections and choices use no provider");
        }
        finally { await database.DeleteAsync(owner, id); }
        Console.WriteLine("Passed bounded reading projections, legacy inline reads, delta blocks, ownership and revision checks.");

        async Task CompareAsync(ReadingView view, int first, int count)
        {
            var page = await library.JournalPageAsync(id, view.Revision, first, count);
            Check.That(page.Select(entry => entry.Turn).SequenceEqual(view.History.Skip(first).Take(count)) &&
                page.All(entry => entry.Passage.Value.SequenceEqual(view.Passages[entry.Turn.Index].Value)),
                $"journal page {first} redisplays the exact saved text, origin and attribution");
        }

        async Task MeasureAsync()
        {
            const int samples = 12;
            var stored = await database.GetAsync(owner, id);
            var known = library.WithSnapshot(await library.GetAsync(id));
            int current = stored.Save.State.Revision;
            async Task<double> Time(Func<Task> operation)
            {
                await operation();
                var elapsed = new double[samples];
                for (int index = 0; index < samples; index++)
                {
                    var start = Stopwatch.GetTimestamp();
                    await operation();
                    elapsed[index] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                return Median(elapsed);
            }
            Console.WriteLine($"After {current} turns, local median ms over {samples} runs. " +
                $"Open {await Time(() => library.GetAsync(id)):F2}, open with snapshot {await Time(() => known.GetAsync(id)):F2}, " +
                $"edition {await Time(() => database.ReadEditionAsync(owner, id, default)):F2}, " +
                $"media window {await Time(() => database.ReadWindowAsync(owner, id, null, 2, default)):F2}, " +
                $"journal page {await Time(() => library.JournalPageAsync(id, stored.Revision, Math.Max(0, current / 2 - 5), 12)):F2}.");
        }
    }

    private static async Task CheckReadCancellationAsync(PostgresReadingStore database, string owner, Guid id)
    {
        // Simulate a reader leaving just after the statement snapshot arrived,
        // while the compressed rows still need decoding.
        using var listener = new MeterListener();
        using var cancelled = new CancellationTokenSource();
        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument == StoryMetrics.ReadingReadStage) source.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            foreach (var tag in tags)
                if (tag is { Key: "stage", Value: "query-and-transfer" }) cancelled.Cancel();
        });
        listener.Start();
        await Check.ThrowsAsync<OperationCanceledException>(() => database.ReadWindowAsync(owner, id, null,
            SoundFrame.ContextMomentLimit, cancelled.Token), "a cancelled media request stops before decoding its journal");
        await Check.ThrowsAsync<OperationCanceledException>(() => database.CatalogRevisionAsync(cancelled.Token),
            "a cancelled catalogue poll does not keep a connection");
    }

    private static async Task RehearseRollbackAsync(PostgresReadingStore database, string connectionString,
        string owner, StoredRun original)
    {
        var id = original.Save.State.Id;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        string head;
        byte[][] entries;
        await using (var backup = new NpgsqlCommand("""
            SELECT row_to_json(r)::text, ARRAY(SELECT j.entry FROM numa_reader.reading_journal j
                WHERE j.reading_id=r.id ORDER BY j.turn_no)
            FROM numa_reader.readings r WHERE r.id=$1 AND r.owner=$2
            """, connection))
        {
            backup.Parameters.AddWithValue(id);
            backup.Parameters.AddWithValue(owner);
            await using var row = await backup.ExecuteReaderAsync();
            Check.That(await row.ReadAsync(), "backup includes the disposable reading head");
            head = row.GetString(0);
            entries = row.GetFieldValue<byte[][]>(1);
        }
        Check.That(entries.Length == original.Save.State.Revision, "backup includes all sealed transitions");
        await database.DeleteAsync(owner, id);
        await using (var tx = await connection.BeginTransactionAsync())
        {
            await using var restore = new NpgsqlCommand("""
                WITH restored AS (
                    INSERT INTO numa_reader.readings
                    SELECT r.* FROM jsonb_populate_record(NULL::numa_reader.readings,$1::jsonb) r
                    WHERE r.id=$2 AND r.owner=$3 RETURNING id
                ), journal AS (
                    INSERT INTO numa_reader.reading_journal(reading_id,turn_no,entry)
                    SELECT r.id,part.ordinal::int,part.value
                    FROM restored r CROSS JOIN unnest($4::bytea[]) WITH ORDINALITY AS part(value,ordinal)
                    RETURNING turn_no
                )
                SELECT (SELECT count(*) FROM restored) + (SELECT count(*) FROM journal)
                """, connection, tx);
            restore.Parameters.AddWithValue(head);
            restore.Parameters.AddWithValue(id);
            restore.Parameters.AddWithValue(owner);
            restore.Parameters.AddWithValue(entries);
            Check.That(await restore.ExecuteScalarAsync() is long rows && rows == entries.Length + 1,
                "rollback restores the head and its journal together");
            await tx.CommitAsync();
        }
        await using var reopened = new PostgresReadingStore(connectionString);
        var restored = await reopened.GetAsync(owner, id);
        Check.That(restored.Revision == original.Revision &&
            JsonSerializer.Serialize(restored.Save) == JsonSerializer.Serialize(original.Save),
            "a fresh reader opens the restored edition, history, choices, and receipt");
        Console.WriteLine("Passed coordinated rollback restore of a disposable reading and its complete journal.");
    }

    private static async Task ProfileAsync(PostgresReadingStore database, string owner, Guid id, PublishedBook book)
    {
        const int samples = 24;
        var readings = new Dictionary<string, List<double>>(StringComparer.Ordinal);
        void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            string key = instrument.Name;
            foreach (var tag in tags)
                if (tag.Key != "mode") key = (string)tag.Value!;
            if (!readings.TryGetValue(key, out var values)) readings.Add(key, values = []);
            values.Add(value);
        }

        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument == StoryMetrics.ReadingReadStage || instrument == StoryMetrics.ReadingReadBytes ||
                instrument == StoryMetrics.JournalEntriesRead)
                source.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((metric, value, tags, _) => Record(metric, value, tags));
        listener.SetMeasurementEventCallback<double>((metric, value, tags, _) => Record(metric, value, tags));
        listener.Start();
        async Task Profile(string name, Func<Task<SavedRun>> read, Action<SavedRun> project)
        {
            project(await read());
            readings.Clear();
            var projection = new double[samples];
            for (int i = 0; i < samples; i++)
            {
                var save = await read();
                var start = Stopwatch.GetTimestamp();
                project(save);
                projection[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Console.WriteLine($"{name} median over {samples} samples. " +
                $"Connection {Median(readings["connection"]):F2} ms, query and transfer {Median(readings["query-and-transfer"]):F2} ms, " +
                $"decode {Median(readings["decode"]):F2} ms, projection {Median(projection):F2} ms, " +
                $"{Median(readings[StoryMetrics.JournalEntriesRead.Name]):0} journal entries, " +
                $"{Median(readings["head"]):0} head bytes and {Median(readings["journal"]):0} journal bytes.");
        }

        await Profile("Full reading", async () => (await database.GetAsync(owner, id)).Save,
            save => ReaderImagePlan.For(book, save, 0));
        await Profile("Two-moment media", async () => (await database.ReadWindowAsync(owner, id, null, 2, default)).Save,
            save => ReaderImagePlan.For(book, save, 0));
        await Profile("Sound media", async () => (await database.ReadWindowAsync(owner, id, null, SoundFrame.ContextMomentLimit, default)).Save,
            save => SoundFrame.FromReading(book, save));
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }
}
