# Incremental reading saves

The [PostgreSQL store](../src/Numa.Infrastructure/Postgres/Readings/PostgresReadingStore.Journal.cs) keeps a reading's active state, current moment, bookmarks, submission receipt, edition digest and fork metadata together. The clock, pending events and other histories used directly by the engine remain in that state. A displayed moment stays current until the reader decides where to leave it. This lets a source intervention seal the actual cut point, including the menu and visible text.

## Storage and compatibility

The [database setup](../src/Numa.Infrastructure/Postgres/PostgresReadingStore.cs) adds one app-owned table, `numa_reader.reading_journal`. Its primary key is the reading ID and turn number. A foreign key deletes the associated rows with the reading. Ownership changes continue to use the parent row, so signing into an account does not copy journal text into a different record.

- The original inline save is a JSON object in `readings.save_json`. New readings retain this format for the first 15 turns. An earlier save of any length stays readable. Opening it performs no migration write.
- Committing turn 16, or updating an older reading already past that point, writes a versioned head `[2, currentSnapshot]` and seals each completed transition together with the preceding moment. A long fork writes its own complete prefix once. Subsequent choices normally append one entry. A bookmark updates only the head. Store revisions include bookmarks and can differ from turn numbers.
- Each journal entry contains the precise prior moment and transition as UTF-8 JSON. For small entries with at most 32 changed bytes, [the encoder](../src/Numa.Infrastructure/Postgres/Readings/JournalDelta.cs) can instead record edits against a prior entry in the same 64-turn block. A compact entry begins with byte 2, the backward distance, eight SHA-256 checksum bytes and an ordered series of two-byte offsets and replacement values. The window retains at most 16 entries of up to 4,096 bytes. A damaged reference or checksum fails the read. The checksum detects corruption, while account permissions control access.
- The publication and package format do not change. The previous application binary cannot decode storage version 2. Upgrade reader instances that share a database together before serving new writes and take a coordinated backup of both tables. Reverting the binary alone cannot recover a v2 journal. The local verification used isolated test readings. It did not restart or migrate users' active sessions.

## Transaction and replay rules

The parent write checks the owner, upload access, book, edition digest, expected database revision and sealed length. The append consumes that write's returned ID in the same PostgreSQL statement. A lost race has no ID to append to. A duplicate journal key rolls back the parent update as well. Loading uses one statement snapshot for the head and all ordered entries. It validates count, order, scene and turn linkage before returning a reading.

The reader treats completed records as immutable. The store weakly associates the sealed prefix with its loaded records and compares object identities on subsequent writes. An active tab can reuse that snapshot after PostgreSQL checks ownership, revision and save time. A cold resume, a stale snapshot, export and a fork still load the full history. A fork gets independent records and can outlive its parent.

Recorded audio looks up the authorized edition without loading journal entries. Journal pages and passage media read bounded ranges, including the preceding moment and any delta block needed for attribution. New segmented heads carry the weather and item-condition changes used for historical display. Older heads remain readable and use the full journal for passage projections until the next write adds those changes. Current media at a source intervention can also need the full history to check eligibility against earlier visits. Large mutable state can still make a head expensive to read or update.

## Verification

Run the standard checks with `NUMA_CHECK_LOCAL_POSTGRES=1` on the dedicated local Numa development database. [IncrementalSaveChecks](../tests/Numa.Checks/Infrastructure/IncrementalSaveChecks.cs) exercises threshold crossing, retry, a competing update, bookmark-only writes, an intentionally conflicting insert, corruption detection, detached history edits, migration from the original JSON shape, deletion and an independent fork.

Run the `--reading-architecture <gold-rush-edition-directory>` check to compare reader and Studio turns and exercise bounded journal and media reads. With `NUMA_CHECK_LOCAL_POSTGRES=1` it also measures short and long local reads and submissions, and verifies that the page contents match the full journal across delta blocks.

The [updated storage benchmark](../tests/Numa.Checks/Performance/StorageBenchmark.cs) repeats the original whole-reading work in [the baseline](storage-benchmark.md). At each checkpoint it separately times a real append on twenty independently seeded copies of the preceding reading. The prior turn is reconstructed by the offline reader, and setup and cleanup stay outside the measured write. The transition into storage version 2 includes one-time migration. The size meter totals UTF-8 head and encoded journal bytes, excluding database protocol overhead. The benchmark lists the previous full snapshot size, head-only rewrite bytes, append bytes, both column sizes, and timings separately. Column sizes exclude indexes, row overhead, obsolete row versions and WAL.

```powershell
dotnet run -c Release --project tests/Numa.Checks -- --storage-benchmark ../NumaData/local/playtests/incremental-example.json
```

## 13 December 2026 measurements

The report at `../NumaData/local/playtests/2026-12-13/increment/verified.json` contains 2,601 offline turns, 180 timed appends, 180 head-only or inline rewrites and 180 timed full reloads. Every sampled append was reloaded and checked separately. Provider calls were zero and cleanup passed. The full column uses the original complete snapshot encoded as JSON. The append column includes the new head, any appended rows and the test fork's lineage. The stored column sums the payload sizes returned by PostgreSQL for the head and all journal entries.

| Route | Turns | Full bytes | Append bytes | Stored bytes | Append p95 ms | Read p95 ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Gold Rush | 152 | 502,617 | 14,662 | 265,092 | 3.842 | 8.463 |
| Tom Sawyer | 36 | 522,269 | 3,608 | 273,894 | 3.826 | 8.943 |
| War and Peace | 365 | 4,279,084 | 7,697 | 2,230,229 | 3.006 | 46.697 |
| Repeated wait | 1 | 3,142 | 3,173 | 2,025 | 2.123 | 1.793 |
| Repeated wait | 16 | 18,161 | 17,547 | 17,323 | 4.761 | 1.841 |
| Repeated wait | 128 | 130,524 | 1,579 | 34,941 | 2.119 | 2.882 |
| Repeated wait | 512 | 516,736 | 1,630 | 92,843 | 2.759 | 5.200 |
| Repeated wait | 1,024 | 1,031,820 | 1,604 | 169,882 | 2.572 | 9.637 |
| Repeated wait | 2,048 | 2,062,983 | 1,626 | 310,101 | 2.736 | 14.694 |

The earlier whole-document trial measured a 168.032 ms p95 write on War and Peace and 84.059 ms after the 2,048 waits. The new trial greatly reduced write traffic. Disk use can increase because the database compresses independent entries separately. The earlier repeated-wait snapshot occupied 81,932 compressed column bytes. The new version used 310,101 bytes before row and index overhead. The read path still reconstructs every earlier moment. Both trials used a single local development reader. System load and cache state affect timing.
